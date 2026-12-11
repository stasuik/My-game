using System.Collections.Generic;
using UnityEngine;
using UnityEngine.XR.Interaction.Toolkit.Locomotion.Teleportation;

public sealed class RoadIntersection : MonoBehaviour
{
    private Mesh mesh;
    private Material material;

    public static GameObject Create(Vector3 position, Quaternion rotation, int lanes, bool preview)
    {
        var root = new GameObject(preview ? "[GHOST_INTERSECTION]" : "Перекрёсток");
        root.transform.SetPositionAndRotation(position, rotation);
        root.AddComponent<RoadIntersection>().Build(Mathf.Clamp(lanes, 1, 3), preview);
        return root;
    }

    private void Build(int lanes, bool preview)
    {
        const float thickness = 0.24f;
        float halfWidth = RoadCarriageway.LaneWidth * lanes * 0.5f;
        float arm = halfWidth + 2f;
        var outline = new[]
        {
            new Vector3(-halfWidth, 0, arm), new Vector3(halfWidth, 0, arm),
            new Vector3(halfWidth, 0, halfWidth), new Vector3(arm, 0, halfWidth),
            new Vector3(arm, 0, -halfWidth), new Vector3(halfWidth, 0, -halfWidth),
            new Vector3(halfWidth, 0, -arm), new Vector3(-halfWidth, 0, -arm),
            new Vector3(-halfWidth, 0, -halfWidth), new Vector3(-arm, 0, -halfWidth),
            new Vector3(-arm, 0, halfWidth), new Vector3(-halfWidth, 0, halfWidth)
        };

        var vertices = new List<Vector3> { Vector3.zero };
        vertices.AddRange(outline);
        var triangles = new List<int>();
        for (int i = 0; i < outline.Length; i++)
        {
            int next = (i + 1) % outline.Length;
            triangles.AddRange(new[] { 0, i + 1, next + 1 });

            int wall = vertices.Count;
            vertices.Add(outline[i]);
            vertices.Add(outline[i] - Vector3.up * thickness);
            vertices.Add(outline[next]);
            vertices.Add(outline[next] - Vector3.up * thickness);
            triangles.AddRange(new[] { wall, wall + 1, wall + 2, wall + 2, wall + 1, wall + 3 });
        }

        mesh = new Mesh { name = "Intersection deck" };
        mesh.SetVertices(vertices);
        mesh.SetTriangles(triangles, 0);
        mesh.RecalculateNormals();
        gameObject.AddComponent<MeshFilter>().sharedMesh = mesh;
        Shader shader = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
        material = new Material(shader)
        {
            color = preview ? new Color(0.22f, 0.48f, 0.63f) : new Color(0.20f, 0.21f, 0.22f)
        };
        gameObject.AddComponent<MeshRenderer>().sharedMaterial = material;

        if (preview) return;
        gameObject.AddComponent<MeshCollider>().sharedMesh = mesh;
        var teleport = gameObject.AddComponent<TeleportationArea>();
        teleport.interactionLayers = 1 << 31;
        teleport.matchDirectionalInput = false;
        teleport.filterSelectionByHitNormal = true;
        teleport.upNormalToleranceDegrees = 30f;

        for (int i = 0; i < 4; i++)
        {
            Quaternion rotation = Quaternion.Euler(0, i * 90f, 0);
            var exit = new GameObject($"Snap Exit {i + 1}");
            exit.transform.SetParent(transform, false);
            exit.transform.localPosition = rotation * Vector3.forward * arm;
            exit.transform.localRotation = rotation;
            exit.AddComponent<SnapPoint>().RequiredLanes = lanes;
        }
    }

    private void OnDestroy()
    {
        if (Application.isPlaying)
        {
            Destroy(mesh);
            Destroy(material);
        }
        else
        {
            DestroyImmediate(mesh);
            DestroyImmediate(material);
        }
    }
}
