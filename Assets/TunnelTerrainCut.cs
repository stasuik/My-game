using System.Collections.Generic;
using UnityEngine;
using UnityEngine.XR.Interaction.Toolkit.Locomotion.Teleportation;

public sealed class TunnelTerrainCut : MonoBehaviour
{
    internal const float Width = 8f;
    internal const float Height = 4f;
    private const float ExitTolerance = 0.15f;
    private const float MaxLength = 200f;
    private const float InitialSegmentLength = 20f;
    private const int ArchSegments = 16;
    private const float PortalOverlap = 0.06f;

    private Terrain surface;
    internal Terrain Surface => surface;
    private TerrainData editableData;
    private Vector2Int origin;
    private bool[,] previous;
    private bool[,] opened;
    private GameObject slopeCover;
    private Mesh slopeMesh;
    private TerrainTunnelSurface slopeSurface;
    private RoadSegment segment;
    private Vector3 cutStart;
    private Vector3 cutForward;
    private float cutLength;
    private float startExtension = -1f;
    private float endExtension = -1f;
    private GameObject portalTransition;
    private Mesh portalMesh;
    private Mesh exteriorMesh;
    private Mesh teleportFloorMesh;
    private readonly Dictionary<Material, Material> tunnelMaterials = new Dictionary<Material, Material>();

    public static bool TryFindExit(Terrain terrain, Vector3 start, Vector3 direction, out Vector3 end,
        bool continuation = false)
    {
        end = start;
        direction = Vector3.ProjectOnPlane(direction, Vector3.up).normalized;
        if (terrain == null || terrain.terrainData == null || direction == Vector3.zero) return false;

        TerrainData data = terrain.terrainData;
        Vector3 right = Vector3.Cross(Vector3.up, direction) * (Width * 0.45f);
        float step = Mathf.Clamp(Mathf.Min(data.heightmapScale.x, data.heightmapScale.z) * 0.5f, 0.1f, 0.5f);
        float roof = start.y + Height;
        float coveredDistance = 0f;
        bool enteredHill = false;
        bool crossedHill = false;
        for (float distance = 0f; distance <= MaxLength; distance += step)
        {
            Vector3 point = start + direction * distance;
            if (!TryHeight(terrain, point - right, out float left) ||
                !TryHeight(terrain, point, out float middle) ||
                !TryHeight(terrain, point + right, out float rightHeight)) return false;

            float lowest = Mathf.Min(left, middle, rightHeight);
            float highest = Mathf.Max(left, middle, rightHeight);
            if (middle > start.y + ExitTolerance) enteredHill = true;
            if (!enteredHill && distance > 8f) return false;
            coveredDistance = lowest >= roof ? coveredDistance + step : 0f;
            if (coveredDistance >= 2f || (continuation && distance == 0f && lowest >= roof)) crossedHill = true;

            if (crossedHill && highest <= start.y + ExitTolerance)
            {
                end = point;
                return true;
            }

            // Do not fly across a depression to reach a distant, unrelated hill.
            if (!crossedHill && (middle < start.y - 0.5f ||
                (enteredHill && highest <= start.y + ExitTolerance))) return false;
        }
        return false;
    }

    public static bool TryGetPlacementEnd(Terrain terrain, Vector3 start, Vector3 direction, out Vector3 end,
        bool continuation = false)
    {
        if (TryFindExit(terrain, start, direction, out end, continuation)) return true;

        // Start a tunnel segment even when the automatic search cannot reach the other side.
        direction = Vector3.ProjectOnPlane(direction, Vector3.up).normalized;
        if (terrain == null || terrain.terrainData == null || direction == Vector3.zero) return false;

        Vector3 right = Vector3.Cross(Vector3.up, direction) * (Width * 0.5f);
        if (!TryHeight(terrain, start - right, out _) || !TryHeight(terrain, start + right, out _))
            return false;

        // Terrain bounds are rectangular, so testing both edges is sufficient for a straight segment.
        for (float distance = InitialSegmentLength; distance >= 0.5f; distance -= 0.5f)
        {
            Vector3 candidate = start + direction * distance;
            if (!TryHeight(terrain, candidate - right, out _) || !TryHeight(terrain, candidate + right, out _))
                continue;

            end = candidate;
            return true;
        }

        return false;
    }

    private static bool TryHeight(Terrain terrain, Vector3 point, out float height)
    {
        Vector3 local = point - terrain.GetPosition();
        TerrainData data = terrain.terrainData;
        Vector3 size = data.size;
        height = 0f;
        if (local.x < 0f || local.z < 0f || local.x > size.x || local.z > size.z) return false;
        height = terrain.GetPosition().y + data.GetInterpolatedHeight(local.x / size.x, local.z / size.z);
        return true;
    }

    public bool TryOpen(Terrain terrain, Vector3 start, Vector3 end, TunnelTerrainCut neighbor = null)
    {
        if (surface != null || terrain == null || terrain.terrainData == null ||
            (neighbor != null && neighbor.Surface != terrain) ||
            !terrain.TryGetComponent<TerrainCollider>(out _)) return false;
        Vector3 direction = end - start;
        float length = direction.magnitude;
        if (length <= 0f) return false;
        direction /= length;
        Vector3 right = Vector3.Cross(Vector3.up, direction);
        float halfWidth = Width * 0.5f;
        TerrainData data = terrain.terrainData;
        int resolution = data.holesResolution;
        Vector3 terrainOrigin = terrain.GetPosition();
        float cellX = data.size.x / resolution;
        float cellZ = data.size.z / resolution;
        Vector3 width = right * halfWidth;
        float alongMargin = (Mathf.Abs(direction.x) * cellX + Mathf.Abs(direction.z) * cellZ) * 0.5f;
        float acrossMargin = (Mathf.Abs(right.x) * cellX + Mathf.Abs(right.z) * cellZ) * 0.5f;
        Vector3 lower = Vector3.Min(start, end) - new Vector3(Mathf.Abs(width.x), 0f, Mathf.Abs(width.z));
        Vector3 upper = Vector3.Max(start, end) + new Vector3(Mathf.Abs(width.x), 0f, Mathf.Abs(width.z));
        int x0 = Mathf.Clamp(Mathf.FloorToInt((lower.x - terrainOrigin.x) / cellX), 0, resolution - 1);
        int z0 = Mathf.Clamp(Mathf.FloorToInt((lower.z - terrainOrigin.z) / cellZ), 0, resolution - 1);
        int x1 = Mathf.Clamp(Mathf.FloorToInt((upper.x - terrainOrigin.x) / cellX), 0, resolution - 1);
        int z1 = Mathf.Clamp(Mathf.FloorToInt((upper.z - terrainOrigin.z) / cellZ), 0, resolution - 1);
        origin = new Vector2Int(x0, z0);
        previous = data.GetHoles(x0, z0, x1 - x0 + 1, z1 - z0 + 1);
        opened = (bool[,])previous.Clone();

        bool changed = false;
        for (int z = z0; z <= z1; z++)
            for (int x = x0; x <= x1; x++)
            {
                Vector3 center = terrainOrigin + new Vector3((x + 0.5f) * cellX, 0f, (z + 0.5f) * cellZ);
                Vector3 delta = center - start;
                float along = Vector3.Dot(delta, direction);
                if (along <= -alongMargin || along >= length + alongMargin ||
                    Mathf.Abs(Vector3.Dot(delta, right)) >= halfWidth + acrossMargin) continue;

                float a = terrainOrigin.y + data.GetHeight(x, z);
                float b = terrainOrigin.y + data.GetHeight(x + 1, z);
                float c = terrainOrigin.y + data.GetHeight(x, z + 1);
                float d = terrainOrigin.y + data.GetHeight(x + 1, z + 1);
                // Terrain holes remove entire heightfield cells, including terrain above the tunnel roof.
                if (Mathf.Max(a, b, c, d) < start.y - ExitTolerance) continue;

                // Existing openings are left under their original owner's control.
                if (!previous[z - z0, x - x0])
                {
                    if (neighbor != null && neighbor.OwnsHole(x, z)) continue;
                    return false;
                }
                opened[z - z0, x - x0] = false;
                changed = true;
            }
        if (!changed && neighbor == null) return false;

        surface = terrain;
        if (!changed) return true;
        if (!terrain.TryGetComponent(out TerrainTunnelSurface editable))
            editable = terrain.gameObject.AddComponent<TerrainTunnelSurface>();
        editableData = editable.GetEditableData();
        slopeSurface = editable;
        segment = GetComponent<RoadSegment>();
        cutStart = start;
        cutForward = direction;
        cutLength = length;
        RefreshSlopeCover();
        CreatePortalTransition(editable, start, direction, length);
        Apply(opened);
        return true;
    }

    internal void CreateTunnelSurfaces(Vector3 start, Vector3 end, Material exteriorMaterial,
        MeshRenderer[] modelRenderers, Collider[] modelColliders)
    {
        Vector3 forward = (end - start).normalized;
        Vector3 right = Vector3.Cross(Vector3.up, forward);
        ApplyOpaqueInteriorMaterials(modelRenderers, exteriorMaterial);
        CreateExterior(start, end, right, exteriorMaterial);
        CreateTeleportFloor(start, end, right, modelColliders);
    }

    private void ApplyOpaqueInteriorMaterials(MeshRenderer[] renderers, Material exteriorMaterial)
    {
        if (exteriorMaterial == null) return;

        foreach (MeshRenderer renderer in renderers)
        {
            Material[] materials = renderer.sharedMaterials;
            for (int i = 0; i < materials.Length; i++)
            {
                Material source = materials[i];
                if (source == null) continue;
                if (!tunnelMaterials.TryGetValue(source, out Material opaque))
                {
                    bool compatible = source.shader == exteriorMaterial.shader;
                    opaque = new Material(compatible ? source : exteriorMaterial);
                    opaque.name = source.name + " (opaque tunnel)";
                    if (!compatible && source.mainTexture != null)
                    {
                        opaque.mainTexture = source.mainTexture;
                        opaque.mainTextureScale = source.mainTextureScale;
                        opaque.mainTextureOffset = source.mainTextureOffset;
                    }

                    opaque.SetFloat("_Cull", (float)UnityEngine.Rendering.CullMode.Off);
                    opaque.SetFloat("_Surface", 0f);
                    opaque.SetFloat("_AlphaClip", 0f);
                    opaque.SetFloat("_SrcBlend", (float)UnityEngine.Rendering.BlendMode.One);
                    opaque.SetFloat("_DstBlend", (float)UnityEngine.Rendering.BlendMode.Zero);
                    opaque.SetFloat("_ZWrite", 1f);
                    opaque.DisableKeyword("_ALPHATEST_ON");
                    opaque.DisableKeyword("_SURFACE_TYPE_TRANSPARENT");
                    opaque.DisableKeyword("_ALPHAPREMULTIPLY_ON");
                    opaque.DisableKeyword("_ALPHAMODULATE_ON");
                    opaque.SetOverrideTag("RenderType", "Opaque");
                    opaque.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Geometry;
                    tunnelMaterials.Add(source, opaque);
                }

                materials[i] = opaque;
            }
            renderer.sharedMaterials = materials;
        }
    }

    private void CreateExterior(Vector3 start, Vector3 end, Vector3 right, Material material)
    {
        if (material == null) return;

        int vertexCount = (ArchSegments + 1) * 2;
        var vertices = new Vector3[vertexCount];
        var uv = new Vector2[vertexCount];
        var indices = new int[ArchSegments * 6];
        float length = Vector3.Distance(start, end);
        for (int i = 0; i <= ArchSegments; i++)
        {
            float t = (float)i / ArchSegments;
            float angle = t * Mathf.PI;
            Vector3 offset = -right * (Mathf.Cos(angle) * (Width * 0.5f + PortalOverlap)) +
                Vector3.up * (Mathf.Sin(angle) * (Height + PortalOverlap));
            int first = i * 2;
            vertices[first] = transform.InverseTransformPoint(start + offset);
            vertices[first + 1] = transform.InverseTransformPoint(end + offset);
            float across = t * Mathf.PI * Height;
            uv[first] = new Vector2(across, 0f) * 0.5f;
            uv[first + 1] = new Vector2(across, length) * 0.5f;

            if (i == ArchSegments) continue;
            int index = i * 6;
            indices[index] = first;
            indices[index + 1] = first + 1;
            indices[index + 2] = first + 2;
            indices[index + 3] = first + 2;
            indices[index + 4] = first + 1;
            indices[index + 5] = first + 3;
        }

        var shellVertices = new List<Vector3>(vertices);
        var shellUVs = new List<Vector2>(uv);
        var shellTriangles = new List<int>(indices);
        AppendExposedCasing(start, end, right, shellVertices, shellUVs, shellTriangles);

        exteriorMesh = new Mesh { name = "Tunnel shell and casing" };
        if (shellVertices.Count > ushort.MaxValue)
            exteriorMesh.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
        exteriorMesh.SetVertices(shellVertices);
        exteriorMesh.SetUVs(0, shellUVs);
        exteriorMesh.SetTriangles(shellTriangles, 0);
        exteriorMesh.RecalculateNormals();
        exteriorMesh.RecalculateTangents();
        var exterior = new GameObject("Tunnel exterior");
        exterior.layer = gameObject.layer;
        exterior.transform.SetParent(transform, false);
        exterior.AddComponent<MeshFilter>().sharedMesh = exteriorMesh;
        exterior.AddComponent<MeshRenderer>().sharedMaterial = material;
    }

    private void AppendExposedCasing(Vector3 start, Vector3 end, Vector3 right,
        List<Vector3> vertices, List<Vector2> uv, List<int> triangles)
    {
        float length = Vector3.Distance(start, end);
        Vector3 forward = (end - start).normalized;
        const float thickness = 0.12f;
        float halfWidth = Width * 0.5f + thickness;
        float top = Height + thickness;
        int steps = Mathf.CeilToInt(length / 0.5f);
        bool inRun = false;
        int runStart = 0;
        for (int step = 0; step < steps; step++)
        {
            bool exposed = IsExposed(start + forward * (length * (step + 0.5f) / steps));
            if (exposed && !inRun) runStart = step;
            if (!exposed && inRun)
                AddRun(length * runStart / steps, length * step / steps);
            inRun = exposed;
        }
        if (inRun) AddRun(length * runStart / steps, length);

        bool IsExposed(Vector3 center)
        {
            return BelowRoof(center - right * halfWidth) ||
                BelowRoof(center) || BelowRoof(center + right * halfWidth);
        }

        bool BelowRoof(Vector3 point)
        {
            return !TryHeight(surface, point, out float terrainHeight) || terrainHeight < point.y + top;
        }

        void AddRun(float from, float to)
        {
            Vector3 a = start + forward * from;
            Vector3 b = start + forward * to;
            Vector3 side = right * halfWidth;
            Vector3 up = Vector3.up * top;
            AddFace(a - side, b - side, a - side + up, b - side + up);
            AddFace(a - side + up, b - side + up, a + side + up, b + side + up);
            AddFace(b + side, a + side, b + side + up, a + side + up);
            if (from == 0f) AddPortalFrame(a - forward * 0.01f, right);
            if (to == length) AddPortalFrame(b + forward * 0.01f, -right);
        }

        void AddPortalFrame(Vector3 center, Vector3 across)
        {
            // Close the rectangular corners around the arch while leaving the passage clear.
            float archWidth = Width * 0.5f;
            Vector3 up = Vector3.up * top;
            Vector3 left = center - across * archWidth;
            Vector3 rightEdge = center + across * archWidth;
            AddFace(left, center - across * halfWidth, left + up, center - across * halfWidth + up);
            AddFace(center + across * halfWidth, rightEdge, center + across * halfWidth + up, rightEdge + up);

            Vector3 previousArch = left;
            Vector3 previousTop = left + up;
            for (int i = 1; i <= ArchSegments; i++)
            {
                float angle = Mathf.PI * i / ArchSegments;
                Vector3 basePoint = center - across * (archWidth * Mathf.Cos(angle));
                Vector3 arch = basePoint + Vector3.up * (Height * Mathf.Sin(angle));
                Vector3 edge = basePoint + up;
                AddFace(arch, previousArch, edge, previousTop);
                previousArch = arch;
                previousTop = edge;
            }
        }

        void AddFace(Vector3 a, Vector3 b, Vector3 c, Vector3 d)
        {
            int first = vertices.Count;
            vertices.Add(transform.InverseTransformPoint(a));
            vertices.Add(transform.InverseTransformPoint(b));
            vertices.Add(transform.InverseTransformPoint(c));
            vertices.Add(transform.InverseTransformPoint(d));
            float u = Vector3.Distance(a, b) * 0.5f;
            uv.Add(Vector2.zero);
            uv.Add(new Vector2(u, 0f));
            uv.Add(new Vector2(0f, Vector3.Distance(a, c) * 0.5f));
            uv.Add(new Vector2(u, Vector3.Distance(b, d) * 0.5f));
            triangles.Add(first);
            triangles.Add(first + 1);
            triangles.Add(first + 2);
            triangles.Add(first + 2);
            triangles.Add(first + 1);
            triangles.Add(first + 3);
        }
    }

    private void CreateTeleportFloor(Vector3 start, Vector3 end, Vector3 right, Collider[] modelColliders)
    {
        var floor = new GameObject("Tunnel teleport floor");
        floor.SetActive(false);
        floor.layer = surface.gameObject.layer;
        floor.transform.SetParent(transform, false);
        // The FBX tunnel is rotated to align its model axes. XRI tests hit normals against this object's up axis.
        floor.transform.rotation = Quaternion.identity;
        // Put the landing surface just above the model floor so the XR ray selects it first.
        Vector3 lift = Vector3.up * 0.1f;
        Vector3 side = right * (Width * 0.5f - 0.35f);
        teleportFloorMesh = new Mesh
        {
            name = "Tunnel teleport floor",
            vertices = new[]
            {
                floor.transform.InverseTransformPoint(start + lift - side),
                floor.transform.InverseTransformPoint(end + lift - side),
                floor.transform.InverseTransformPoint(start + lift + side),
                floor.transform.InverseTransformPoint(end + lift + side)
            },
            triangles = new[] { 0, 1, 2, 2, 1, 3 }
        };

        var collider = floor.AddComponent<MeshCollider>();
        collider.sharedMesh = teleportFloorMesh;
        var area = floor.AddComponent<TeleportationArea>();
        area.colliders.Add(collider);
        area.colliders.AddRange(modelColliders);
        area.interactionLayers = 1 << 31;
        if (surface.TryGetComponent(out TeleportationArea terrainArea))
        {
            area.interactionManager = terrainArea.interactionManager;
            area.interactionLayers = terrainArea.interactionLayers;
            area.teleportationProvider = terrainArea.teleportationProvider;
            area.teleportTrigger = terrainArea.teleportTrigger;
        }
        area.matchOrientation = MatchOrientation.WorldSpaceUp;
        area.matchDirectionalInput = false;
        area.filterSelectionByHitNormal = true;
        area.upNormalToleranceDegrees = 30f;
        floor.SetActive(true);
    }

    private bool OwnsHole(int x, int z)
    {
        x -= origin.x;
        z -= origin.y;
        return previous != null && opened != null && x >= 0 && z >= 0 &&
            x < opened.GetLength(1) && z < opened.GetLength(0) && previous[z, x] && !opened[z, x];
    }

    private void LateUpdate()
    {
        if (segment != null && slopeSurface != null) RefreshSlopeCover();
    }

    private void RefreshSlopeCover()
    {
        float before = ConnectedTunnelLength(segment != null ? segment.StartPoint : null);
        float after = ConnectedTunnelLength(segment != null ? segment.EndPoint : null);
        if (before == startExtension && after == endExtension) return;
        startExtension = before;
        endExtension = after;

        if (slopeCover != null) slopeCover.SetActive(false);
        if (Application.isPlaying)
        {
            Destroy(slopeCover);
            Destroy(slopeMesh);
        }
        else
        {
            DestroyImmediate(slopeCover);
            DestroyImmediate(slopeMesh);
        }
        slopeCover = null;
        slopeMesh = null;
        CreateSlopeCover(slopeSurface, cutStart, cutForward, cutLength);
    }

    private float ConnectedTunnelLength(SnapPoint point)
    {
        if (point == null || point.ConnectedTo == null) return 0f;
        SnapPoint peer = point.ConnectedTo;
        var neighbor = peer.GetComponentInParent<TunnelTerrainCut>();
        var road = peer.GetComponentInParent<RoadSegment>();
        if (neighbor == null || neighbor.Surface != surface || road == null ||
            road.StartPoint == null || road.EndPoint == null) return 0f;
        return Vector3.Distance(road.StartPoint.Position, road.EndPoint.Position);
    }

    private void CreateSlopeCover(TerrainTunnelSurface editable, Vector3 start, Vector3 forward, float length)
    {
        int resolution = editableData.holesResolution;
        Vector3 size = editableData.size;
        Vector3 terrainOrigin = surface.GetPosition();
        var vertices = new List<Vector3>();
        var uvs = new List<Vector2>();
        var normals = new List<Vector3>();
        var triangles = new List<int>();
        Matrix4x4 toLocal = transform.worldToLocalMatrix;
        Matrix4x4 toLocalNormal = transform.localToWorldMatrix.transpose;
        Vector3 right = Vector3.Cross(Vector3.up, forward);
        float halfWidth = Width * 0.5f;
        var corridor = new[]
        {
            new Plane(forward, start - forward * startExtension),
            new Plane(-forward, start + forward * (length + endExtension)),
            new Plane(right, start - right * halfWidth),
            new Plane(-right, start + right * halfWidth)
        };
        var roof = new Plane(Vector3.up, start + Vector3.up * Height);
        var remaining = new List<Vector3>(8);
        var inside = new List<Vector3>(8);
        var outside = new List<Vector3>(8);
        for (int z = 0; z < opened.GetLength(0); z++)
            for (int x = 0; x < opened.GetLength(1); x++)
            {
                if (!previous[z, x] || opened[z, x]) continue;
                int gridX = origin.x + x;
                int gridZ = origin.y + z;
                Vector3 a = SampleVertex(gridX, gridZ);
                Vector3 b = SampleVertex(gridX + 1, gridZ);
                Vector3 c = SampleVertex(gridX, gridZ + 1);
                Vector3 d = SampleVertex(gridX + 1, gridZ + 1);
                AddClippedTriangle(a, c, b);
                AddClippedTriangle(b, c, d);
            }

        if (triangles.Count == 0) return;
        slopeMesh = new Mesh { name = "Tunnel slope" };
        if (vertices.Count > ushort.MaxValue)
            slopeMesh.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;

        // A child follows the tunnel's visibility and lifetime during undo and redo.
        slopeCover = new GameObject("Terrain over tunnel");
        slopeCover.layer = surface.gameObject.layer;
        slopeCover.transform.SetParent(transform, false);

        slopeMesh.SetVertices(vertices);
        slopeMesh.SetUVs(0, uvs);
        slopeMesh.SetNormals(normals);
        slopeMesh.SetTriangles(triangles, 0);
        slopeCover.AddComponent<MeshFilter>().sharedMesh = slopeMesh;
        slopeCover.AddComponent<MeshRenderer>().sharedMaterial = editable.GetSlopeMaterial();
        slopeCover.AddComponent<MeshCollider>().sharedMesh = slopeMesh;

        Vector3 SampleVertex(int gridX, int gridZ)
        {
            return terrainOrigin + new Vector3(
                (float)gridX / resolution * size.x,
                editableData.GetHeight(gridX, gridZ),
                (float)gridZ / resolution * size.z);
        }

        void AddClippedTriangle(Vector3 a, Vector3 b, Vector3 c)
        {
            remaining.Clear();
            remaining.Add(a);
            remaining.Add(b);
            remaining.Add(c);
            foreach (Plane plane in corridor)
            {
                Split(plane);
                Emit(outside);
                remaining.Clear();
                remaining.AddRange(inside);
                if (remaining.Count < 3) return;
            }

            Split(roof);
            Emit(inside);
        }

        void Split(Plane plane)
        {
            inside.Clear();
            outside.Clear();
            Vector3 from = remaining[remaining.Count - 1];
            float fromDistance = plane.GetDistanceToPoint(from);
            foreach (Vector3 to in remaining)
            {
                float toDistance = plane.GetDistanceToPoint(to);
                if ((fromDistance < 0f && toDistance > 0f) ||
                    (fromDistance > 0f && toDistance < 0f))
                {
                    Vector3 intersection = Vector3.LerpUnclamped(from, to,
                        fromDistance / (fromDistance - toDistance));
                    inside.Add(intersection);
                    outside.Add(intersection);
                }
                if (toDistance >= 0f) inside.Add(to);
                if (toDistance <= 0f) outside.Add(to);
                from = to;
                fromDistance = toDistance;
            }
        }

        void Emit(List<Vector3> polygon)
        {
            if (polygon.Count < 3) return;
            int first = vertices.Count;
            foreach (Vector3 point in polygon) AddVertex(point);
            for (int i = first + 1; i + 1 < vertices.Count; i++)
            {
                triangles.Add(first);
                triangles.Add(i);
                triangles.Add(i + 1);
            }
        }

        void AddVertex(Vector3 position)
        {
            Vector3 offset = position - terrainOrigin;
            var uv = new Vector2(offset.x / size.x, offset.z / size.z);
            vertices.Add(toLocal.MultiplyPoint3x4(position));
            normals.Add(toLocalNormal.MultiplyVector(editableData.GetInterpolatedNormal(uv.x, uv.y)).normalized);
            uvs.Add(uv);
        }
    }

    private void CreatePortalTransition(TerrainTunnelSurface editable, Vector3 start, Vector3 forward, float length)
    {
        int resolution = editableData.holesResolution;
        Vector3 terrainOrigin = surface.GetPosition();
        Vector3 size = editableData.size;
        float halfWidth = Width * 0.5f;
        var vertices = new List<Vector3>();
        var uvs = new List<Vector2>();
        var triangles = new List<int>();
        AddPortalRoof(start, forward);
        AddPortalRoof(start + forward * length, -forward);

        if (triangles.Count == 0) return;
        portalMesh = new Mesh { name = "Tunnel terrain transition" };
        if (vertices.Count > ushort.MaxValue)
            portalMesh.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
        portalMesh.SetVertices(vertices);
        portalMesh.SetUVs(0, uvs);
        portalMesh.SetTriangles(triangles, 0);
        portalMesh.RecalculateNormals();
        portalTransition = new GameObject("Tunnel terrain transition");
        portalTransition.layer = surface.gameObject.layer;
        portalTransition.transform.SetParent(transform, false);
        portalTransition.AddComponent<MeshFilter>().sharedMesh = portalMesh;
        portalTransition.AddComponent<MeshRenderer>().sharedMaterial = editable.GetSlopeMaterial();
        portalTransition.AddComponent<MeshCollider>().sharedMesh = portalMesh;

        void AddPortalRoof(Vector3 portal, Vector3 inward)
        {
            float roofHeight = portal.y + Height;
            if (!TryHeight(surface, portal, out float entranceHeight) || entranceHeight >= roofHeight)
                return;

            // Match the sixteen-segment semicircle and overlap the opaque shell edge above it.
            float maxDepth = Mathf.Min(length * 0.5f, InitialSegmentLength);
            float step = Mathf.Clamp(Mathf.Min(size.x, size.z) / resolution * 0.5f, 0.05f, 0.25f);
            Vector3 across = Vector3.Cross(Vector3.up, inward);
            Vector3 previousRim = default;
            Vector3 previousJoin = default;
            Vector3 previousArch = default;
            bool previousFound = false;
            for (int i = 0; i <= ArchSegments; i++)
            {
                float angle = Mathf.PI * i / ArchSegments;
                Vector3 rim = portal - across * (Mathf.Cos(angle) * halfWidth);
                Vector3 arch = rim + Vector3.up * (Mathf.Sin(angle) * (Height - PortalOverlap));
                rim.y = roofHeight;
                bool found = TryFindRoofJoin(rim, inward, maxDepth, step, out Vector3 join);
                if (found && previousFound)
                    AddQuad(rim, previousRim, join, previousJoin);

                // Face the entrance and fill the space between the curved shell and the flat cover.
                if (i > 0) AddQuad(arch, previousArch, rim, previousRim);
                previousRim = rim;
                previousJoin = join;
                previousArch = arch;
                previousFound = found;
            }
        }

        bool TryFindRoofJoin(Vector3 rim, Vector3 inward, float maxDepth, float step, out Vector3 join)
        {
            join = rim;
            if (!TryHeight(surface, rim, out float height) || height >= rim.y) return false;

            float previousDistance = 0f;
            for (float distance = step; distance <= maxDepth; distance += step)
            {
                Vector3 point = rim + inward * distance;
                if (!TryHeight(surface, point, out float nextHeight)) return false;
                if (nextHeight >= rim.y)
                {
                    float crossing = Mathf.Lerp(previousDistance, distance,
                        (rim.y - height) / (nextHeight - height));
                    // A small overlap hides differences between height samples and the clipped mesh.
                    join = rim + inward * Mathf.Min(crossing + step, maxDepth);
                    return true;
                }
                height = nextHeight;
                previousDistance = distance;
            }
            return false;
        }

        void AddQuad(Vector3 a, Vector3 b, Vector3 c, Vector3 d)
        {
            int first = vertices.Count;
            Append(a);
            Append(b);
            Append(c);
            Append(d);
            triangles.Add(first);
            triangles.Add(first + 1);
            triangles.Add(first + 2);
            triangles.Add(first + 1);
            triangles.Add(first + 3);
            triangles.Add(first + 2);
        }

        void Append(Vector3 point)
        {
            vertices.Add(transform.InverseTransformPoint(point));
            Vector3 offset = point - terrainOrigin;
            uvs.Add(new Vector2(offset.x / size.x, offset.z / size.z));
        }
    }

    private void OnEnable()
    {
        Apply(opened);
        if (slopeCover != null) slopeCover.SetActive(true);
        if (portalTransition != null) portalTransition.SetActive(true);
    }

    private void OnDisable()
    {
        if (slopeCover != null) slopeCover.SetActive(false);
        if (portalTransition != null) portalTransition.SetActive(false);
        Apply(previous);
    }

    private void OnDestroy()
    {
        if (Application.isPlaying)
        {
            Destroy(slopeMesh);
            Destroy(portalMesh);
            Destroy(exteriorMesh);
            Destroy(teleportFloorMesh);
            foreach (Material material in tunnelMaterials.Values) Destroy(material);
        }
        else
        {
            DestroyImmediate(slopeMesh);
            DestroyImmediate(portalMesh);
            DestroyImmediate(exteriorMesh);
            DestroyImmediate(teleportFloorMesh);
            foreach (Material material in tunnelMaterials.Values) DestroyImmediate(material);
        }
    }

    private void Apply(bool[,] snapshot)
    {
        // Script reload can retain Terrain references without the multidimensional arrays.
        if (snapshot == null || previous == null || opened == null ||
            surface == null || editableData == null || surface.terrainData != editableData)
            return;

        // Preserve cells modified by other cuts inside this cut's bounding box.
        bool[,] current = editableData.GetHoles(origin.x, origin.y, snapshot.GetLength(1), snapshot.GetLength(0));
        for (int z = 0; z < current.GetLength(0); z++)
            for (int x = 0; x < current.GetLength(1); x++)
                if (previous[z, x] != opened[z, x])
                    current[z, x] = snapshot[z, x];
        editableData.SetHoles(origin.x, origin.y, current);
    }
}
