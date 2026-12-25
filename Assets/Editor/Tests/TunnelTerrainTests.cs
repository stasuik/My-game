using NUnit.Framework;
using UnityEngine;

namespace Tests.Editor
{
    public class TunnelTerrainTests
    {
        [Test]
        public void TunnelExtensionLeavesTheSharedCutIntactWhenUndone()
        {
            var data = new TerrainData { heightmapResolution = 65, size = new Vector3(64f, 20f, 64f) };
            GameObject terrainObject = Terrain.CreateTerrainGameObject(data);
            var first = new GameObject("First tunnel");
            var extension = new GameObject("Tunnel extension");
            try
            {
                var terrain = terrainObject.GetComponent<Terrain>();
                var start = new Vector3(32f, 0.04f, 8f);
                var join = new Vector3(32f, 0.04f, 16.5f);
                var end = new Vector3(32f, 0.04f, 24f);
                var firstSegment = first.AddComponent<RoadSegment>();
                var nextSegment = extension.AddComponent<RoadSegment>();
                firstSegment.Initialize(start, join, 2);
                nextSegment.Initialize(join, end, 2);

                var initialCut = first.AddComponent<TunnelTerrainCut>();
                Assert.That(initialCut.TryOpen(terrain, start, join), Is.True);
                var seamRay = new Ray(new Vector3(32f, 4f, 16.75f), Vector3.down);
                Assert.That(first.GetComponentInChildren<MeshCollider>().Raycast(seamRay, out _, 5f), Is.True);
                Assert.That(nextSegment.StartPoint.Connect(firstSegment.EndPoint), Is.True);
                Assert.That(extension.AddComponent<TunnelTerrainCut>().TryOpen(terrain, join, end, initialCut), Is.True);
                var command = new RoadBuilder.Core.History.SpawnObjectCommand(extension);
                first.SendMessage("LateUpdate");
                MeshCollider firstCover = first.GetComponentInChildren<MeshCollider>();
                Assert.That(firstCover != null && firstCover.Raycast(seamRay, out _, 5f), Is.False);
                Assert.That(terrain.terrainData.IsHole(32, 16), Is.True);
                Assert.That(terrain.terrainData.IsHole(32, 17), Is.True);

                Assert.That(command.Undo(), Is.True);
                Assert.That(firstSegment.EndPoint.Available, Is.True);
                first.SendMessage("LateUpdate");
                Assert.That(first.GetComponentInChildren<MeshCollider>().Raycast(seamRay, out _, 5f), Is.True);
                Assert.That(terrain.terrainData.IsHole(32, 16), Is.True);
                Assert.That(terrain.terrainData.IsHole(32, 17), Is.False);
                Assert.That(command.Execute(), Is.True);
                Assert.That(firstSegment.EndPoint.ConnectedTo, Is.SameAs(nextSegment.StartPoint));
                first.SendMessage("LateUpdate");
                firstCover = first.GetComponentInChildren<MeshCollider>();
                Assert.That(firstCover != null && firstCover.Raycast(seamRay, out _, 5f), Is.False);
                Assert.That(terrain.terrainData.IsHole(32, 17), Is.True);
            }
            finally
            {
                Object.DestroyImmediate(extension);
                Object.DestroyImmediate(first);
                Object.DestroyImmediate(terrainObject);
                Object.DestroyImmediate(data);
            }
        }

        [Test]
        public void TunnelStopsAtFirstExitAndRestoresFullCutAfterToggle()
        {
            var data = new TerrainData { heightmapResolution = 65, size = new Vector3(64f, 20f, 64f) };
            var heights = new float[65, 65];
            for (int z = 0; z < 65; z++)
            {
                float firstHill = Mathf.Clamp(Mathf.Min(z - 8, 24 - z), 0, 6);
                float nextHill = Mathf.Clamp(Mathf.Min(z - 32, 54 - z), 0, 6);
                for (int x = 0; x < 65; x++) heights[z, x] = Mathf.Max(firstHill, nextHill) / 20f;
            }
            data.SetHeights(0, 0, heights);
            GameObject terrainObject = Terrain.CreateTerrainGameObject(data);
            var tunnel = new GameObject("Test tunnel");
            try
            {
                var terrain = terrainObject.GetComponent<Terrain>();
                Vector3 start = new Vector3(32.25f, 0.04f, 8f);
                Assert.That(TunnelTerrainCut.TryFindExit(terrain, start, Vector3.forward, out Vector3 end), Is.True);
                Assert.That(end.z, Is.EqualTo(24f).Within(0.5f));
                Assert.That(TunnelTerrainCut.TryFindExit(terrain, start, Vector3.right, out _), Is.False);
                Assert.That(TunnelTerrainCut.TryGetPlacementEnd(terrain, start, Vector3.forward,
                    out Vector3 automaticEnd), Is.True);
                Assert.That(automaticEnd, Is.EqualTo(end));
                Assert.That(TunnelTerrainCut.TryGetPlacementEnd(terrain, start, Vector3.right,
                    out Vector3 segmentEnd), Is.True);
                Assert.That(segmentEnd, Is.EqualTo(start + Vector3.right * 20f));

                var cut = tunnel.AddComponent<TunnelTerrainCut>();
                Assert.That(cut.TryOpen(terrain, start, end), Is.True);
                TerrainData current = terrain.terrainData;
                Assert.That(current, Is.Not.SameAs(data));
                Assert.That(terrainObject.GetComponent<TerrainCollider>().terrainData, Is.SameAs(current));
                Assert.That(current.IsHole(32, 9), Is.True);
                Assert.That(current.IsHole(32, 22), Is.True);
                Assert.That(current.IsHole(32, 16), Is.True);
                Assert.That(current.IsHole(27, 16), Is.False);
                Assert.That(current.IsHole(36, 16), Is.True);
                Assert.That(data.IsHole(32, 9), Is.False);

                MeshCollider cover = tunnel.GetComponentInChildren<MeshCollider>();
                Assert.That(cover, Is.Not.Null);
                Assert.That(cover.Raycast(
                    new Ray(new Vector3(36.75f, 10f, 9.5f), Vector3.down), out _, 10f), Is.True);
                Assert.That(cover.Raycast(
                    new Ray(new Vector3(36.1f, 10f, 9.5f), Vector3.down), out _, 10f), Is.False);
                Assert.That(cover.Raycast(
                    new Ray(new Vector3(32.25f, 10f, 16f), Vector3.down), out _, 10f), Is.True);

                Transform transition = tunnel.transform.Find("Tunnel terrain transition");
                Assert.That(transition, Is.Not.Null);
                var transitionCollider = transition.GetComponent<MeshCollider>();
                Assert.That(transitionCollider.bounds.min.x, Is.EqualTo(28.25f).Within(0.01f));
                Assert.That(transitionCollider.bounds.max.x, Is.EqualTo(36.25f).Within(0.01f));
                Assert.That(transitionCollider.Raycast(
                    new Ray(new Vector3(32.25f, 8f, 9f), Vector3.down), out RaycastHit entranceRoof, 8f),
                    Is.True);
                Assert.That(entranceRoof.point.y, Is.EqualTo(start.y + 4f).Within(0.01f));
                Assert.That(transitionCollider.Raycast(
                    new Ray(new Vector3(32.25f, 8f, 23f), Vector3.down), out _, 8f), Is.True);
                Assert.That(transitionCollider.Raycast(
                    new Ray(new Vector3(35.85f, 3.5f, 7f), Vector3.forward), out _, 2f), Is.True);
                Assert.That(transitionCollider.Raycast(
                    new Ray(new Vector3(32.25f, 2f, 7f), Vector3.forward), out _, 2f), Is.False);

                tunnel.SetActive(false);
                Assert.That(transition.gameObject.activeInHierarchy, Is.False);
                Assert.That(cover.gameObject.activeInHierarchy, Is.False);
                Assert.That(current.IsHole(32, 16), Is.False);
                Assert.That(current.IsHole(32, 9), Is.False);
                Assert.That(current.IsHole(32, 22), Is.False);
                tunnel.SetActive(true);
                Assert.That(transition.gameObject.activeInHierarchy, Is.True);
                Assert.That(cover.gameObject.activeInHierarchy, Is.True);
                Assert.That(current.IsHole(32, 16), Is.True);
                Assert.That(current.IsHole(32, 9), Is.True);
                Assert.That(current.IsHole(32, 22), Is.True);
            }
            finally
            {
                Object.DestroyImmediate(tunnel);
                Object.DestroyImmediate(terrainObject);
                Object.DestroyImmediate(data);
            }
        }
    }
}
