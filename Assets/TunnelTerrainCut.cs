using UnityEngine;

public sealed class TunnelTerrainCut : MonoBehaviour
{
    internal const float Width = 8f;
    internal const float Height = 4f;
    private const float ExitTolerance = 0.15f;
    private const float MaxLength = 200f;

    private Terrain surface;
    private TerrainData editableData;
    private Vector2Int origin;
    private bool[,] previous;
    private bool[,] opened;

    public static bool TryFindExit(Terrain terrain, Vector3 start, Vector3 direction, out Vector3 end)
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
            if (coveredDistance >= 2f) crossedHill = true;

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

    public bool TryOpen(Terrain terrain, Vector3 start, Vector3 end)
    {
        if (editableData != null || terrain == null || terrain.terrainData == null ||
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
        Vector3 lower = Vector3.Min(start, end) - new Vector3(Mathf.Abs(width.x), 0f, Mathf.Abs(width.z));
        Vector3 upper = Vector3.Max(start, end) + new Vector3(Mathf.Abs(width.x), 0f, Mathf.Abs(width.z));
        int x0 = Mathf.Clamp(Mathf.FloorToInt((lower.x - terrainOrigin.x) / cellX), 0, resolution - 1);
        int z0 = Mathf.Clamp(Mathf.FloorToInt((lower.z - terrainOrigin.z) / cellZ), 0, resolution - 1);
        int x1 = Mathf.Clamp(Mathf.FloorToInt((upper.x - terrainOrigin.x) / cellX), 0, resolution - 1);
        int z1 = Mathf.Clamp(Mathf.FloorToInt((upper.z - terrainOrigin.z) / cellZ), 0, resolution - 1);
        origin = new Vector2Int(x0, z0);
        previous = data.GetHoles(x0, z0, x1 - x0 + 1, z1 - z0 + 1);
        opened = (bool[,])previous.Clone();

        float alongMargin = (Mathf.Abs(direction.x) * cellX + Mathf.Abs(direction.z) * cellZ) * 0.5f;
        float sideMargin = (Mathf.Abs(right.x) * cellX + Mathf.Abs(right.z) * cellZ) * 0.5f;
        bool changed = false;
        for (int z = z0; z <= z1; z++)
            for (int x = x0; x <= x1; x++)
            {
                Vector3 center = terrainOrigin + new Vector3((x + 0.5f) * cellX, 0f, (z + 0.5f) * cellZ);
                Vector3 delta = center - start;
                float along = Vector3.Dot(delta, direction);
                if (along < -alongMargin || along > length + alongMargin ||
                    Mathf.Abs(Vector3.Dot(delta, right)) > halfWidth + sideMargin) continue;

                float a = terrainOrigin.y + data.GetHeight(x, z);
                float b = terrainOrigin.y + data.GetHeight(x + 1, z);
                float c = terrainOrigin.y + data.GetHeight(x, z + 1);
                float d = terrainOrigin.y + data.GetHeight(x + 1, z + 1);
                // Terrain holes remove entire heightfield cells, including terrain above the tunnel roof.
                if (Mathf.Max(a, b, c, d) < start.y - ExitTolerance) continue;

                // Existing openings are left under their original owner's control.
                if (!previous[z - z0, x - x0]) return false;
                opened[z - z0, x - x0] = false;
                changed = true;
            }
        if (!changed) return false;

        surface = terrain;
        if (!terrain.TryGetComponent(out TerrainTunnelSurface editable))
            editable = terrain.gameObject.AddComponent<TerrainTunnelSurface>();
        editableData = editable.GetEditableData();
        Apply(opened);
        return true;
    }

    private void OnEnable() => Apply(opened);
    private void OnDisable() => Apply(previous);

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
