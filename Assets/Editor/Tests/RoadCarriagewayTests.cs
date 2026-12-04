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
