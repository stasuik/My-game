using System.Collections.Generic;
using UnityEngine;
using UnityEngine.XR.Interaction.Toolkit.Locomotion.Teleportation;
using RoadBuilder.Core.History;

// The centerline stays fixed; only the cross section changes when the road is edited.
[RequireComponent(typeof(MeshFilter), typeof(MeshRenderer))]
public sealed class RoadCarriageway : MonoBehaviour
{
    public const float LaneWidth = 3.5f;
    private const float DeckThickness = 0.24f;
    private const float CurbWidth = 0.18f;
    private const float CurbHeight = 0.12f;

    public int Lanes { get; private set; }
    public bool Curbs { get; private set; }

    private Vector3 forward;
    private Vector3 right;
    private float length;
    private float radians;
    private const float SampleSpacing = 0.5f;
    private readonly List<float> heights = new List<float>();
    private Mesh mesh;
    private Material[] materials;
    private MeshCollider roadCollider;
    private RoadSegment segment;

    public void SetPath(Vector3 start, Vector3 direction, float distance, float angle,
        int lanes, bool curbs, out Vector3 end, out Vector3 endForward,
        System.Func<Vector3, float> groundHeight = null, float? endHeight = null)
    {
        transform.position = start;
        forward = direction.normalized;
        right = Vector3.Cross(Vector3.up, forward).normalized;
        length = Mathf.Max(0.0001f, distance);
        radians = angle * Mathf.Deg2Rad;
        heights.Clear();
        if (groundHeight != null)
        {
            int sections = Mathf.Max(1, Mathf.CeilToInt(length / SampleSpacing));
            for (int i = 0; i <= sections; i++)
            {
                Sample(length * i / sections, out Vector3 point, out _, out _);
                heights.Add(groundHeight(start + point) - start.y);
            }

            // Light smoothing; blend back to fixed connection heights near the ends.
            float startCorrection = -heights[0];
            float endCorrection = endHeight.HasValue ? endHeight.Value - start.y - heights[sections] : 0f;
            float previous = heights[0];
            for (int i = 1; i < sections; i++)
            {
                float current = heights[i];
                float distanceAlong = length * i / sections;
                float blendLength = Mathf.Min(2f, length * 0.5f);
                heights[i] = (previous + 2f * current + heights[i + 1]) * 0.25f
                    + startCorrection * (1f - Mathf.Clamp01(distanceAlong / blendLength))
                    + endCorrection * (1f - Mathf.Clamp01((length - distanceAlong) / blendLength));
                previous = current;
            }
            heights[0] = 0f;
            heights[sections] += endCorrection;
        }
        Sample(length, out Vector3 center, out _, out endForward);
        if (heights.Count > 0) center.y = heights[heights.Count - 1];
        end = start + center;
        Rebuild(lanes, curbs);
    }

    public void Attach(RoadSegment roadSegment)
    {
        segment = roadSegment;
        roadCollider = gameObject.AddComponent<MeshCollider>();
        roadCollider.sharedMesh = mesh;

        // Only placed roads have a collider and can be targeted by the teleport ray.
        var teleportArea = gameObject.AddComponent<TeleportationArea>();
        teleportArea.interactionLayers = 1 << 31; // XRI's Teleport interaction layer.
        teleportArea.matchDirectionalInput = false;
        teleportArea.filterSelectionByHitNormal = true;
        teleportArea.upNormalToleranceDegrees = 30f;
    }

    public bool ApplySettings(int lanes, bool curbs, IHistoryManager history = null)
    {
        if (segment == null || !isActiveAndEnabled) return false;
        lanes = Mathf.Clamp(lanes, 1, 3);
        if (lanes == Lanes && curbs == Curbs) return false;

        var command = new EditRoadCommand(this, lanes, curbs);
        if (!command.Execute()) return false;
        (history ?? UndoRedoManager.Instance).RegisterCommand(command);
        return true;
    }

    private void Sample(float distance, out Vector3 center, out Vector3 across, out Vector3 tangent)
    {
        if (Mathf.Abs(radians) < 0.0001f)
        {
            center = forward * distance;
            across = right;
            tangent = forward;
            return;
        }

        float theta = radians * distance / length;
        float sine = Mathf.Sin(theta), cosine = Mathf.Cos(theta);
        center = (length / radians) * (forward * sine + right * (1f - cosine));
        across = right * cosine - forward * sine;
        tangent = (forward * cosine + right * sine).normalized;
    }

    private void Rebuild(int lanes, bool curbs)
    {
        Lanes = Mathf.Clamp(lanes, 1, 3);
        Curbs = curbs;
        if (mesh == null)
        {
            mesh = new Mesh { name = "Road carriageway" };
            mesh.MarkDynamic();
            GetComponent<MeshFilter>().sharedMesh = mesh;
            Shader shader = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
            materials = new[]
            {
                MakeMaterial(shader, new Color(0.20f, 0.21f, 0.22f)),
                MakeMaterial(shader, new Color(0.92f, 0.92f, 0.88f)),
                MakeMaterial(shader, new Color(0.58f, 0.57f, 0.55f))
            };
            GetComponent<MeshRenderer>().sharedMaterials = materials;
        }

        var vertices = new List<Vector3>();
        var asphalt = new List<int>();
        var markings = new List<int>();
        var curbFaces = new List<int>();
        float halfWidth = Lanes * LaneWidth * 0.5f;
        AddStrip(vertices, asphalt, 0, length, -halfWidth, 0, halfWidth, 0);
        float deckEdge = halfWidth + (Curbs ? CurbWidth : 0f);
        AddStrip(vertices, asphalt, 0, length, -deckEdge, -DeckThickness, -deckEdge, 0);
        AddStrip(vertices, asphalt, 0, length, deckEdge, 0, deckEdge, -DeckThickness);
        AddStrip(vertices, asphalt, 0, length, deckEdge, -DeckThickness, -deckEdge, -DeckThickness);
        AddDeckEnd(vertices, asphalt, 0, -deckEdge, deckEdge);
        AddDeckEnd(vertices, asphalt, length, deckEdge, -deckEdge);

        for (int lane = 1; lane < Lanes; lane++)
        {
            float line = lane * LaneWidth - halfWidth;
            // Keep the center divider continuous on a two-lane road; other lane lines are dashed.
            if (Lanes == 2)
                AddStrip(vertices, markings, 0, length, line - 0.06f, 0.008f, line + 0.06f, 0.008f);
            else
                for (float distance = 0; distance < length; distance += 4f)
                    AddStrip(vertices, markings, distance, Mathf.Min(distance + 2f, length),
                        line - 0.06f, 0.008f, line + 0.06f, 0.008f);
        }

        if (Curbs)
        {
            float outer = halfWidth + CurbWidth;
            AddStrip(vertices, curbFaces, 0, length, -outer, 0, -outer, CurbHeight);
            AddStrip(vertices, curbFaces, 0, length, -outer, CurbHeight, -halfWidth, CurbHeight);
            AddStrip(vertices, curbFaces, 0, length, -halfWidth, CurbHeight, -halfWidth, 0);
            AddStrip(vertices, curbFaces, 0, length, halfWidth, 0, halfWidth, CurbHeight);
            AddStrip(vertices, curbFaces, 0, length, halfWidth, CurbHeight, outer, CurbHeight);
            AddStrip(vertices, curbFaces, 0, length, outer, CurbHeight, outer, 0);
        }

        if (roadCollider != null) roadCollider.sharedMesh = null;
        mesh.Clear();
        mesh.SetVertices(vertices);
        mesh.subMeshCount = 3;
        mesh.SetTriangles(asphalt, 0);
        mesh.SetTriangles(markings, 1);
        mesh.SetTriangles(curbFaces, 2);
        mesh.RecalculateNormals();
        mesh.RecalculateBounds();
        GetComponent<MeshFilter>().sharedMesh = mesh;
        if (roadCollider != null) roadCollider.sharedMesh = mesh;
        if (segment != null)
        {
            segment.SetLaneCount(Lanes);
            foreach (SnapPoint end in new[] { segment.StartPoint, segment.EndPoint })
                if (end.ConnectedTo != null) segment.CloseSeam(end, end.ConnectedTo);
        }
    }

    private void AddDeckEnd(List<Vector3> vertices, List<int> triangles, float distance,
        float firstOffset, float secondOffset)
    {
        Sample(distance, out Vector3 center, out Vector3 across, out _);
        if (heights.Count > 0) center.y = distance == 0 ? heights[0] : heights[heights.Count - 1];

        Vector3 first = center + across * firstOffset;
        Vector3 second = center + across * secondOffset;
        int index = vertices.Count;
        vertices.Add(first);
        vertices.Add(second);
        vertices.Add(first - Vector3.up * DeckThickness);
        vertices.Add(second - Vector3.up * DeckThickness);
        triangles.Add(index);
        triangles.Add(index + 1);
        triangles.Add(index + 2);
        triangles.Add(index + 1);
        triangles.Add(index + 3);
        triangles.Add(index + 2);
    }

    private void AddStrip(List<Vector3> vertices, List<int> triangles, float from, float to,
        float left, float leftHeight, float rightOffset, float rightHeight)
    {
        int sections = Mathf.Max(1, Mathf.CeilToInt(length / SampleSpacing));
        int first = Mathf.FloorToInt(from / length * sections) + 1;
        int last = Mathf.CeilToInt(to / length * sections) - 1;
        for (int section = first - 1; section <= last + 1; section++)
        {
            float distance = section == first - 1 ? from : section == last + 1 ? to : length * section / sections;
            Sample(distance, out Vector3 center, out Vector3 across, out _);
            if (heights.Count > 0)
            {
                float index = distance / length * sections;
                int lower = Mathf.Clamp(Mathf.FloorToInt(index), 0, sections - 1);
                center.y = Mathf.Lerp(heights[lower], heights[lower + 1], index - lower);
            }
            int i = vertices.Count;
            vertices.Add(center + across * left + Vector3.up * leftHeight);
            vertices.Add(center + across * rightOffset + Vector3.up * rightHeight);
            if (section == first - 1) continue;
            triangles.Add(i - 2);
            triangles.Add(i);
            triangles.Add(i - 1);
            triangles.Add(i - 1);
            triangles.Add(i);
            triangles.Add(i + 1);
        }
    }

    private static Material MakeMaterial(Shader shader, Color color)
    {
        return new Material(shader) { color = color };
    }

    private void OnDestroy()
    {
        Release(mesh);
        if (materials != null)
            foreach (Material material in materials) Release(material);
    }

    private static void Release(Object resource)
    {
        if (resource == null) return;
        if (Application.isPlaying) Destroy(resource);
        else DestroyImmediate(resource);
    }

    private sealed class EditRoadCommand : IReversibleCommand
    {
        private readonly RoadCarriageway road;
        private readonly int oldLanes, newLanes;
        private readonly bool oldCurbs, newCurbs;

        public EditRoadCommand(RoadCarriageway road, int lanes, bool curbs)
        {
            this.road = road;
            oldLanes = road.Lanes;
            oldCurbs = road.Curbs;
            newLanes = lanes;
            newCurbs = curbs;
        }

        public string Description => "Настройки дороги";
        public bool Execute() => Apply(newLanes, newCurbs);
        public bool Undo() => Apply(oldLanes, oldCurbs);

        private bool Apply(int lanes, bool curbs)
        {
            if (road == null || !road.isActiveAndEnabled) return false;
            road.Rebuild(lanes, curbs);
            return true;
        }
    }
}
