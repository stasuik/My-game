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
    private const float ParapetHeight = 0.95f;
    private const float ParapetWidth = 0.20f;
    internal const float CurbWidth = 0.18f;
    private const float CurbHeight = 0.12f;

    internal static readonly HashSet<RoadCarriageway> ActiveRoads = new HashSet<RoadCarriageway>();

    private readonly List<SnapPoint> junctions = new List<SnapPoint>();

    public int Lanes { get; private set; }
    public bool Curbs { get; private set; }

    private Vector3 forward;
    private Vector3 right;
    private float length;
    private float radians;
    private readonly List<(float lateral, Vector3 correction)> startProfile = new();
    private readonly List<(float lateral, Vector3 correction)> endProfile = new();
    private readonly SortedSet<float> deckCuts = new();
    private const float SampleSpacing = 0.5f;
    private const float BridgeSampleSpacing = 0.2f;
    private const float BridgePreviewSampleSpacing = 1f;
    private float sampleSpacing = SampleSpacing;
    private int SectionCount => Mathf.Max(1, Mathf.CeilToInt(length / sampleSpacing));
    private readonly List<float> heights = new List<float>();
    private readonly List<Vector3> vertices = new List<Vector3>();
    private readonly List<int> asphalt = new List<int>();
    private readonly List<int> markings = new List<int>();
    private readonly List<int> curbFaces = new List<int>();
    private Mesh mesh;
    private Material[] materials;
    private MeshCollider roadCollider;
    private RoadSegment segment;
    private bool isBridgeDeck;
    private float markingOffset;

    public void SetPath(Vector3 start, Vector3 direction, float distance, float angle,
        int lanes, bool curbs, out Vector3 end, out Vector3 endForward,
        System.Func<Vector3, float> groundHeight = null, float? endHeight = null,
        SnapPoint startSnap = null, SnapPoint endSnap = null, float markingOffset = 0f,
        bool isBridgeDeck = false, bool isBridgePreview = false)
    {
        this.markingOffset = markingOffset;
        this.isBridgeDeck = isBridgeDeck;
        sampleSpacing = isBridgePreview ? BridgePreviewSampleSpacing :
            isBridgeDeck ? BridgeSampleSpacing : SampleSpacing;
        transform.position = start;
        forward = direction.normalized;
        right = Vector3.Cross(Vector3.up, forward).normalized;
        length = Mathf.Max(0.0001f, distance);
        radians = angle * Mathf.Deg2Rad;
        heights.Clear();
        if (groundHeight != null)
        {
            int sections = SectionCount;
            for (int i = 0; i <= sections; i++)
            {
                Sample(length * i / sections, out Vector3 point, out _, out _);
                heights.Add(groundHeight(start + point) - start.y);
            }

            if (!isBridgeDeck)
            {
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
            else
            {
                heights[0] = 0f;
                if (endHeight.HasValue) heights[sections] = endHeight.Value - start.y;
            }
        }
        Sample(length, out Vector3 center, out _, out endForward);
        if (heights.Count > 0) center.y = heights[heights.Count - 1];
        end = start + center;
        BuildJunctionProfile(startProfile, startSnap, start, right);
        BuildJunctionProfile(endProfile, endSnap, end, Vector3.Cross(Vector3.up, endForward));
        Rebuild(lanes, curbs);
    }

    private void OnEnable()
    {
        if (segment != null && !isBridgeDeck) ActiveRoads.Add(this);
    }

    private void OnDisable() => ActiveRoads.Remove(this);

    public void Attach(RoadSegment roadSegment)
    {
        segment = roadSegment;
        if (isActiveAndEnabled && !isBridgeDeck) ActiveRoads.Add(this);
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
        if (segment == null || !isActiveAndEnabled || isBridgeDeck) return false;
        lanes = Mathf.Clamp(lanes, 1, 3);
        if (lanes == Lanes && curbs == Curbs) return false;
        if (lanes != Lanes && HasConnectedJunction()) return false;

        var command = new EditRoadCommand(this, lanes, curbs);
        if (!command.Execute()) return false;
        (history ?? UndoRedoManager.Instance).RegisterCommand(command);
        return true;
    }

    private bool HasConnectedJunction()
    {
        if (segment.StartPoint.ConnectedTo?.JunctionHost != null ||
            segment.EndPoint.ConnectedTo?.JunctionHost != null ||
            segment.StartPoint.ConnectedTo?.RequiredLanes > 0 ||
            segment.EndPoint.ConnectedTo?.RequiredLanes > 0) return true;
        foreach (SnapPoint junction in junctions)
            if (junction != null && junction.ConnectedTo != null) return true;
        return false;
    }

    internal void FindJunction(Ray ray, float reach, float branchHalfWidth, ref float bestMiss,
        ref RoadCarriageway host, ref float bestDistance, ref int bestSide,
        System.Func<Vector3, Vector3, bool> isEligible = null, Vector3? approachOrigin = null,
        Vector3? approachForward = null)
    {
        Bounds bounds = roadCollider.bounds;
        bounds.Expand(2f * Mathf.Sqrt(bestMiss));
        if (!bounds.IntersectRay(ray, out float entry) || entry > reach) return;

        int sections = SectionCount;
        for (int side = -1; side <= 1; side += 2)
        {
            float halfSpan = GetJunctionHalfSpan(side, branchHalfWidth);
            if (length <= 2f * halfSpan) continue;
            bool useArcProjection = approachForward.HasValue && Mathf.Abs(radians) >= 0.0001f;
            float arcDistance = 0f;
            if (useArcProjection)
            {
                Vector3 across = -approachForward.Value * side;
                if (approachOrigin.HasValue)
                {
                    float radius = length / radians;
                    Vector3 center = transform.position + right * radius;
                    across = (center - approachOrigin.Value) * Mathf.Sign(radius);
                }
                float theta = Mathf.Atan2(-Vector3.Dot(across, forward), Vector3.Dot(across, right));
                arcDistance = theta * length / radians;
                if (arcDistance < halfSpan || arcDistance > length - halfSpan) continue;
            }

            Vector3 first = GetJunctionPosition(0f, side, out _);
            int candidates = useArcProjection ? 1 : sections;
            for (int section = 1; section <= candidates; section++)
            {
                float from = length * (section - 1) / sections;
                float to = length * section / sections;
                Vector3 second = GetJunctionPosition(to, side, out _);
                Vector3 step = second - first;
                Vector3 projectedStep = Vector3.ProjectOnPlane(step, ray.direction);
                float denominator = projectedStep.sqrMagnitude;
                float fraction = denominator > 0.000001f
                    ? Mathf.Clamp01(Vector3.Dot((approachOrigin ?? ray.origin) - first, projectedStep) / denominator) : 0f;
                float distance = useArcProjection ? arcDistance :
                    Mathf.Clamp(Mathf.Lerp(from, to, fraction), halfSpan, length - halfSpan);
                Vector3 position = GetJunctionPosition(distance, side, out Vector3 outward);
                Vector3 delta = position - ray.origin;
                float depth = Vector3.Dot(delta, ray.direction);
                float miss = (delta - ray.direction * depth).sqrMagnitude;
                if (miss < bestMiss && depth > 0f && depth <= reach &&
                    CanOpenJunction(distance, side, halfSpan) &&
                    (isEligible == null || isEligible(position, outward)))
                {
                    bestMiss = miss;
                    host = this;
                    bestDistance = distance;
                    bestSide = side;
                }

                first = second;
            }
        }
    }

    internal float GetJunctionHalfSpan(int side, float branchHalfWidth)
    {
        if (Mathf.Abs(radians) < 0.0001f) return branchHalfWidth;
        float centerRadius = length / radians;
        float edgeRadius = Mathf.Abs(centerRadius - side * Lanes * LaneWidth * 0.5f);
        if (edgeRadius <= branchHalfWidth) return length;
        return Mathf.Abs(centerRadius) * Mathf.Asin(branchHalfWidth / edgeRadius);
    }

    private bool CanOpenJunction(float distance, int side, float halfSpan)
    {
        foreach (SnapPoint junction in junctions)
        {
            if (junction != null && junction.ConnectedTo != null && junction.JunctionSide == side &&
                Mathf.Abs(junction.JunctionDistance - distance) < junction.JunctionHalfSpan + halfSpan)
                return false;
        }
        return true;
    }

    internal Vector3 GetJunctionPosition(float distance, int side, out Vector3 outward)
    {
        Sample(distance, out _, out Vector3 across, out _);
        outward = across * side;
        return transform.position + GetDeckVertex(distance, side * Lanes * LaneWidth * 0.5f);
    }

    internal bool CanConnectJunction(SnapPoint point) =>
        isActiveAndEnabled && point.JunctionDistance >= point.JunctionHalfSpan &&
        point.JunctionDistance + point.JunctionHalfSpan <= length + 0.0001f &&
        CanOpenJunction(point.JunctionDistance, point.JunctionSide, point.JunctionHalfSpan) &&
        point.MatchesEnd(GetJunctionPosition(point.JunctionDistance, point.JunctionSide, out Vector3 outward), outward);

    internal void KeepJunction(SnapPoint point)
    {
        float opening = point.JunctionDistance - point.JunctionHalfSpan;
        int index = junctions.FindIndex(existing => existing != null &&
            existing.JunctionDistance - existing.JunctionHalfSpan > opening);
        if (index < 0) junctions.Add(point);
        else junctions.Insert(index, point);
        RefreshJunctions();
    }

    internal void RefreshJunctions()
    {
        if (isActiveAndEnabled) Rebuild(Lanes, Curbs);
    }

    internal float GetOutwardGrade(SnapPoint point)
    {
        if (segment == null || heights.Count < 2) return 0f;
        int last = heights.Count - 1;
        float rise = point == segment.StartPoint
            ? heights[0] - heights[1]
            : heights[last] - heights[last - 1];
        return rise / (length / last);
    }

    private float GetPathHeight(float distance)
    {
        if (heights.Count == 0) return 0f;
        int sections = heights.Count - 1;
        float index = distance / length * sections;
        int lower = Mathf.Clamp(Mathf.FloorToInt(index), 0, sections - 1);
        return Mathf.Lerp(heights[lower], heights[lower + 1], index - lower);
    }

    private static void BuildJunctionProfile(List<(float lateral, Vector3 correction)> profile,
        SnapPoint point, Vector3 branchCenter, Vector3 branchRight)
    {
        profile.Clear();
        RoadCarriageway host = point != null ? point.JunctionHost : null;
        if (host == null) return;

        // Use the host mesh's actual edge, including the chords between samples on a curve.
        int sections = host.SectionCount;
        float from = point.JunctionDistance - point.JunctionHalfSpan;
        float to = point.JunctionDistance + point.JunctionHalfSpan;
        int first = Mathf.Max(0, Mathf.FloorToInt(from / host.length * sections));
        int last = Mathf.Min(sections, Mathf.CeilToInt(to / host.length * sections));
        float edge = point.JunctionSide * host.Lanes * LaneWidth * 0.5f;
        for (int section = first; section <= last; section++)
        {
            Vector3 delta = host.transform.position + host.GetDeckVertex(host.length * section / sections, edge)
                - branchCenter;
            float lateral = Vector3.Dot(delta, branchRight);
            profile.Add((lateral, delta - branchRight * lateral));
        }
        profile.Sort((a, b) => a.lateral.CompareTo(b.lateral));
    }

    private static Vector3 SampleJunctionProfile(List<(float lateral, Vector3 correction)> profile, float lateral)
    {
        if (profile.Count == 0) return Vector3.zero;
        for (int i = 1; i < profile.Count; i++)
        {
            if (lateral > profile[i].lateral) continue;
            float fraction = Mathf.InverseLerp(profile[i - 1].lateral, profile[i].lateral, lateral);
            return Vector3.Lerp(profile[i - 1].correction, profile[i].correction, fraction);
        }
        return profile[profile.Count - 1].correction;
    }

    private Vector3 GetDeckVertex(float distance, float lateral)
    {
        Sample(distance, out Vector3 center, out Vector3 across, out _);
        center.y = GetPathHeight(distance);
        Vector3 vertex = center + across * lateral;
        float blendLength = Mathf.Min(2f, length * 0.5f);
        if (distance < blendLength && startProfile.Count > 0)
            vertex += SampleJunctionProfile(startProfile, lateral) * (1f - distance / blendLength);
        if (length - distance < blendLength && endProfile.Count > 0)
            vertex += SampleJunctionProfile(endProfile, lateral) * (1f - (length - distance) / blendLength);
        return vertex;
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

        vertices.Clear();
        asphalt.Clear();
        markings.Clear();
        curbFaces.Clear();
        float halfWidth = Lanes * LaneWidth * 0.5f;
        float deckEdge = halfWidth + (Curbs ? CurbWidth : 0f);
        deckCuts.Clear();
        foreach (var sample in startProfile) deckCuts.Add(sample.lateral);
        foreach (var sample in endProfile) deckCuts.Add(sample.lateral);
        AddDeckAcross(vertices, asphalt, halfWidth, 0f);
        AddDeckAcross(vertices, asphalt, deckEdge, -DeckThickness);

        float capStart = -deckEdge;
        foreach (float cut in deckCuts)
        {
            if (cut <= capStart + 0.0001f || cut >= deckEdge - 0.0001f) continue;
            AddDeckEnd(vertices, asphalt, 0, capStart, cut);
            AddDeckEnd(vertices, asphalt, length, cut, capStart);
            capStart = cut;
        }
        AddDeckEnd(vertices, asphalt, 0, capStart, deckEdge);
        AddDeckEnd(vertices, asphalt, length, deckEdge, capStart);

        float markingStart = 0f;
        foreach (SnapPoint junction in junctions)
        {
            if (junction == null || junction.ConnectedTo == null) continue;
            AddMarkings(vertices, markings, markingStart, junction.JunctionDistance - junction.JunctionHalfSpan);
            markingStart = Mathf.Max(markingStart,
                Mathf.Min(length, junction.JunctionDistance + junction.JunctionHalfSpan));
        }
        AddMarkings(vertices, markings, markingStart, length);

        for (int side = -1; side <= 1; side += 2)
        {
            float from = 0f;
            foreach (SnapPoint junction in junctions)
            {
                if (junction == null || junction.ConnectedTo == null || junction.JunctionSide != side)
                    continue;
                float opening = junction.JunctionDistance - junction.JunctionHalfSpan;
                AddRoadEdge(vertices, asphalt, curbFaces, from, opening, side, halfWidth, Curbs);
                from = Mathf.Min(length, junction.JunctionDistance + junction.JunctionHalfSpan);
                AddRoadEdge(vertices, asphalt, curbFaces, opening, from, side, halfWidth, false);
            }
            AddRoadEdge(vertices, asphalt, curbFaces, from, length, side, halfWidth, Curbs);
            if (isBridgeDeck) AddParapet(vertices, curbFaces, side, deckEdge);
        }

        if (roadCollider != null) roadCollider.sharedMesh = null;
        mesh.Clear();
        if (vertices.Count > ushort.MaxValue)
            mesh.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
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
                if (end.ConnectedTo != null && end.ConnectedTo.JunctionHost == null)
                    segment.CloseSeam(end, end.ConnectedTo);
        }
    }

    private void AddDeckAcross(List<Vector3> vertices, List<int> triangles, float halfWidth, float height)
    {
        float from = -halfWidth;
        foreach (float cut in deckCuts)
        {
            if (cut <= from + 0.0001f || cut >= halfWidth - 0.0001f) continue;
            AddDeckPanel(vertices, triangles, from, cut, height);
            from = cut;
        }
        AddDeckPanel(vertices, triangles, from, halfWidth, height);
    }

    private void AddDeckPanel(List<Vector3> vertices, List<int> triangles, float from, float to, float height)
    {
        if (height == 0f) AddStrip(vertices, triangles, 0, length, from, height, to, height);
        else AddStrip(vertices, triangles, 0, length, to, height, from, height);
    }

    private void AddMarkings(List<Vector3> vertices, List<int> triangles, float from, float to)
    {
        if (to - from <= 0.0001f) return;

        for (int lane = 1; lane < Lanes; lane++)
        {
            float line = (lane - Lanes * 0.5f) * LaneWidth;
            if (Lanes == 2)
            {
                AddStrip(vertices, triangles, from, to, line - 0.06f, 0.008f, line + 0.06f, 0.008f);
                continue;
            }

            // Anchor dashes to the start of the road so they keep their phase across openings.
            float firstDash = Mathf.Floor((from + markingOffset) / 4f) * 4f - markingOffset;
            for (float dash = firstDash; dash < to; dash += 4f)
            {
                float start = Mathf.Max(from, dash);
                float end = Mathf.Min(to, dash + 2f);
                if (end - start > 0.0001f)
                    AddStrip(vertices, triangles, start, end, line - 0.06f, 0.008f, line + 0.06f, 0.008f);
            }
        }
    }

    private void AddRoadEdge(List<Vector3> vertices, List<int> asphalt, List<int> curbs,
        float from, float to, int side, float halfWidth, bool hasCurb)
    {
        if (to - from <= 0.0001f) return;
        float outer = halfWidth + (hasCurb ? CurbWidth : 0f);
        float edge = side * outer;
        AddStrip(vertices, asphalt, from, to, edge, side < 0 ? -DeckThickness : 0,
            edge, side < 0 ? 0 : -DeckThickness);
        if (!hasCurb) return;

        float left = side < 0 ? -outer : halfWidth;
        float rightOffset = side < 0 ? -halfWidth : outer;
        AddStrip(vertices, curbs, from, to, left, 0, left, CurbHeight);
        AddStrip(vertices, curbs, from, to, left, CurbHeight, rightOffset, CurbHeight);
        AddStrip(vertices, curbs, from, to, rightOffset, CurbHeight, rightOffset, 0);
    }

    private void AddParapet(List<Vector3> vertices, List<int> triangles, int side, float deckEdge)
    {
        float inner = side * (deckEdge - 0.025f);
        float outer = inner + side * ParapetWidth;
        float left = Mathf.Min(inner, outer);
        float right = Mathf.Max(inner, outer);

        AddStrip(vertices, triangles, 0, length, left, -DeckThickness, left, ParapetHeight);
        AddStrip(vertices, triangles, 0, length, left, ParapetHeight, right, ParapetHeight);
        AddStrip(vertices, triangles, 0, length, right, ParapetHeight, right, -DeckThickness);
        AddStrip(vertices, triangles, 0, length, right, -DeckThickness, left, -DeckThickness);
        AddDeckEnd(vertices, triangles, 0, left, right, ParapetHeight);
        AddDeckEnd(vertices, triangles, length, right, left, ParapetHeight);
    }

    private void AddDeckEnd(List<Vector3> vertices, List<int> triangles, float distance,
        float firstOffset, float secondOffset, float top = 0f)
    {
        Vector3 first = GetDeckVertex(distance, firstOffset);
        Vector3 second = GetDeckVertex(distance, secondOffset);
        int index = vertices.Count;
        vertices.Add(first + Vector3.up * top);
        vertices.Add(second + Vector3.up * top);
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
        int sections = SectionCount;
        int first = Mathf.FloorToInt(from / length * sections) + 1;
        int last = Mathf.CeilToInt(to / length * sections) - 1;
        for (int section = first - 1; section <= last + 1; section++)
        {
            float distance = section == first - 1 ? from : section == last + 1 ? to : length * section / sections;
            int i = vertices.Count;
            vertices.Add(GetDeckVertex(distance, left) + Vector3.up * leftHeight);
            vertices.Add(GetDeckVertex(distance, rightOffset) + Vector3.up * rightHeight);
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
            if (road == null || !road.isActiveAndEnabled ||
                lanes != road.Lanes && road.HasConnectedJunction()) return false;
            road.Rebuild(lanes, curbs);
            return true;
        }
    }
}
