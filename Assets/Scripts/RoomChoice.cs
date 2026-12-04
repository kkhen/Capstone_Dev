using System.Collections.Generic;
using UnityEngine;

/// <summary>A destination on a prefab, available before its AR environment is instantiated.</summary>
public sealed class RoomChoice
{
    public GameObject FloorPrefab { get; }
    public string Name { get; }
    public string SearchName { get; }
    public string SuggestionLabel { get; }
    public string FloorName => FloorPrefab.name;
    public string Label => string.Equals(Name.Trim(), "CR", System.StringComparison.OrdinalIgnoreCase)
        ? Name + " — " + FloorName : Name;
    public Vector3 LocalPosition { get; }
    public string TargetPath { get; }

    public RoomChoice(GameObject floorPrefab, NavigationTarget target)
    {
        FloorPrefab = floorPrefab;
        Name = target.gameObject.name;
        SearchName = RoomSearch.Normalize(Name);
        SuggestionLabel = Name + "  —  " + FloorName;
        LocalPosition = floorPrefab.transform.InverseTransformPoint(target.transform.position);
        var path = new Stack<string>();
        for (Transform node = target.transform; node != floorPrefab.transform; node = node.parent)
            path.Push(node.name);
        TargetPath = string.Join("/", path);
    }
}
