using UnityEngine;

[RequireComponent(typeof(Terrain), typeof(TerrainCollider))]
public sealed class TerrainTunnelSurface : MonoBehaviour
{
    private TerrainData original;
    private TerrainData runtime;
    private TerrainData originalCollider;

    internal TerrainData GetEditableData()
    {
        if (runtime != null) return runtime;

        var terrain = GetComponent<Terrain>();
        var collider = GetComponent<TerrainCollider>();
        original = terrain.terrainData;
        originalCollider = collider.terrainData;
        runtime = Instantiate(original);
        terrain.terrainData = runtime;
        collider.terrainData = runtime;
        return runtime;
    }

    private void OnDestroy()
    {
        if (runtime == null) return;
        if (TryGetComponent(out Terrain terrain) && terrain.terrainData == runtime)
            terrain.terrainData = original;
        if (TryGetComponent(out TerrainCollider collider) && collider.terrainData == runtime)
            collider.terrainData = originalCollider;
        if (Application.isPlaying) Destroy(runtime);
        else DestroyImmediate(runtime);
    }
}
