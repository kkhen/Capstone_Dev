using UnityEngine;

/// <summary>Source/settings for the Inspector's explicit map refresh. Copies remain independently editable.</summary>
[DisallowMultipleComponent]
public sealed class MinimapFloorPlan : MonoBehaviour
{
    [SerializeField] private GameObject environmentPrefab;
    [SerializeField] private Material floorMaterial;
    [SerializeField] private Material wallMaterial;
    [SerializeField] private Material hallwayMaterial;
    [Tooltip("Visual corridor tint/labels only; does not define a walkable route.")]
    [SerializeField] private float hallwayCenterX = 2.8f;
    [Min(0.1f)] [SerializeField] private float hallwayWidth = 3.1f;

    public GameObject EnvironmentPrefab => environmentPrefab;
    public Material FloorMaterial => floorMaterial;
    public Material WallMaterial => wallMaterial;
    public Material HallwayMaterial => hallwayMaterial;
    public float HallwayCenterX => hallwayCenterX;
    public float HallwayWidth => hallwayWidth;
}
