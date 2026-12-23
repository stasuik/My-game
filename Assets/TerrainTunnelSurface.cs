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

        TerrainData data = GetEditableData();
        if (data.terrainLayers.Length != 0) return;

        runtimeGrass = new TerrainLayer
        {
            diffuseTexture = grassTexture,
            tileSize = new Vector2(data.size.x, data.size.z) / 1000f,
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
        terrain.terrainData = runtime;
        collider.terrainData = runtime;
        return runtime;
    }

    internal Material GetSlopeMaterial()
    {
        if (slopeMaterial != null) return slopeMaterial;
        Shader shader = Shader.Find("Universal Render Pipeline/Lit");
        if (shader == null) return null;

        slopeMaterial = new Material(shader) { name = "Tunnel slope grass" };
        slopeMaterial.SetFloat("_Smoothness", 0f);
        TerrainLayer[] layers = runtime.terrainLayers;
        if (layers.Length > 0 && layers[0] != null)
        {
            TerrainLayer layer = layers[0];
            slopeMaterial.SetTexture("_BaseMap", layer.diffuseTexture);
            slopeMaterial.SetTextureScale("_BaseMap",
                new Vector2(runtime.size.x / layer.tileSize.x, runtime.size.z / layer.tileSize.y));
        }
        return slopeMaterial;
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
