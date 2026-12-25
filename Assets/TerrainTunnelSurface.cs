using UnityEngine;

[RequireComponent(typeof(Terrain), typeof(TerrainCollider))]
public sealed class TerrainTunnelSurface : MonoBehaviour
{
    [SerializeField] private Texture2D grassTexture;

    private TerrainLayer runtimeGrass;
    private Material slopeMaterial;
    private TerrainData original;
    private TerrainData runtime;
    private TerrainData originalCollider;

    private void Awake()
    {
        if (grassTexture == null || GetComponent<Terrain>().terrainData == null) return;

        GetEditableData();
    }

    private void ApplyGrassLayer(TerrainData data)
    {
        if (grassTexture == null) return;

        runtimeGrass = new TerrainLayer
        {
            diffuseTexture = grassTexture,
            tileSize = new Vector2(2f, 2f),
            smoothness = 0f
        };
        data.terrainLayers = new[] { runtimeGrass };

        var weights = new float[data.alphamapHeight, data.alphamapWidth, 1];
        for (int z = 0; z < data.alphamapHeight; z++)
            for (int x = 0; x < data.alphamapWidth; x++)
                weights[z, x, 0] = 1f;
        data.SetAlphamaps(0, 0, weights);
    }

    internal TerrainData GetEditableData()
    {
        if (runtime != null) return runtime;

        var terrain = GetComponent<Terrain>();
        var collider = GetComponent<TerrainCollider>();
        original = terrain.terrainData;
        originalCollider = collider.terrainData;
        runtime = Instantiate(original);
        ApplyGrassLayer(runtime);
        terrain.terrainData = runtime;
        collider.terrainData = runtime;
        return runtime;
    }

    internal Material GetSlopeMaterial()
    {
        if (slopeMaterial != null) return slopeMaterial;
        Material terrainMaterial = GetComponent<Terrain>().materialTemplate;
        if (terrainMaterial != null && terrainMaterial.shader.name == "RoadBuilder/Terrain Grass")
        {
            slopeMaterial = new Material(terrainMaterial) { name = "Tunnel slope grass" };
            slopeMaterial.SetTexture("_TerrainHolesTexture", Texture2D.whiteTexture);
            slopeMaterial.SetFloat("_Cull", (float)UnityEngine.Rendering.CullMode.Off);
            return slopeMaterial;
        }

        Shader shader = Shader.Find("Universal Render Pipeline/Lit");
        if (shader == null) return null;

        slopeMaterial = new Material(shader) { name = "Tunnel slope grass" };
        slopeMaterial.SetFloat("_Smoothness", 0f);
        slopeMaterial.SetFloat("_Cull", (float)UnityEngine.Rendering.CullMode.Off);
        TerrainLayer layer = FindTexturedLayer(runtime);
        Texture2D texture = layer != null ? layer.diffuseTexture : grassTexture;
        if (texture != null)
        {
            Vector2 tileSize = layer != null ? layer.tileSize : new Vector2(2f, 2f);
            Vector3 terrainOrigin = GetComponent<Terrain>().GetPosition();
            Vector2 tileOffset = grassTexture != null
                ? new Vector2(terrainOrigin.x, terrainOrigin.z)
                : layer != null ? layer.tileOffset : Vector2.zero;
            slopeMaterial.SetTexture("_BaseMap", texture);
            slopeMaterial.SetTextureScale("_BaseMap",
                new Vector2(runtime.size.x / tileSize.x, runtime.size.z / tileSize.y));
            slopeMaterial.SetTextureOffset("_BaseMap", new Vector2(tileOffset.x / tileSize.x, tileOffset.y / tileSize.y));
        }
        return slopeMaterial;
    }

    private static TerrainLayer FindTexturedLayer(TerrainData data)
    {
        foreach (TerrainLayer layer in data.terrainLayers)
            if (layer != null && layer.diffuseTexture != null)
                return layer;

        return null;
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
        if (slopeMaterial != null)
        {
            if (Application.isPlaying) Destroy(slopeMaterial);
            else DestroyImmediate(slopeMaterial);
        }
        if (runtimeGrass == null) return;
        if (Application.isPlaying) Destroy(runtimeGrass);
        else DestroyImmediate(runtimeGrass);
    }
}
