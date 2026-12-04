using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

[CustomEditor(typeof(MinimapFloorPlan))]
public sealed class MinimapFloorPlanEditor : Editor
{
    private static readonly string[] GeneratedGroups = { "Floor Plan", "Room Labels", "Common Area Labels", "Hazard Labels" };

    public override void OnInspectorGUI()
    {
        DrawDefaultInspector();
        EditorGUILayout.HelpBox("This is an independent visual copy. Refresh replaces the generated groups using the current floor. " +
            "Straighten Walls keeps corridor edges and wall thickness consistent while target anchors keep their original coordinates. " +
            "Place additional custom labels outside those groups to keep them when refreshing. Map edits never change the AR environment.", MessageType.Info);
        using (new EditorGUI.DisabledScope(EditorApplication.isPlayingOrWillChangePlaymode))
            if (GUILayout.Button("Refresh map from current floor")) RefreshSelected((MinimapFloorPlan)target);
    }

    private static void RefreshSelected(MinimapFloorPlan plan)
    {
        if (plan.EnvironmentPrefab == null) return;
        if (EditorUtility.IsPersistent(plan))
        {
            string path = AssetDatabase.GetAssetPath(plan);
            GameObject contents = PrefabUtility.LoadPrefabContents(path);
            try
            {
                Rebuild(contents.GetComponent<MinimapFloorPlan>());
                PrefabUtility.SaveAsPrefabAsset(contents, path);
            }
            finally { PrefabUtility.UnloadPrefabContents(contents); }
        }
        else
        {
            Undo.RegisterFullObjectHierarchyUndo(plan.gameObject, "Refresh minimap floor plan");
            Rebuild(plan);
            EditorUtility.SetDirty(plan);
            EditorSceneManager.MarkSceneDirty(plan.gameObject.scene);
        }
    }

    public static void Rebuild(MinimapFloorPlan plan)
    {
        GameObject source = PrefabUtility.LoadPrefabContents(AssetDatabase.GetAssetPath(plan.EnvironmentPrefab));
        try
        {
            MeshRenderer[] renderers = source.GetComponentsInChildren<MeshRenderer>(true);
            MeshRenderer floor = renderers.FirstOrDefault(r => r.gameObject.name == "Floor");
            if (floor == null) throw new InvalidOperationException("The floor prefab needs its Floor mesh to define the map footprint.");
            Bounds footprint = InFloorCoordinates(source.transform, floor);
            var rawWalls = new List<MinimapWallRect>();
            foreach (MeshRenderer renderer in renderers)
            {
                string name = renderer.gameObject.name;
                if ((!name.StartsWith("Wall_", StringComparison.OrdinalIgnoreCase) && !name.StartsWith("LongWall", StringComparison.OrdinalIgnoreCase)) ||
                    !renderer.gameObject.activeInHierarchy) continue;
                Bounds bounds = InFloorCoordinates(source.transform, renderer);
                float minX = Mathf.Max(bounds.min.x, footprint.min.x), maxX = Mathf.Min(bounds.max.x, footprint.max.x);
                float minZ = Mathf.Max(bounds.min.z, footprint.min.z), maxZ = Mathf.Min(bounds.max.z, footprint.max.z);
                if (maxX - minX <= 0.001f || maxZ - minZ <= 0.001f) continue;
                rawWalls.Add(new MinimapWallRect(name, (minX + maxX) * 0.5f, (minZ + maxZ) * 0.5f, maxX - minX, maxZ - minZ));
            }
            var floorShape = new MinimapWallRect("Floor", footprint.center.x, footprint.center.z, footprint.size.x, footprint.size.z);
            var hallwayShape = new MinimapWallRect("Hallway Surface", plan.HallwayCenterX, footprint.center.z,
                Mathf.Min(plan.HallwayWidth, footprint.size.x), footprint.size.z);
            if (plan.StraightenWalls)
            {
                var points = source.GetComponentsInChildren<NavigationTarget>(true).Select(target =>
                {
                    Vector3 point = source.transform.InverseTransformPoint(target.transform.position);
                    return new MinimapRoomPoint(point.x, point.z);
                }).ToList();
                MinimapWallResult cleaned = MinimapWallLayout.Align(rawWalls, points, floorShape,
                    plan.WallThickness, plan.CorridorLeftX, plan.CorridorRightX);
                floorShape = cleaned.Floor;
                hallwayShape = cleaned.Hallway;
                rawWalls = cleaned.Walls;
                footprint = new Bounds(new Vector3(floorShape.X, 0, floorShape.Z), new Vector3(floorShape.Width, 0, floorShape.Depth));
            }
            foreach (string name in GeneratedGroups)
            {
                Transform old = plan.transform.Find(name);
                if (old != null) DestroyImmediate(old.gameObject);
            }
            Transform layout = Group(plan.transform, "Floor Plan");
            Box(layout, "Floor", floorShape.X, floorShape.Z, floorShape.Width, floorShape.Depth, 0, 0.05f, plan.FloorMaterial);
            Box(layout, "Hallway Surface", hallwayShape.X, hallwayShape.Z, hallwayShape.Width, hallwayShape.Depth,
                0.04f, 0.025f, plan.HallwayMaterial);
            Transform walls = Group(layout, "Walls");
            Transform verticalWalls = Group(walls, "Vertical Walls");
            Transform horizontalWalls = Group(walls, "Horizontal Walls");
            Transform perimeterWalls = Group(walls, "Perimeter Walls");
            foreach (MinimapWallRect wall in rawWalls)
            {
                Transform wallGroup = wall.Name.StartsWith("LongWall", StringComparison.OrdinalIgnoreCase) ? perimeterWalls :
                    wall.Name.StartsWith("Wall_V", StringComparison.OrdinalIgnoreCase) ? verticalWalls :
                    wall.Name.StartsWith("Wall_H", StringComparison.OrdinalIgnoreCase) ? horizontalWalls : walls;
                Box(wallGroup, wall.Name, wall.X, wall.Z, wall.Width, wall.Depth,
                    0.16f, 0.20f, plan.WallMaterial);
            }
            Transform rooms = Group(plan.transform, "Room Labels");
            foreach (NavigationTarget target in source.GetComponentsInChildren<NavigationTarget>(true))
            {
                string name = target.gameObject.name;
                MinimapAnnotationKind kind = name == "CR" || name.StartsWith("CR ", StringComparison.OrdinalIgnoreCase) || name.IndexOf(" CR", StringComparison.OrdinalIgnoreCase) >= 0
                    ? MinimapAnnotationKind.Restroom : name.IndexOf("Elevator", StringComparison.OrdinalIgnoreCase) >= 0
                    ? MinimapAnnotationKind.Elevator : MinimapAnnotationKind.Room;
                Annotation(rooms, name, source.transform.InverseTransformPoint(target.transform.position), kind, PathTo(source.transform, target.transform));
            }
            Transform common = Group(plan.transform, "Common Area Labels");
            int hallways = Mathf.Max(1, Mathf.CeilToInt(footprint.size.z / 50));
            for (int i = 0; i < hallways; i++)
                Annotation(common, "Hallway", new Vector3(plan.HallwayCenterX, 0,
                    Mathf.Lerp(footprint.min.z, footprint.max.z, (i + 0.5f) / hallways)), MinimapAnnotationKind.Hallway, "", false);
            Transform hazards = Group(plan.transform, "Hazard Labels");
            foreach (NavigationHazard hazard in source.GetComponentsInChildren<NavigationHazard>(true))
                if (hazard.IsConfirmed) Annotation(hazards, "Step", source.transform.InverseTransformPoint(hazard.transform.position), MinimapAnnotationKind.Hazard);
            SetLayer(plan.transform);
        }
        finally { PrefabUtility.UnloadPrefabContents(source); }
    }

    private static Transform Group(Transform parent, string name)
    {
        var child = new GameObject(name);
        child.transform.SetParent(parent, false);
        child.layer = 8;
        return child.transform;
    }

    private static void Annotation(Transform parent, string name, Vector3 position, MinimapAnnotationKind kind, string path = "", bool compact = true)
    {
        Transform child = Group(parent, name);
        child.localPosition = new Vector3(position.x, 0.5f, position.z);
        child.gameObject.AddComponent<MinimapAnnotation>().Configure(name, kind, path, compact);
    }

    private static void Box(Transform parent, string name, float x, float z, float width, float depth, float y, float height, Material material)
    {
        GameObject child = GameObject.CreatePrimitive(PrimitiveType.Cube);
        child.name = name;
        DestroyImmediate(child.GetComponent<Collider>());
        child.transform.SetParent(parent, false);
        child.transform.localPosition = new Vector3(x, y, z);
        child.transform.localScale = new Vector3(width, height, depth);
        var renderer = child.GetComponent<MeshRenderer>();
        renderer.sharedMaterial = material;
        renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        renderer.receiveShadows = false;
        renderer.lightProbeUsage = UnityEngine.Rendering.LightProbeUsage.Off;
        renderer.reflectionProbeUsage = UnityEngine.Rendering.ReflectionProbeUsage.Off;
        child.layer = 8;
    }

    private static Bounds InFloorCoordinates(Transform root, MeshRenderer renderer)
    {
        Bounds mesh = renderer.localBounds;
        var result = new Bounds(root.InverseTransformPoint(renderer.transform.TransformPoint(mesh.center)), Vector3.zero);
        for (int i = 0; i < 8; i++)
            result.Encapsulate(root.InverseTransformPoint(renderer.transform.TransformPoint(mesh.center +
                Vector3.Scale(mesh.extents, new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1)))));
        return result;
    }

    private static string PathTo(Transform root, Transform target)
    {
        var names = new Stack<string>();
        for (Transform node = target; node != root; node = node.parent) names.Push(node.name);
        return string.Join("/", names);
    }

    private static void SetLayer(Transform node)
    {
        node.gameObject.layer = 8;
        foreach (Transform child in node) SetLayer(child);
    }
}
