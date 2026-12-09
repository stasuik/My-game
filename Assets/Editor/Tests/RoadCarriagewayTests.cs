using NUnit.Framework;
using RoadBuilder.Core.History;
using UnityEngine;

namespace Tests.Editor
{
    public class RoadCarriagewayTests
    {
        [TestCase(1, false)]
        [TestCase(2, true)]
        [TestCase(3, true)]
        public void StraightRoadHasOneDeckWithExpectedWidth(int lanes, bool curbs)
        {
            var root = new GameObject("Test road");
            try
            {
                var road = root.AddComponent<RoadCarriageway>();
                road.SetPath(Vector3.zero, Vector3.forward, 10f, 0f, lanes, curbs, out _, out _);
                Mesh mesh = root.GetComponent<MeshFilter>().sharedMesh;

                // One asphalt strip: 20 intervals at half-meter spacing, two triangles per interval.
                Assert.That(mesh.GetIndexCount(0), Is.EqualTo(120u));
                Assert.That(mesh.bounds.center.x, Is.EqualTo(0f).Within(0.001f));
                Assert.That(mesh.bounds.size.x,
                    Is.EqualTo(lanes * RoadCarriageway.LaneWidth + (curbs ? 0.36f : 0f)).Within(0.001f));
                Assert.That(mesh.GetIndexCount(1) > 0, Is.EqualTo(lanes > 1));
                Assert.That(mesh.GetIndexCount(2) > 0, Is.EqualTo(curbs));
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }

        [TestCase(0f)]
        [TestCase(35f)]
        public void RoadFollowsHillWhileKeepingConnectionHeights(float angle)
        {
            var root = new GameObject("Test terrain road");
            try
            {
                var road = root.AddComponent<RoadCarriageway>();
                Vector3 start = new Vector3(0f, 1f, 0f);
                road.SetPath(start, Vector3.forward, 10f, angle, 2, true,
                    out Vector3 end, out _, point => 3f + Mathf.Sin(point.z * 0.3f), 2f);
                Mesh mesh = root.GetComponent<MeshFilter>().sharedMesh;
                Vector3[] vertices = mesh.vertices;

                Assert.That(vertices[0].y, Is.EqualTo(0f).Within(0.001f));
                Assert.That(vertices[20].y, Is.GreaterThan(2.9f));
                Assert.That(vertices[20].y, Is.EqualTo(vertices[21].y));
                Assert.That(vertices[40].y, Is.EqualTo(1f).Within(0.001f));
                Assert.That(end.y, Is.EqualTo(2f).Within(0.001f));
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }

        [TestCase(-1)]
        [TestCase(1)]
        public void SideJunctionOpensCurbAndRestoresItThroughHistory(int side)
        {
            var hostRoot = new GameObject("Main road");
            var builderRoot = new GameObject("Road builder");
            var historyRoot = new GameObject("Road history");
            var item = ScriptableObject.CreateInstance<BuildableItem>();
            GameObject branch = null;
            try
            {
                var history = historyRoot.AddComponent<UndoRedoManager>();
                history.Initialize();
                var builder = builderRoot.AddComponent<VRRoadBuilder>();
                var carriageway = hostRoot.AddComponent<RoadCarriageway>();
                carriageway.SetPath(Vector3.zero, Vector3.forward, 20f, 0f, 2, true,
                    out Vector3 end, out _);
                var main = hostRoot.AddComponent<RoadSegment>();
                main.Initialize(Vector3.zero, end, 2);
                carriageway.Attach(main);

                Vector3 edge = new Vector3(side * 3.5f, 0f, 10f);
                var ray = new Ray(edge + Vector3.up * 3f, Vector3.down);
                Assert.That(builder.FindAimedJunction(ray, 2f, 1), Is.Null);
                var missedRay = new Ray(ray.origin + Vector3.right * side * 2f, ray.direction);
                Assert.That(builder.FindAimedJunction(missedRay, 4f, 1), Is.Null);
                SnapPoint junction = builder.FindAimedJunction(ray, 4f, 1);
                Assert.That(junction, Is.Not.Null);
                Assert.That(Vector3.Distance(junction.Position, edge), Is.LessThan(0.001f));
                Assert.That(Vector3.Distance(junction.Forward, Vector3.right * side), Is.LessThan(0.001f));

                Mesh mesh = hostRoot.GetComponent<MeshFilter>().sharedMesh;
                uint originalCurbIndices = mesh.GetIndexCount(2);
                item.useCarriageway = true;
                item.finalPrefab = hostRoot;
                Vector3 start = edge - Vector3.up * item.heightOffset;
                branch = builder.BuildFinalRoad(new System.Collections.Generic.List<Vector3>
                    { start, start + Vector3.right * side * 6f }, item, junction);
                Assert.That(branch, Is.Not.Null);
                var branchSegment = branch.GetComponentInChildren<RoadSegment>();
                Assert.That(junction.ConnectedTo, Is.SameAs(branchSegment.StartPoint));
                Assert.That(mesh.GetIndexCount(2), Is.LessThan(originalCurbIndices));
                Assert.That(builder.FindAimedJunction(ray, 4f, 1), Is.Null);

                Assert.That(history.Undo(), Is.True);
                Assert.That(junction.ConnectedTo, Is.Null);
                Assert.That(mesh.GetIndexCount(2), Is.EqualTo(originalCurbIndices));
                Assert.That(history.Redo(), Is.True);
                Assert.That(junction.ConnectedTo, Is.SameAs(branchSegment.StartPoint));
                Assert.That(mesh.GetIndexCount(2), Is.LessThan(originalCurbIndices));
            }
            finally
            {
                if (branch != null) Object.DestroyImmediate(branch);
                Object.DestroyImmediate(item);
                Object.DestroyImmediate(builderRoot);
                Object.DestroyImmediate(hostRoot);
                Object.DestroyImmediate(historyRoot);
            }
        }

        [Test]
        public void EditingCurveKeepsSnapPointsAndSupportsUndoRedo()
        {
            var root = new GameObject("Test road");
            var adjacentRoot = new GameObject("Test adjacent road");
            var historyRoot = new GameObject("Test road history");
            var history = historyRoot.AddComponent<UndoRedoManager>();
            history.Initialize();
            try
            {
                var road = root.AddComponent<RoadCarriageway>();
                road.SetPath(Vector3.zero, Vector3.forward, 12f, 35f, 1, false,
                    out Vector3 end, out Vector3 tangent);
                var segment = root.AddComponent<RoadSegment>();
                segment.Initialize(Vector3.zero, end, Vector3.forward, tangent, 1);
                road.Attach(segment);
                SnapPoint endPoint = segment.EndPoint;
                var adjacent = adjacentRoot.AddComponent<RoadSegment>();
                adjacent.Initialize(end, end + tangent * 5f, 1);
                Assert.That(endPoint.Connect(adjacent.StartPoint), Is.True);

                Assert.That(road.ApplySettings(3, true, history), Is.True);
                Assert.That(segment.LanesCount, Is.EqualTo(3));
                Assert.That(road.Curbs, Is.True);
                Assert.That(segment.EndPoint, Is.SameAs(endPoint));
                Assert.That(endPoint.Position, Is.EqualTo(end));
                Assert.That(endPoint.ConnectedTo, Is.SameAs(adjacent.StartPoint));

                Assert.That(history.Undo(), Is.True);
                Assert.That(segment.LanesCount, Is.EqualTo(1));
                Assert.That(road.Curbs, Is.False);
                Assert.That(history.Redo(), Is.True);
                Assert.That(segment.LanesCount, Is.EqualTo(3));
                Assert.That(road.Curbs, Is.True);
                Assert.That(endPoint.ConnectedTo, Is.SameAs(adjacent.StartPoint));
            }
            finally
            {
                Object.DestroyImmediate(adjacentRoot);
                Object.DestroyImmediate(root);
                Object.DestroyImmediate(historyRoot);
            }
        }
    }
}
