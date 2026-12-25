using UnityEngine;

// В какую вкладку меню попадает объект. Auto: сплайновые (дорога, мост) идут в «Тип», остальные в «Объекты».
public enum SegmentAxis { Z, X, Y }

public enum BuildCategory
{
    Auto,
    Roadway,   // вкладка «Тип»: проезжая часть
    Roadside   // вкладка «Объекты»: придорожные объекты
}

[CreateAssetMenu(fileName = "New Buildable Item", menuName = "Construction/Buildable Item")]
public class BuildableItem : ScriptableObject
{
    public string itemName;
    public Sprite previewIcon;

    [Header("Меню")]
    public BuildCategory category = BuildCategory.Auto;

    [Header("Prefabs")]
    public GameObject finalPrefab;
    public GameObject ghostPrefab;
    [Tooltip("Optional alternate road model and placement settings when curbs are enabled.")]
    public BuildableItem curbVariant;
    public bool useCarriageway;
    public bool carriagewayCurbs;
    public bool useIntersection;
    public bool boreTunnel;
    public Material tunnelExteriorMaterial;

    [Header("Режим постройки")]
    public bool isSplineType = false;       // true: протягивание (дорога, мост), false: ставится в одну точку
    public bool snapToTerrain = true;       // true: ставится на землю, false: может висеть над землёй (мосты)

    [Header("Протягивание (только для Spline)")]
    public SegmentAxis segmentAxis = SegmentAxis.Z;
    [Tooltip("Optional connection locations in the final prefab's local coordinates.")]
    public bool useCustomSegmentEnds = false;
    public bool sampleDeckEnds;
    public bool useUpperDeckEdge;
    [Tooltip("Place connections on the bottom of a model with a flat floor.")]
    public bool anchorAtBase;
    public string deckMeshObject;
    public string hiddenMeshObject;
    public int LongitudinalAxis => segmentAxis == SegmentAxis.Y ? 1 : segmentAxis == SegmentAxis.X ? 0 : 2;
    public Vector3 segmentStartLocal;
    public Vector3 segmentEndLocal;
    public bool stretchWithController;
    [Tooltip("Bend the source mesh on turns to retain its materials and UVs.")]
    public bool bendSourceMesh;
    public float stepDistance = 2.8f;
    public float heightOffset = 0.04f;

    [Header("Rotation")]
    public Vector3 rotationOffset = Vector3.zero;
    public bool keepUpright;

    [Header("Bridge Settings")]
    public bool generatePillars = true;
    public float pillarWidth = 0.6f;
    public float minPillarHeight = 1.5f;
    public Material pillarMaterial;
    public bool singleSpan = false;
    [Tooltip("Maximum section length for a straight span. Zero uses one section.")]
    [Min(0f)] public float maxSpanSectionLength;
    public bool IsSectionedSpan => singleSpan && maxSpanSectionLength > 0f;

    public BuildCategory ResolvedCategory
    {
        get
        {
            if (category != BuildCategory.Auto) return category;
            return isSplineType ? BuildCategory.Roadway : BuildCategory.Roadside;
        }
    }
}
