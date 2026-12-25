using RoadBuilder.Core.History;
using UnityEngine;
using System.Collections.Generic;

public class VRRoadBuilder : MonoBehaviour
{
    public LayerMask terrainLayer;
    public Terrain terrain;
    public Vector3 modelRotationOffset = Vector3.zero;
    public GameObject bridgePillarPrefab;

    [Range(0.5f, 1f)] public float snapRadius = 0.75f;
    [Range(0f, 90f)] public float maxSnapTurnAngle = 30f;
    private GameObject ghostContainer;
    private GameObject stretchGhost;
    private RoadArc arcGhost;
    private RoadCarriageway carriagewayGhost;
    private RoadCarriageway bridgeGhost;
    private readonly List<GameObject> bridgeGhostPillars = new List<GameObject>();
    private readonly List<Vector3> bridgeGhostSections = new List<Vector3>();
    private BuildableItem stretchGhostItem;
    private int stretchGhostLanes;

    private SnapPoint junctionPreview;
    private SnapPoint endJunctionPreview;
    private LineRenderer snapIndicator;
    private Material snapIndicatorMaterial;

    public SnapPoint FindAimedSnapPoint(Ray ray, float maxDistance, SnapPoint exclude = null,
        System.Predicate<SnapPoint> isEligible = null)
    {
        SnapPoint nearest = null;
        float radius = Mathf.Clamp(snapRadius, 0.5f, 1f);
        float bestDistance = radius * radius;
        float bestDepth = maxDistance;
        foreach (SnapPoint point in SnapPoint.ActivePoints)
        {
            if (!point.Available || point.JunctionHost != null || point == exclude || point.connectionType != SnapConnectionType.Roadway)
                continue;
            Vector3 delta = point.Position - ray.origin;
            float depth = Vector3.Dot(delta, ray.direction);
            if (depth <= 0f || depth > maxDistance) continue;
            float distance = (delta - ray.direction * depth).sqrMagnitude;
            if (distance > bestDistance || (distance == bestDistance && depth >= bestDepth)) continue;
            if (isEligible != null && !isEligible(point)) continue;
            nearest = point;
            bestDistance = distance;
            bestDepth = depth;
        }
        return nearest;
    }

    public SnapPoint FindAimedJunction(Ray ray, float reach, int lanes)
    {
        return FindJunction(ray, reach, lanes, ref junctionPreview);
    }

    public SnapPoint FindEndJunction(Vector3 tip, Vector3 start, Vector3 forward,
        int lanes, float minLength, float maxLength, bool canAlignStart)
    {
        float radius = Mathf.Clamp(snapRadius, 0.5f, 1f);
        var ray = new Ray(tip + Vector3.up * radius, Vector3.down);
        return FindJunction(ray, 2f * radius, lanes, ref endJunctionPreview, (position, outward) =>
        {
            if ((position - tip).sqrMagnitude > radius * radius) return false;
            Vector3 delta = Vector3.ProjectOnPlane(position - start, Vector3.up);
            Vector3 axis = canAlignStart ? -outward : forward;
            if (!SnapPoint.HasMatchingAxis(axis, -outward) ||
                (canAlignStart && !CanAlignSnap(forward, axis))) return false;
            float length = Vector3.Dot(delta, axis);
            return length >= minLength - 0.001f && length <= maxLength + 0.001f &&
                (delta - axis * length).sqrMagnitude <= 0.000001f;
        }, canAlignStart ? start : (Vector3?)null, forward);
    }

    private SnapPoint FindJunction(Ray ray, float reach, int lanes, ref SnapPoint preview,
        System.Func<Vector3, Vector3, bool> isEligible = null, Vector3? approachOrigin = null,
        Vector3? approachForward = null)
    {
        RoadCarriageway host = null;
        float distance = 0f;
        int side = 0;
        float radius = Mathf.Clamp(snapRadius, 0.5f, 1f);
        float miss = radius * radius;
        float halfWidth = Mathf.Clamp(lanes, 1, 3) * RoadCarriageway.LaneWidth * 0.5f
            + RoadCarriageway.CurbWidth;
        foreach (RoadCarriageway road in RoadCarriageway.ActiveRoads)
            road.FindJunction(ray, reach, halfWidth, ref miss, ref host, ref distance, ref side,
                isEligible, approachOrigin, approachForward);
        if (host == null) return null;

        if (preview == null)
        {
            var point = new GameObject("Road Junction Preview");
            point.transform.SetParent(transform, false);
            preview = point.AddComponent<SnapPoint>();
        }
        preview.JunctionHost = host;
        preview.JunctionHalfSpan = host.GetJunctionHalfSpan(side, halfWidth);
        preview.JunctionDistance = distance;
        preview.JunctionSide = side;
        Vector3 position = host.GetJunctionPosition(distance, side, out Vector3 outward);
        preview.transform.SetPositionAndRotation(position, Quaternion.LookRotation(outward));
        return preview;
    }

    private bool ConnectRoadEnd(SnapPoint end, SnapPoint target)
    {
        if (target == null || (target != junctionPreview && target != endJunctionPreview))
            return end.Connect(target);

        RoadCarriageway host = target.JunctionHost;
        if (host == null || !host.isActiveAndEnabled) return false;
        if (!end.Connect(target)) return false;

        host.KeepJunction(target);
        target.name = "Snap Junction";
        target.transform.SetParent(host.transform, true);
        if (target == junctionPreview) junctionPreview = null;
        else endJunctionPreview = null;
        return true;
    }

    public void ShowSnapIndicator(SnapPoint point, bool locked = false)
    {
        if (point == null)
        {
            if (snapIndicator != null) snapIndicator.enabled = false;
            return;
        }

        if (snapIndicator == null)
        {
            Shader shader = Shader.Find("Universal Render Pipeline/Unlit");
            if (shader == null) shader = Shader.Find("Sprites/Default");
            if (shader == null) return;
            snapIndicatorMaterial = new Material(shader);
            var indicator = new GameObject("Road Snap Indicator");
            indicator.transform.SetParent(transform, false);
            snapIndicator = indicator.AddComponent<LineRenderer>();
            snapIndicator.sharedMaterial = snapIndicatorMaterial;
            snapIndicator.widthMultiplier = 0.035f;
            snapIndicator.positionCount = 7;
        }

        Color color = locked ? new Color(0.15f, 1f, 0.4f) : new Color(0.1f, 0.85f, 1f);
        if (snapIndicatorMaterial.HasProperty("_BaseColor"))
            snapIndicatorMaterial.SetColor("_BaseColor", color);
        snapIndicator.startColor = snapIndicator.endColor = color;
        Vector3 center = point.Position + Vector3.up * 0.09f;
        Vector3 forward = Vector3.ProjectOnPlane(point.Forward, Vector3.up).normalized;
        Vector3 right = Vector3.Cross(Vector3.up, forward);
        Vector3 tip = center + forward * 0.4f;
        Vector3 wing = center + forward * 0.18f;
        snapIndicator.SetPosition(0, center - right * 0.18f);
        snapIndicator.SetPosition(1, center + right * 0.18f);
        snapIndicator.SetPosition(2, center);
        snapIndicator.SetPosition(3, tip);
        snapIndicator.SetPosition(4, wing + right * 0.14f);
        snapIndicator.SetPosition(5, tip);
        snapIndicator.SetPosition(6, wing - right * 0.14f);
        snapIndicator.enabled = true;
    }

    private void OnDestroy()
    {
        if (snapIndicatorMaterial != null) Destroy(snapIndicatorMaterial);
    }

    public bool CanAlignSnap(Vector3 approach, Vector3 alignedDirection)
    {
        return approach.sqrMagnitude > 0.000001f &&
            Vector3.Angle(approach, alignedDirection) <= maxSnapTurnAngle;
    }

    public static bool HasMatchingSpanAxis(BuildableItem item, Vector3 direction, Vector3 targetDirection)
    {
        if (item.IsSectionedSpan)
        {
            direction = Vector3.ProjectOnPlane(direction, Vector3.up);
            targetDirection = Vector3.ProjectOnPlane(targetDirection, Vector3.up);
        }
        return SnapPoint.HasMatchingAxis(direction, targetDirection);
    }

    private static (int lanes, bool? curbs) GetConnectionProfile(SnapPoint point)
    {
        if (point == null) return (0, null);
        var road = point.GetComponentInParent<RoadCarriageway>();
        if (road != null) return (road.Lanes, road.Curbs);
        var segment = point.GetComponentInParent<RoadSegment>();
        return (point.RequiredLanes > 0 ? point.RequiredLanes : segment != null ? segment.LanesCount : 0, null);
    }

    public static bool TryGetBridgeProfile(SnapPoint start, SnapPoint end, int fallbackLanes, bool fallbackCurbs,
        out int lanes, out bool curbs)
    {
        var first = GetConnectionProfile(start);
        var last = GetConnectionProfile(end);
        lanes = first.lanes > 0 ? first.lanes : last.lanes > 0 ? last.lanes : fallbackLanes;
        curbs = first.curbs ?? last.curbs ?? fallbackCurbs;
        return (first.lanes == 0 || last.lanes == 0 || first.lanes == last.lanes) &&
            (!first.curbs.HasValue || !last.curbs.HasValue || first.curbs == last.curbs);
    }

    private sealed class BridgeElevation
    {
        private readonly Vector3 start;
        private readonly Vector3 forward;
        private readonly float length;
        private readonly float endHeight;
        private readonly float startTangent;
        private readonly float endTangent;

        public BridgeElevation(Vector3 start, Vector3 end, SnapPoint startTarget, SnapPoint endTarget)
        {
            this.start = start;
            Vector3 run = Vector3.ProjectOnPlane(end - start, Vector3.up);
            length = Mathf.Max(0.001f, run.magnitude);
            forward = run / length;
            endHeight = end.y;
            float grade = (end.y - start.y) / length;
            startTangent = OutwardGrade(startTarget, grade) * length;
            endTangent = -OutwardGrade(endTarget, -grade) * length;
        }

        private static float OutwardGrade(SnapPoint target, float fallback)
        {
            if (target == null) return fallback;
            var road = target.GetComponentInParent<RoadCarriageway>();
            if (road != null) return road.GetOutwardGrade(target);
            float run = Vector3.ProjectOnPlane(target.Forward, Vector3.up).magnitude;
            return run > 0.001f ? target.Forward.y / run : fallback;
        }

        private float Fraction(Vector3 position) => Vector3.Dot(position - start, forward) / length;

        private float Height(float t)
        {
            float t2 = t * t;
            float blend = t2 * (3f - 2f * t);
            return Mathf.LerpUnclamped(start.y, endHeight, blend)
                + t * (1f - t) * ((1f - t) * startTangent - t * endTangent);
        }

        private float Tangent(float t)
        {
            return 6f * t * (1f - t) * (endHeight - start.y)
                + (1f - t) * (1f - 3f * t) * startTangent
                + t * (3f * t - 2f) * endTangent;
        }

        public float Sample(Vector3 position) => Height(Mathf.Clamp01(Fraction(position)));

        public float LowestCapHeight(Vector3 position, float radius)
        {
            float center = Fraction(position);
            float from = Mathf.Clamp01(center - radius / length);
            float to = Mathf.Clamp01(center + radius / length);
            float first = Height(from);
            float last = Height(to);
            float third = (to - from) / 3f;
            // A cubic stays above the lowest of its four Bézier control points.
            return Mathf.Min(Mathf.Min(first, last),
                Mathf.Min(first + third * Tangent(from), last - third * Tangent(to)));
        }
    }

    private static BridgeElevation GetBridgeElevation(List<Vector3> points, BuildableItem item,
        SnapPoint startTarget, SnapPoint endTarget)
    {
        if (!item.useCarriageway || !item.IsSectionedSpan) return null;
        Vector3 offset = Vector3.up * item.heightOffset;
        return new BridgeElevation(points[0] + offset, points[points.Count - 1] + offset, startTarget, endTarget);
    }

    private static Vector3 GetSpanEndForward(BuildableItem item, Vector3 forward, SnapPoint target)
    {
        return item.IsSectionedSpan && target != null &&
            HasMatchingSpanAxis(item, forward, target.Forward) ? target.Forward : forward;
    }

    public SnapPoint FindNearestSnapPoint(Vector3 position, SnapPoint exclude = null,
        Vector3? origin = null, Vector3 requiredForward = default, System.Predicate<SnapPoint> isEligible = null)
    {
        SnapPoint nearest = null;
        float radius = Mathf.Clamp(snapRadius, 0.5f, 1f);
        float best = radius * radius;
        foreach (var point in SnapPoint.ActivePoints)
        {
            if (point == exclude || point.JunctionHost != null || !point.Available || point.connectionType != SnapConnectionType.Roadway) continue;
            if (origin.HasValue)
            {
                Vector3 direction = (point.Position - origin.Value).normalized;
                // A rigid straight segment needs a common axis with each attached end.
                if (!SnapPoint.HasMatchingAxis(direction, -point.Forward) ||
                    (requiredForward != Vector3.zero && !SnapPoint.HasMatchingAxis(direction, requiredForward)))
                    continue;
            }
            if (isEligible != null && !isEligible(point)) continue;
            float distance = (point.Position - position).sqrMagnitude;
            if (distance <= best) { best = distance; nearest = point; }
        }
        return nearest;
    }

    public float SampleTerrainHeight(Vector3 p)
    {
        if (terrain != null)
        {
            float h = terrain.SampleHeight(p);
            return terrain.transform.position.y + h;
        }
        Vector3 start = new Vector3(p.x, p.y + 200f, p.z);
        if (Physics.Raycast(start, Vector3.down, out RaycastHit hit, 400f, terrainLayer))
            return hit.point.y;
        return p.y;
    }

    public float SampleCarriagewayHeight(Vector3 point, float offset)
    {
        if (TrySampleTerrain(terrain, point, out float height)) return height + offset;
        foreach (Terrain candidate in Terrain.activeTerrains)
            if (TrySampleTerrain(candidate, point, out height)) return height + offset;
        return point.y;
    }

    private static bool TrySampleTerrain(Terrain source, Vector3 point, out float height)
    {
        height = 0f;
        if (source == null || source.terrainData == null) return false;
        Vector3 local = point - source.transform.position;
        Vector3 size = source.terrainData.size;
        if (local.x < 0f || local.z < 0f || local.x > size.x || local.z > size.z) return false;
        height = source.transform.position.y + source.SampleHeight(point);
        return true;
    }

    private void SetStraightCarriagewayPath(RoadCarriageway road, Vector3 start, Vector3 end,
        BuildableItem item, int lanes, SnapPoint startSnap, SnapPoint endSnap,
        out Vector3 endPosition, out Vector3 forward)
    {
        Vector3 direction = Vector3.ProjectOnPlane(end - start, Vector3.up);
        road.SetPath(start, direction, direction.magnitude, 0f, lanes, item.carriagewayCurbs,
            out endPosition, out forward, point => SampleCarriagewayHeight(point, item.heightOffset),
            endSnap != null ? (float?)endSnap.Position.y : null, startSnap, endSnap);
    }

    private Vector3 GetNormal(Vector3 p)
    {
        if (terrain != null && terrain.terrainData != null)
        {
            Vector3 local = p - terrain.transform.position;
            Vector3 normalizedPos = new Vector3(
                local.x / terrain.terrainData.size.x,
                0,
                local.z / terrain.terrainData.size.z
            );
            if (normalizedPos.x >= 0 && normalizedPos.x <= 1 && normalizedPos.z >= 0 && normalizedPos.z <= 1)
                return terrain.terrainData.GetInterpolatedNormal(normalizedPos.x, normalizedPos.z);
        }
        Vector3 start = new Vector3(p.x, p.y + 50f, p.z);
        if (Physics.Raycast(start, Vector3.down, out RaycastHit hit, 100f, terrainLayer))
            return hit.normal;
        return Vector3.up;
    }

    private (Vector3 position, Quaternion rotation) CalculateSegmentTransform(
        Vector3 a, Vector3 b, BuildableItem item)
    {
        Vector3 xzA = new Vector3(a.x, 0, a.z);
        Vector3 xzB = new Vector3(b.x, 0, b.z);
        Vector3 midXZ = (xzA + xzB) * 0.5f;

        Vector3 pos;
        Vector3 slopeForward;

        if (item.snapToTerrain)
        {
            float hA = SampleTerrainHeight(a);
            float hB = SampleTerrainHeight(b);
            float hMid = SampleTerrainHeight(new Vector3(midXZ.x, 0, midXZ.z));

            pos = new Vector3(midXZ.x, hMid + item.heightOffset, midXZ.z);
            slopeForward = new Vector3(
                xzB.x - xzA.x, hB - hA, xzB.z - xzA.z
            ).normalized;
        }
        else
        {
            float midY = (a.y + b.y) * 0.5f;
            pos = new Vector3(midXZ.x, midY + item.heightOffset, midXZ.z);
            slopeForward = new Vector3(
                xzB.x - xzA.x, b.y - a.y, xzB.z - xzA.z
            ).normalized;
        }

        Vector3 up;
        if (item.snapToTerrain)
            up = GetNormal(new Vector3(midXZ.x, pos.y - item.heightOffset, midXZ.z));
        else
            up = Vector3.up;

        Vector3 right = Vector3.Cross(slopeForward, up).normalized;
        if (right.sqrMagnitude < 0.001f)
        {
            right = Vector3.Cross(slopeForward, Vector3.up).normalized;
            up = Vector3.Cross(right, slopeForward).normalized;
        }
        else
        {
            up = Vector3.Cross(right, slopeForward).normalized;
        }

        Quaternion rot = Quaternion.LookRotation(slopeForward, up);
        rot *= Quaternion.Euler(GetRotationOffset(item));

        return (pos, rot);
    }

    private Vector3 GetRotationOffset(BuildableItem item)
    {
        if (item != null && item.rotationOffset != Vector3.zero)
            return item.rotationOffset;
        return modelRotationOffset;
    }

    // Mesh bounds are transformed into prefab-root space, so nested meshes and
    // non-centred pivots do not change the joint positions.
    private bool TryGetSegmentBounds(GameObject prefab, BuildableItem item, out Bounds bounds)
    {
        bounds = new Bounds();
        bool found = false;
        foreach (var filter in prefab.GetComponentsInChildren<MeshFilter>())
        {
            if (filter.sharedMesh == null || !IsDeckMesh(filter, item)) continue;
            Bounds mesh = filter.sharedMesh.bounds;
            Matrix4x4 toRoot = prefab.transform.worldToLocalMatrix * filter.transform.localToWorldMatrix;
            for (int x = -1; x <= 1; x += 2)
                for (int y = -1; y <= 1; y += 2)
                    for (int z = -1; z <= 1; z += 2)
                    {
                        Vector3 corner = mesh.center + Vector3.Scale(mesh.extents, new Vector3(x, y, z));
                        Vector3 local = toRoot.MultiplyPoint3x4(corner);
                        if (!found) { bounds = new Bounds(local, Vector3.zero); found = true; }
                        else bounds.Encapsulate(local);
                    }
        }
        return found && bounds.size[item.LongitudinalAxis] > 0.0001f;
    }

    private static bool IsDeckMesh(MeshFilter filter, BuildableItem item)
    {
        return string.IsNullOrEmpty(item.deckMeshObject) || filter.name == item.deckMeshObject ||
            filter.sharedMesh.name == item.deckMeshObject;
    }

    private readonly Dictionary<(GameObject, BuildableItem), (Vector3 start, Vector3 end)> deckEnds =
        new Dictionary<(GameObject, BuildableItem), (Vector3 start, Vector3 end)>();

    private (Vector3 start, Vector3 end) GetDeckEnds(GameObject prefab, BuildableItem item, Bounds bounds)
    {
        var key = (prefab, item);
        if (deckEnds.TryGetValue(key, out var ends)) return ends;

        int along = item.LongitudinalAxis;
        Vector3 localUp = Quaternion.Inverse(Quaternion.Euler(GetRotationOffset(item))) * Vector3.up;
        int up = Mathf.Abs(localUp.y) > Mathf.Abs(localUp.z) ? 1 : 2;
        if (up == along) up = along == 1 ? 2 : 1;
        int across = 3 - along - up;

        Vector3 start = bounds.center;
        Vector3 end = bounds.center;
        bool useMaxHeight = (localUp[up] >= 0) != item.anchorAtBase;
        start[up] = end[up] = useMaxHeight ? bounds.max[up] : bounds.min[up];
        start[along] = bounds.min[along];
        end[along] = bounds.max[along];

        if (item.useCustomSegmentEnds && prefab == item.finalPrefab)
            ends = (item.segmentStartLocal, item.segmentEndLocal);
        else if (item.sampleDeckEnds)
        {
            var vertices = new List<Vector3>();
            foreach (var filter in prefab.GetComponentsInChildren<MeshFilter>())
            {
                Mesh mesh = filter.sharedMesh;
                if (mesh == null || !mesh.isReadable || !IsDeckMesh(filter, item)) continue;
                Matrix4x4 toRoot = prefab.transform.worldToLocalMatrix * filter.transform.localToWorldMatrix;
                foreach (Vector3 vertex in mesh.vertices)
                    vertices.Add(toRoot.MultiplyPoint3x4(vertex));
            }

            if (vertices.Count > 0)
            {
                float min = float.PositiveInfinity, max = float.NegativeInfinity;
                foreach (Vector3 vertex in vertices)
                {
                    min = Mathf.Min(min, vertex[along]);
                    max = Mathf.Max(max, vertex[along]);
                }
                start[along] = min;
                end[along] = max;
                float tolerance = (max - min) * 0.0001f;
                start = GetDeckCenter(vertices, start, along, across, up, localUp[up], tolerance, item.useUpperDeckEdge);
                end = GetDeckCenter(vertices, end, along, across, up, localUp[up], tolerance, item.useUpperDeckEdge);
            }
            ends = (start, end);
        }
        else ends = (start, end);

        deckEnds.Add(key, ends);
        return ends;
    }

    private static Vector3 GetDeckCenter(List<Vector3> vertices, Vector3 point,
        int along, int across, int up, float upSign, float tolerance, bool upperEdge)
    {
        float left = float.PositiveInfinity, right = float.NegativeInfinity;
        foreach (Vector3 vertex in vertices)
        {
            if (Mathf.Abs(vertex[along] - point[along]) > tolerance) continue;
            left = Mathf.Min(left, vertex[across]);
            right = Mathf.Max(right, vertex[across]);
        }
        if (float.IsPositiveInfinity(left)) return point;

        point[across] = (left + right) * 0.5f;
        float height = upperEdge ? float.NegativeInfinity : float.PositiveInfinity;
        foreach (Vector3 vertex in vertices)
        {
            if (Mathf.Abs(vertex[along] - point[along]) > tolerance ||
                Mathf.Abs(vertex[across] - point[across]) > (right - left) * 0.25f) continue;
            height = upperEdge ? Mathf.Max(height, vertex[up] * upSign) : Mathf.Min(height, vertex[up] * upSign);
        }
        if (!float.IsInfinity(height)) point[up] = height * upSign;
        return point;
    }

    public float GetSegmentLength(BuildableItem item)
    {
        if (item != null && item.finalPrefab != null &&
            TryGetSegmentBounds(item.finalPrefab, item, out Bounds bounds))
        {
            var ends = GetDeckEnds(item.finalPrefab, item, bounds);
            return Mathf.Max(0.01f,
                Vector3.Scale(ends.end - ends.start, item.finalPrefab.transform.localScale).magnitude);
        }
        return Mathf.Max(item != null ? item.stepDistance : 1f, 0.01f);
    }

    private GameObject SpawnSegment(GameObject prefab, Vector3 a, Vector3 b,
        BuildableItem item, Transform parent, bool isGhost, int lanesCount = 1,
        SnapPoint startSnap = null, SnapPoint endSnap = null, bool bridgeCurbs = false, float markingOffset = 0f,
        BridgeElevation elevation = null)
    {
        Vector3 start = a + Vector3.up * item.heightOffset;
        Vector3 end = b + Vector3.up * item.heightOffset;
        Vector3 direction = end - start;
        if (direction.sqrMagnitude < 0.0001f ||
            (item.useCarriageway && item.IsSectionedSpan &&
             Vector3.ProjectOnPlane(direction, Vector3.up).sqrMagnitude < 0.0001f)) return null;

        if (item.useCarriageway)
        {
            var road = CreateCarriageway(parent, isGhost);
            if (item.IsSectionedSpan)
            {
                Vector3 horizontal = Vector3.ProjectOnPlane(direction, Vector3.up);
                float length = horizontal.magnitude;
                Vector3 forward = horizontal / length;
                road.SetPath(start, forward, length, 0f, lanesCount, bridgeCurbs,
                    out Vector3 endPosition, out _,
                    elevation.Sample,
                    end.y, markingOffset: markingOffset, isBridgeDeck: true);
                if (!isGhost)
                {
                    Vector3 startForward = GetSpanEndForward(item, forward, startSnap);
                    Vector3 endForward = GetSpanEndForward(item, -forward, endSnap);
                    var segment = AttachCarriageway(road, start, endPosition, startForward, -endForward,
                        lanesCount);
                    segment.StartPoint.RequiredLanes = segment.EndPoint.RequiredLanes = lanesCount;
                }
            }
            else
            {
                SetStraightCarriagewayPath(road, start, end, item, lanesCount, startSnap, endSnap,
                    out Vector3 endPosition, out Vector3 endForward);
                if (!isGhost) AttachCarriageway(road, start, endPosition, endForward, endForward, lanesCount);
            }
            return road.gameObject;
        }

        GameObject seg = CreateSegmentModel(prefab, item, parent, lanesCount);
        HideUnusedSegmentMeshes(seg, item);

        PositionSegment(seg, prefab, item, start, end);

        if (isGhost)
        {
            foreach (var col in seg.GetComponentsInChildren<Collider>()) col.enabled = false;
        }
        else
        {
            var segment = seg.GetComponent<RoadSegment>();
            if (segment == null) segment = seg.AddComponent<RoadSegment>();
            if (item.IsSectionedSpan)
            {
                Vector3 startForward = GetSpanEndForward(item, direction, startSnap);
                Vector3 endForward = GetSpanEndForward(item, -direction, endSnap);
                segment.Initialize(start, end, startForward, -endForward, lanesCount);
            }
            else
                segment.Initialize(start, end, lanesCount);
            foreach (var r in seg.GetComponentsInChildren<MeshRenderer>())
                if (r.gameObject.GetComponent<Collider>() == null)
                    r.gameObject.AddComponent<MeshCollider>();
        }
        return seg;
    }

    private static void HideUnusedSegmentMeshes(GameObject seg, BuildableItem item)
    {
        if (!string.IsNullOrEmpty(item.hiddenMeshObject))
            foreach (var filter in seg.GetComponentsInChildren<MeshFilter>())
                if (filter.gameObject != seg && filter.name == item.hiddenMeshObject)
                    filter.gameObject.SetActive(false);
    }

    private GameObject CreateSegmentModel(GameObject prefab, BuildableItem item, Transform parent, int lanesCount)
    {
        if (item.boreTunnel || lanesCount == 1 || !TryGetSegmentBounds(prefab, item, out Bounds bounds))
            return Instantiate(prefab, Vector3.zero, Quaternion.identity, parent);

        // Repeat the single-lane geometry symmetrically about the shared snap axis.
        var root = new GameObject(prefab.name);
        root.transform.SetParent(parent, false);
        Vector3 laneSpacing = Vector3.zero;
        int across = GetTransverseAxis(item);
        laneSpacing[across] = bounds.size[across];
        for (int i = 0; i < lanesCount; i++)
        {
            GameObject lane = Instantiate(prefab, root.transform, false);
            lane.transform.localRotation = Quaternion.identity;
            lane.transform.localScale = Vector3.one;
            lane.transform.localPosition = laneSpacing * (i - (lanesCount - 1) * 0.5f);
        }
        return root;
    }

    private void PositionSegment(GameObject seg, GameObject prefab, BuildableItem item,
        Vector3 start, Vector3 end)
    {
        Vector3 direction = end - start;
        if (TryGetSegmentBounds(prefab, item, out Bounds bounds))
        {
            Vector3 scale = prefab.transform.localScale;
            var (localStart, localEnd) = GetDeckEnds(prefab, item, bounds);
            int along = item.LongitudinalAxis;
            Quaternion offset = Quaternion.Euler(GetRotationOffset(item));
            if (item.boreTunnel)
            {
                int up = along == 1 ? 2 : 1;
                int across = 3 - along - up;
                scale[across] = TunnelTerrainCut.Width / Mathf.Max(bounds.size[across], 0.001f);
                scale[up] = TunnelTerrainCut.Height / Mathf.Max(bounds.size[up], 0.001f);
            }
            Vector3 delta = Vector3.Scale(localEnd - localStart, scale);
            if (Vector3.Dot(offset * delta, Vector3.forward) < -0.001f)
            {
                (localStart, localEnd) = (localEnd, localStart);
                delta = -delta;
            }

            float transverseSquared = Mathf.Max(0f, delta.sqrMagnitude - delta[along] * delta[along]);
            float axialLength = Mathf.Sqrt(Mathf.Max(0.000001f, direction.sqrMagnitude - transverseSquared));
            scale[along] *= axialLength / Mathf.Max(Mathf.Abs(delta[along]), 0.0001f);
            Vector3 modelForward = offset * Vector3.Scale(localEnd - localStart, scale);
            seg.transform.rotation = Quaternion.LookRotation(direction, Vector3.up) *
                Quaternion.Inverse(Quaternion.LookRotation(modelForward, Vector3.up)) * offset;
            seg.transform.localScale = scale;
            seg.transform.position += start - seg.transform.TransformPoint(localStart);
        }
        else
        {
            seg.transform.SetPositionAndRotation((start + end) * 0.5f, Quaternion.LookRotation(direction.normalized));
            Debug.LogWarning("No usable mesh bounds for " + prefab.name, prefab);
        }

    }

    public float GetLaneWidth(BuildableItem item)
    {
        if (item.useCarriageway) return RoadCarriageway.LaneWidth;
        GameObject prefab = item.finalPrefab;
        if (prefab == null || !TryGetSegmentBounds(prefab, item, out Bounds bounds)) return 0f;
        int across = GetTransverseAxis(item);
        return Mathf.Abs(bounds.size[across] * prefab.transform.localScale[across]);
    }

    private int GetTransverseAxis(BuildableItem item)
    {
        Vector3 right = Quaternion.Inverse(Quaternion.Euler(GetRotationOffset(item))) * Vector3.right;
        int axis = -1;
        for (int i = 0; i < 3; i++)
            if (i != item.LongitudinalAxis && (axis < 0 || Mathf.Abs(right[i]) > Mathf.Abs(right[axis])))
                axis = i;
        // X-long assets map to forward with a yaw, moving their horizontal Z to world X.
        if (Mathf.Abs(right[axis]) < 0.01f)
        {
            Vector3 up = Quaternion.Inverse(Quaternion.Euler(GetRotationOffset(item))) * Vector3.up;
            axis = Mathf.Abs(up.y) > Mathf.Abs(up.z) ? 2 : 1;
        }
        return axis;
    }

    public void PlaceRoadArc(Vector3 origin, Vector3 forward, float length, float angle,
        BuildableItem item, int lanes, float laneWidth, SnapPoint startTarget, bool preview)
    {
        GameObject prefab = preview && item.ghostPrefab != null ? item.ghostPrefab : item.finalPrefab;
        if (prefab == null) return;
        Vector3 start = origin + Vector3.up * item.heightOffset;
        if (!preview)
        {
            ClearGhostRoad();
            if (startTarget != null && (!startTarget.Available || !startTarget.AcceptsLanes(lanes) ||
                !startTarget.MatchesEnd(start, forward)))
                return;
        }

        if (item.useCarriageway)
        {
            RoadCarriageway road = preview ? GetCarriagewayGhost() : CreateCarriageway(null, false);
            road.SetPath(start, forward, length, angle, lanes, item.carriagewayCurbs,
                out Vector3 roadEnd, out Vector3 roadTangent,
                point => SampleCarriagewayHeight(point, item.heightOffset), startSnap: startTarget);
            if (preview) return;
            RoadSegment built = AttachCarriageway(road, start, roadEnd, forward, roadTangent, lanes);
            bool connected = ConnectRoadEnd(built.StartPoint, startTarget);
            if (startTarget != null && startTarget.JunctionHost != null && !connected)
            {
                Destroy(road.gameObject);
                return;
            }
            if (connected && startTarget.JunctionHost == null)
                built.CloseSeam(built.StartPoint, startTarget);
            UndoRedoManager.Instance.RegisterCommand(new SpawnObjectCommand(road.gameObject, "Дорога"));
            return;
        }

        RoadArc arc = preview ? arcGhost : null;
        if (arc == null)
        {
            if (preview) ClearGhostRoad();
            var root = new GameObject(preview ? "[GHOST_ROAD_ARC]" : "Built_" + item.itemName + "_Arc",
                typeof(RoadArc));
            arc = root.GetComponent<RoadArc>();
            if (item.bendSourceMesh)
            {
                GameObject model = CreateSegmentModel(prefab, item, root.transform, lanes);
                HideUnusedSegmentMeshes(model, item);
                float sourceLength = GetSegmentLength(item);
                PositionSegment(model, prefab, item, Vector3.zero, Vector3.forward * sourceLength);
                foreach (var collider in model.GetComponentsInChildren<Collider>())
                    collider.enabled = false;
                arc.SetSourceModel(model, sourceLength);
            }
            else
            {
                root.AddComponent<MeshFilter>();
                var renderer = root.AddComponent<MeshRenderer>();
                var source = prefab.GetComponentInChildren<MeshRenderer>();
                if (source != null) renderer.sharedMaterial = source.sharedMaterial;
            }
            if (preview)
            {
                arcGhost = arc;
                ghostContainer = root;
            }
        }

        arc.Build(start, forward, length, angle, laneWidth, lanes, out Vector3 end, out Vector3 tangent);
        if (preview) return;

        var segment = arc.gameObject.AddComponent<RoadSegment>();
        segment.Initialize(start, end, forward, tangent, lanes);
        foreach (var filter in arc.GetComponentsInChildren<MeshFilter>())
            if (filter.sharedMesh != null)
                filter.gameObject.AddComponent<MeshCollider>().sharedMesh = filter.sharedMesh;
        if (segment.StartPoint.Connect(startTarget))
            segment.CloseSeam(segment.StartPoint, startTarget);

        UndoRedoManager.Instance.RegisterCommand(new SpawnObjectCommand(arc.gameObject, item.itemName));
    }

    private static RoadCarriageway CreateCarriageway(Transform parent, bool preview)
    {
        var root = new GameObject(preview ? "[GHOST_ROAD]" : "Road", typeof(RoadCarriageway));
        root.transform.SetParent(parent, false);
        return root.GetComponent<RoadCarriageway>();
    }

    private RoadCarriageway GetCarriagewayGhost()
    {
        if (carriagewayGhost != null) return carriagewayGhost;
        ClearGhostRoad();
        carriagewayGhost = CreateCarriageway(null, true);
        ghostContainer = carriagewayGhost.gameObject;
        return carriagewayGhost;
    }

    private static RoadSegment AttachCarriageway(RoadCarriageway road, Vector3 start, Vector3 end,
        Vector3 startForward, Vector3 endForward, int lanes)
    {
        var segment = road.gameObject.AddComponent<RoadSegment>();
        segment.Initialize(start, end, startForward, endForward, lanes);
        road.Attach(segment);
        return segment;
    }

    public void DrawStretchGhost(Vector3 start, Vector3 end, BuildableItem item, int lanesCount,
        SnapPoint endSnap = null, SnapPoint startSnap = null)
    {
        Vector3 offset = Vector3.up * item.heightOffset;
        if (item.useCarriageway)
        {
            Vector3 direction = end - start;
            if (direction.sqrMagnitude < 0.0001f) return;
            SetStraightCarriagewayPath(GetCarriagewayGhost(), start + offset, end + offset,
                item, lanesCount, startSnap, endSnap, out _, out _);
            return;
        }

        GameObject prefab = item.ghostPrefab != null ? item.ghostPrefab : item.finalPrefab;
        if (prefab == null) return;
        if (stretchGhost == null || stretchGhostItem != item || stretchGhostLanes != lanesCount)
        {
            ClearGhostRoad();
            ghostContainer = new GameObject("[GHOST_STRUCTURE]");
            stretchGhost = SpawnSegment(prefab, start, end, item, ghostContainer.transform, true, lanesCount);
            stretchGhostLanes = lanesCount;
            stretchGhostItem = item;
            return;
        }

        PositionSegment(stretchGhost, prefab, item, start + offset, end + offset);
    }

    public void DrawBridgeGhost(Vector3 start, Vector3 end, BuildableItem item, SnapPoint startTarget,
        SnapPoint endTarget, int lanes, bool curbs)
    {
        Vector3 run = Vector3.ProjectOnPlane(end - start, Vector3.up);
        if (run.sqrMagnitude < 0.0001f ||
            !TryGetBridgeProfile(startTarget, endTarget, lanes, curbs, out lanes, out curbs))
            return;

        if (bridgeGhost == null)
        {
            ClearGhostRoad();
            bridgeGhost = CreateCarriageway(null, true);
            ghostContainer = bridgeGhost.gameObject;
        }

        Vector3 offset = Vector3.up * item.heightOffset;
        var elevation = new BridgeElevation(start + offset, end + offset, startTarget, endTarget);
        bridgeGhost.SetPath(start + offset, run.normalized, run.magnitude, 0f, lanes, curbs,
            out _, out _, elevation.Sample, end.y + offset.y, isBridgeDeck: true, isBridgePreview: true);

        FillSpanSections(start, end, item, elevation, bridgeGhostSections);
        SpawnStructurePillars(bridgeGhostSections, ghostContainer.transform, true, item, elevation, reusePreview: true);
    }

    public void DrawGhostRoad(List<Vector3> points, BuildableItem item,
        SnapPoint startTarget = null, SnapPoint endTarget = null, int lanesCount = 1, bool curbs = false)
    {
        if (points.Count >= 2 && item.useCarriageway && item.IsSectionedSpan)
        {
            DrawBridgeGhost(points[0], points[points.Count - 1], item, startTarget, endTarget, lanesCount, curbs);
            return;
        }

        ClearGhostRoad();
        if (points.Count < 2) return;

        GameObject prefab = item.ghostPrefab != null ? item.ghostPrefab : item.finalPrefab;
        if (prefab == null && !item.useCarriageway) return;
        ghostContainer = new GameObject("[GHOST_STRUCTURE]");

        BridgeElevation elevation = GetBridgeElevation(points, item, startTarget, endTarget);
        points = GetSpanSections(points, item, elevation);
        if (item.singleSpan && (points[points.Count - 1] - points[0]).sqrMagnitude < 0.0001f)
            return;

        float markingOffset = 0f;
        for (int i = 1; i < points.Count; i++)
        {
            if (SpawnSegment(prefab, points[i - 1], points[i], item, ghostContainer.transform, true,
                    lanesCount, bridgeCurbs: curbs, markingOffset: markingOffset, elevation: elevation) == null)
                continue;
            markingOffset += Vector3.ProjectOnPlane(points[i] - points[i - 1], Vector3.up).magnitude;
        }

        if (ghostContainer.transform.childCount > 0)
            SpawnStructurePillars(points, ghostContainer.transform, true, item, elevation);
    }

    private static List<Vector3> GetSpanSections(List<Vector3> points, BuildableItem item, BridgeElevation elevation)
    {
        if (!item.singleSpan) return points;

        var sections = new List<Vector3>();
        FillSpanSections(points[0], points[points.Count - 1], item, elevation, sections);
        return sections;
    }

    private static void FillSpanSections(Vector3 start, Vector3 end, BuildableItem item,
        BridgeElevation elevation, List<Vector3> sections)
    {
        int count = item.maxSpanSectionLength > 0f
            ? Mathf.Max(1, Mathf.CeilToInt(Vector3.Distance(start, end) / item.maxSpanSectionLength))
            : 1;
        sections.Clear();
        sections.Add(start);
        for (int i = 1; i < count; i++)
        {
            Vector3 joint = Vector3.Lerp(start, end, (float)i / count);
            if (elevation != null) joint.y = elevation.Sample(joint) - item.heightOffset;
            sections.Add(joint);
        }
        sections.Add(end);
    }

    public GameObject BuildFinalRoad(List<Vector3> points, BuildableItem item,
        SnapPoint startTarget = null, SnapPoint endTarget = null, int lanesCount = 1, bool curbs = false)
    {
        ClearGhostRoad();
        if (points.Count < 2 || (item.finalPrefab == null && !item.useCarriageway)) return null;
        if (item.useCarriageway && item.IsSectionedSpan &&
            !TryGetBridgeProfile(startTarget, endTarget, lanesCount, curbs, out lanesCount, out curbs))
            return null;
        if ((startTarget != null && (!startTarget.Available || !startTarget.AcceptsLanes(lanesCount))) ||
            (endTarget != null && (!endTarget.Available || !endTarget.AcceptsLanes(lanesCount))))
            return null;

        Vector3 offset = Vector3.up * item.heightOffset;
        BridgeElevation elevation = GetBridgeElevation(points, item, startTarget, endTarget);
        List<Vector3> supportPoints = GetSpanSections(points, item, elevation);
        // A procedural bridge shares one deck and collider across all support bays.
        points = elevation != null
            ? new List<Vector3> { points[0], points[points.Count - 1] }
            : supportPoints;
        int last = points.Count - 1;
        Vector3 firstDirection = points[1] - points[0];
        Vector3 lastDirection = points[last] - points[last - 1];
        if (item.useCarriageway)
        {
            firstDirection = Vector3.ProjectOnPlane(firstDirection, Vector3.up);
            lastDirection = Vector3.ProjectOnPlane(lastDirection, Vector3.up);
        }
        if ((startTarget != null && !startTarget.MatchesEnd(points[0] + offset,
                GetSpanEndForward(item, firstDirection, startTarget))) ||
            (endTarget != null && !endTarget.MatchesEnd(points[last] + offset,
                GetSpanEndForward(item, -lastDirection, endTarget))))
            return null;

        GameObject container = new GameObject("Built_" + item.itemName);

        SnapPoint previous = startTarget;
        for (int i = 1; i < points.Count; i++)
        {
            GameObject built = SpawnSegment(item.finalPrefab, points[i - 1],
                points[i], item, container.transform, false, lanesCount,
                previous, i == last ? endTarget : null, curbs, elevation: elevation);
            if (built == null) continue;
            var segment = built.GetComponent<RoadSegment>();
            bool connected = ConnectRoadEnd(segment.StartPoint, previous);
            if (!connected && previous != null &&
                (previous.JunctionHost != null || item.IsSectionedSpan))
            {
                container.SetActive(false);
                Destroy(container);
                return null;
            }
            if (connected && previous.JunctionHost == null)
                segment.CloseSeam(segment.StartPoint, previous);
            previous = segment.EndPoint;
        }
        if (previous == startTarget)
        {
            Destroy(container);
            return null;
        }

        bool connectedEnd = ConnectRoadEnd(previous, endTarget);
        if (!connectedEnd && endTarget != null &&
            (endTarget.JunctionHost != null || item.IsSectionedSpan))
        {
            container.SetActive(false);
            Destroy(container);
            return null;
        }
        if (connectedEnd && endTarget.JunctionHost == null)
            previous.GetComponentInParent<RoadSegment>().CloseSeam(previous, endTarget);

        SpawnStructurePillars(supportPoints, container.transform, false, item, elevation);
        UndoRedoManager.Instance.RegisterCommand(new SpawnObjectCommand(container, item.itemName));
        return container;
    }

    public void ClearGhostRoad()
    {
        if (ghostContainer != null) Destroy(ghostContainer);
        ghostContainer = null;
        stretchGhost = null;
        arcGhost = null;
        carriagewayGhost = null;
        bridgeGhost = null;
        bridgeGhostPillars.Clear();
        stretchGhostItem = null;
        ShowSnapIndicator(null);
    }

    public GameObject PlaceTerrainTunnel(BuildableItem item, Terrain surface, Vector3 start, Vector3 end,
        GameObject preview = null, bool isGhost = false, SnapPoint startTarget = null)
    {
        GameObject prefab = isGhost && item.ghostPrefab != null ? item.ghostPrefab : item.finalPrefab;
        if (prefab == null || !TryGetSegmentBounds(prefab, item, out _)) return null;

        if (preview != null)
        {
            PositionSegment(preview, prefab, item, start, end);
            return preview;
        }

        Vector3 heightOffset = Vector3.up * item.heightOffset;
        GameObject tunnel = SpawnSegment(prefab, start - heightOffset, end - heightOffset, item, null, isGhost, 2);
        if (tunnel == null || isGhost) return tunnel;

        var segment = tunnel.GetComponent<RoadSegment>();
        TunnelTerrainCut neighbor = startTarget != null ? startTarget.GetComponentInParent<TunnelTerrainCut>() : null;
        Collider[] modelColliders = tunnel.GetComponentsInChildren<Collider>();
        MeshRenderer[] modelRenderers = tunnel.GetComponentsInChildren<MeshRenderer>();
        var cut = tunnel.AddComponent<TunnelTerrainCut>();
        if ((startTarget != null && (neighbor == null || !segment.StartPoint.Connect(startTarget))) ||
            !cut.TryOpen(surface, start, end, neighbor))
        {
            tunnel.SetActive(false);
            Destroy(tunnel);
            return null;
        }

        cut.CreateTunnelSurfaces(start, end, item.tunnelExteriorMaterial, modelRenderers, modelColliders);
        UndoRedoManager.Instance.RegisterCommand(new SpawnObjectCommand(tunnel, item.itemName));
        return tunnel;
    }

    private void SpawnStructurePillars(List<Vector3> points, Transform parent, bool isGhost, BuildableItem item,
        BridgeElevation elevation, bool reusePreview = false)
    {
        if (item.snapToTerrain || !item.generatePillars)
        {
            if (reusePreview) HideUnusedBridgePillars(0);
            return;
        }

        if (item.singleSpan)
        {
            if (item.maxSpanSectionLength <= 0f)
            {
                SpawnPillarsAlongSpan(points[0], points[points.Count - 1], parent, isGhost, item);
                return;
            }

            Vector3 span = points[points.Count - 1] - points[0];
            float run = Vector3.ProjectOnPlane(span, Vector3.up).magnitude;
            if (run < 0.01f) return;

            float diameter = item.pillarWidth;
            if (bridgePillarPrefab != null)
            {
                Vector3 scale = bridgePillarPrefab.transform.localScale;
                diameter = Mathf.Max(Mathf.Abs(scale.x), Mathf.Abs(scale.z));
            }

            // Seat the flat cap below the deck surface even at its downhill edge.
            float fallAcrossRadius = Mathf.Abs(span.y) / run * diameter * 0.5f;
            Vector3 offset = Vector3.up * (item.heightOffset - fallAcrossRadius - 0.05f);
            for (int i = 0; i < points.Count; i++)
            {
                Vector3 joint = points[i];
                Vector3 cap = joint + offset;
                if (elevation != null) cap.y = elevation.LowestCapHeight(joint, diameter * 0.5f) - 0.05f;
                if (reusePreview)
                {
                    if (i == bridgeGhostPillars.Count) bridgeGhostPillars.Add(null);
                    GameObject previous = bridgeGhostPillars[i];
                    GameObject pillar = SpawnPillar(cap, parent, true, item, previous);
                    if (pillar != null) bridgeGhostPillars[i] = pillar;
                    else if (previous != null) previous.SetActive(false);
                }
                else
                    SpawnPillar(cap, parent, isGhost, item);
            }

            if (reusePreview) HideUnusedBridgePillars(points.Count);
            return;
        }

        for (int i = 1; i < points.Count; i++)
        {
            var (position, _) = CalculateSegmentTransform(points[i - 1], points[i], item);
            SpawnPillar(position, parent, isGhost, item);
        }
    }

    private void HideUnusedBridgePillars(int count)
    {
        for (int i = count; i < bridgeGhostPillars.Count; i++)
            if (bridgeGhostPillars[i] != null) bridgeGhostPillars[i].SetActive(false);
    }

    private GameObject SpawnPillar(Vector3 position, Transform parent, bool isGhost, BuildableItem item,
        GameObject reusable = null)
    {
        var ray = new Ray(position, Vector3.down);
        RaycastHit hit;
        if (terrain != null && terrain.TryGetComponent<TerrainCollider>(out var ground))
        {
            if (!ground.Raycast(ray, out hit, 200f)) return null;
        }
        else if (!Physics.Raycast(ray, out hit, 200f, terrainLayer, QueryTriggerInteraction.Ignore))
        {
            return null;
        }
        float d = hit.distance;
        if (d < item.minPillarHeight) return null;

        Vector3 pPos = position + Vector3.down * (d * 0.5f);

        if (reusable != null)
        {
            Vector3 scale = reusable.transform.localScale;
            scale.y = d * 0.5f;
            reusable.transform.position = pPos;
            reusable.transform.localScale = scale;
            reusable.SetActive(true);
            return reusable;
        }

        if (bridgePillarPrefab != null)
        {
            GameObject p = Instantiate(bridgePillarPrefab, pPos, Quaternion.identity, parent);
            Vector3 s = p.transform.localScale;
            // The generated pillar prefab is based on a Unity cylinder, two units tall.
            p.transform.localScale = new Vector3(s.x, d * 0.5f, s.z);
            if (isGhost)
            {
                foreach (var col in p.GetComponentsInChildren<Collider>()) col.enabled = false;
            }
            else
            {
                foreach (var r in p.GetComponentsInChildren<MeshRenderer>())
                    if (r.gameObject.GetComponent<Collider>() == null)
                        r.gameObject.AddComponent<MeshCollider>();
            }
            return p;
        }
        else
        {
            GameObject p = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            p.transform.SetParent(parent, false);
            p.transform.position = pPos;
            p.transform.localScale = new Vector3(item.pillarWidth, d * 0.5f, item.pillarWidth);
            p.name = isGhost ? "[GHOST_PILLAR]" : "Pillar";
            if (item.pillarMaterial != null && !isGhost)
                p.GetComponent<MeshRenderer>().material = item.pillarMaterial;
            if (isGhost)
            {
                p.GetComponent<Collider>().enabled = false;
                SetTransparent(p);
            }
            else
            {
                Destroy(p.GetComponent<Collider>());
                p.AddComponent<MeshCollider>().convex = true;
            }
            return p;
        }
    }

    private void SpawnPillarsAlongSpan(Vector3 start, Vector3 end,
        Transform parent, bool isGhost, BuildableItem item)
    {
        Vector3 dir = end - start;
        float dist = dir.magnitude;
        int count = Mathf.Max(1, Mathf.FloorToInt(dist / item.stepDistance));
        for (int p = 1; p <= count; p++)
        {
            float t = (float)p / (count + 1);
            Vector3 pos = Vector3.Lerp(start, end, t);
            pos.y += item.heightOffset;
            SpawnPillar(pos, parent, isGhost, item);
        }
    }

    private void SetTransparent(GameObject obj)
    {
        var r = obj.GetComponent<MeshRenderer>();
        if (r == null) return;
        Color c = r.material.color;
        c.a = 0.3f;
        r.material.color = c;
        r.material.SetFloat("_Mode", 2);
        r.material.SetInt("_SrcBlend", (int)UnityEngine.Rendering.BlendMode.SrcAlpha);
        r.material.SetInt("_DstBlend", (int)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
        r.material.SetInt("_ZWrite", 0);
        r.material.renderQueue = 3000;
        r.enabled = true;
    }
}
