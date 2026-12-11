using UnityEngine;

[ExecuteAlways]
[RequireComponent(typeof(MeshFilter))]
public sealed class SignFace : MonoBehaviour
{
    public enum Shape { MainRoadDiagram, PedestrianCrossing, NoStopping, PriorityRoad }

    [SerializeField] private Shape shape;
    private Mesh mesh;

    public void SetShape(Shape value)
    {
        shape = value;
        Rebuild();
    }

    private void OnEnable() => Rebuild();

    private void Rebuild()
    {
        ReleaseMesh();
        Vector2[] outline;
        Rect uv;
        switch (shape)
        {
            case Shape.MainRoadDiagram:
                outline = RoundedSquare(0.075f);
                uv = TextureRect(1200, 750, 352, 128, 846, 624);
                break;
            case Shape.PedestrianCrossing:
                outline = RoundedSquare(0.068f);
                uv = TextureRect(569, 508, 58, 28, 511, 480);
                break;
            case Shape.NoStopping:
                outline = new Vector2[64];
                for (int i = 0; i < outline.Length; i++)
                {
                    float angle = -2f * Mathf.PI * i / outline.Length;
                    outline[i] = new Vector2(Mathf.Cos(angle), Mathf.Sin(angle)) * 0.5f;
                }
                uv = TextureRect(900, 900, 2, 2, 898, 898);
                break;
            default:
                outline = new[]
                {
                    new Vector2(-0.02f, 0.5f), new Vector2(0.02f, 0.5f),
                    new Vector2(0.5f, 0.02f), new Vector2(0.5f, -0.02f),
                    new Vector2(0.02f, -0.5f), new Vector2(-0.02f, -0.5f),
                    new Vector2(-0.5f, -0.02f), new Vector2(-0.5f, 0.02f)
                };
                uv = TextureRect(225, 225, 2, 2, 223, 223);
                break;
        }

        var vertices = new Vector3[outline.Length + 1];
        var coordinates = new Vector2[vertices.Length];
        var triangles = new int[outline.Length * 3];
        coordinates[0] = uv.center;
        for (int i = 0; i < outline.Length; i++)
        {
            Vector2 point = outline[i];
            vertices[i + 1] = point;
            coordinates[i + 1] = uv.min + Vector2.Scale(point + Vector2.one * 0.5f, uv.size);
            triangles[i * 3] = 0;
            triangles[i * 3 + 1] = i + 1;
            triangles[i * 3 + 2] = (i + 1) % outline.Length + 1;
        }

        mesh = new Mesh { name = "Sign outline", hideFlags = HideFlags.HideAndDontSave };
        mesh.vertices = vertices;
        mesh.uv = coordinates;
        mesh.triangles = triangles;
        mesh.RecalculateNormals();
        GetComponent<MeshFilter>().sharedMesh = mesh;
    }

    private static Vector2[] RoundedSquare(float radius)
    {
        const int steps = 6;
        var outline = new Vector2[4 * (steps + 1)];
        for (int corner = 0; corner < 4; corner++)
        {
            float centerAngle = (45f - corner * 90f) * Mathf.Deg2Rad;
            var center = new Vector2(Mathf.Sign(Mathf.Cos(centerAngle)), Mathf.Sign(Mathf.Sin(centerAngle)))
                * (0.5f - radius);
            for (int step = 0; step <= steps; step++)
            {
                float angle = (90f - corner * 90f - step * 90f / steps) * Mathf.Deg2Rad;
                outline[corner * (steps + 1) + step] = center +
                    new Vector2(Mathf.Cos(angle), Mathf.Sin(angle)) * radius;
            }
        }
        return outline;
    }

    private static Rect TextureRect(float width, float height, float left, float top, float right, float bottom)
    {
        return Rect.MinMaxRect(left / width, 1f - bottom / height, right / width, 1f - top / height);
    }

    private void OnDisable() => ReleaseMesh();

    private void ReleaseMesh()
    {
        if (mesh == null) return;
        GetComponent<MeshFilter>().sharedMesh = null;
        if (Application.isPlaying) Destroy(mesh);
        else DestroyImmediate(mesh);
        mesh = null;
    }
}
