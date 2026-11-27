using System;
using Unity.AI.Navigation;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.AI;

/// <summary>Bakes the third, fourth and fifth floors independently in isolated prefab scenes.</summary>
public sealed class ThirdFloorNavigationBaker : IPreprocessBuildWithReport
{
    private const string PrefabPath = "Assets/Prefabs/3rd Floor.prefab";
    private const string DataFolder = "Assets/Prefabs/3rdFloorNavigation";
    private const string DataPath = DataFolder + "/NavMesh-3rdFloor.asset";
    private const string FourthPrefabPath = "Assets/Prefabs/4th Floor.prefab";
    private const string FourthDataFolder = "Assets/Prefabs/4thFloorNavigation";
    private const string FourthDataPath = FourthDataFolder + "/NavMesh-4thFloor.asset";
    private const string FifthPrefabPath = "Assets/Prefabs/5th Floor.prefab";
    private const string FifthDataFolder = "Assets/Prefabs/5thFloorNavigation";
    private const string FifthDataPath = FifthDataFolder + "/NavMesh-5thFloor.asset";

    public int callbackOrder => 0;

    [MenuItem("Tools/Capstone/Play Mode Preview/2nd Floor")]
    public static void PreviewSecondFloor() => BeginPreview("QR");

    [MenuItem("Tools/Capstone/Play Mode Preview/3rd Floor")]
    public static void PreviewThirdFloor() => BeginPreview("QR_3");

    [MenuItem("Tools/Capstone/Play Mode Preview/4th Floor")]
    public static void PreviewFourthFloor() => BeginPreview("QR_4");

    [MenuItem("Tools/Capstone/Play Mode Preview/5th Floor")]
    public static void PreviewFifthFloor() => BeginPreview("QR_5");

    private static void BeginPreview(string imageName)
    {
        if (EditorApplication.isPlaying)
        {
            var navigation = UnityEngine.Object.FindAnyObjectByType<IndoorNavigation>();
            if (navigation != null)
                navigation.PreviewFloorInEditor(imageName);
            else
                Debug.LogWarning("Open SampleScene to preview navigation.");
            return;
        }

        if (EditorApplication.isPlayingOrWillChangePlaymode)
            return;

        var currentStage = PrefabStageUtility.GetCurrentPrefabStage();
        if (currentStage != null && currentStage.scene.isDirty)
        {
            Debug.LogWarning("Save your prefab edits before starting a floor preview.");
            return;
        }

        StageUtility.GoToMainStage();
        if (UnityEngine.Object.FindAnyObjectByType<IndoorNavigation>() == null)
        {
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())
                return;
            EditorSceneManager.OpenScene("Assets/Scenes/SampleScene.unity");
        }

        if (imageName == "QR_3")
            Bake();
        else if (imageName == "QR_4")
            BakeFourthFloor();
        else if (imageName == "QR_5")
            BakeFifthFloor();

        SessionState.SetString(IndoorNavigation.EditorPreviewSessionKey, imageName);
        EditorApplication.EnterPlaymode();
    }

    [MenuItem("Tools/Capstone/Open 3rd Floor for Editing")]
    public static void OpenForEditing()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode)
        {
            Debug.LogWarning("Exit Play mode before editing the third floor.");
            return;
        }

        var currentStage = PrefabStageUtility.GetCurrentPrefabStage();
        if (currentStage != null && currentStage.scene.isDirty)
        {
            Debug.LogWarning("Save your current Prefab Mode edits before reopening the third floor.");
            return;
        }

        StageUtility.GoToMainStage();
        AssetDatabase.ImportAsset(PrefabPath, ImportAssetOptions.ForceUpdate);
        var stage = PrefabStageUtility.OpenPrefab(PrefabPath);
        if (stage == null || stage.prefabContentsRoot == null)
        {
            Debug.LogError("Unity could not open the 3rd Floor prefab for editing.");
            return;
        }

        Selection.activeGameObject = stage.prefabContentsRoot;
        EditorGUIUtility.PingObject(stage.prefabContentsRoot);
        if (SceneView.lastActiveSceneView != null)
            SceneView.lastActiveSceneView.FrameSelected();

        Debug.Log($"Opened 3rd Floor for editing: {stage.prefabContentsRoot.transform.childCount} direct children.");
    }

    public void OnPreprocessBuild(BuildReport report)
    {
        // Rebuild from the saved prefab, including any layout edits made since
        // the last bake. A failed bake must stop the build rather than ship stale data.
        Bake();
        BakeFourthFloor();
        BakeFifthFloor();
    }

    [MenuItem("Tools/Capstone/Bake 3rd Floor Navigation")]
    public static void BakeFromMenu()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode)
        {
            Debug.LogWarning("Exit Play mode before baking the third floor.");
            return;
        }

        Bake();
    }

    [MenuItem("Tools/Capstone/Bake 4th Floor Navigation")]
    public static void BakeFourthFloorFromMenu()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode)
        {
            Debug.LogWarning("Exit Play mode before baking the fourth floor.");
            return;
        }

        BakeFourthFloor();
    }

    [MenuItem("Tools/Capstone/Bake 5th Floor Navigation")]
    public static void BakeFifthFloorFromMenu()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode)
        {
            Debug.LogWarning("Exit Play mode before baking the fifth floor.");
            return;
        }

        BakeFifthFloor();
    }

    private static void Bake() => BakeFloor(PrefabPath, DataFolder, DataPath, "3rd Floor");

    private static void BakeFourthFloor() =>
        BakeFloor(FourthPrefabPath, FourthDataFolder, FourthDataPath, "4th Floor");

    private static void BakeFifthFloor() =>
        BakeFloor(FifthPrefabPath, FifthDataFolder, FifthDataPath, "5th Floor");

    private static void BakeFloor(string prefabPath, string dataFolder, string dataPath, string floorName)
    {
        GameObject root = null;
        NavMeshData generatedData = null;
        try
        {
            root = PrefabUtility.LoadPrefabContents(prefabPath);
            var surfaces = root.GetComponentsInChildren<NavMeshSurface>(true);
            if (surfaces.Length != 1)
                throw new InvalidOperationException($"The {floorName} prefab must contain exactly one NavMeshSurface.");

            NavMeshSurface surface = surfaces[0];
            // Never modify another floor's data. BuildNavMesh creates
            // new data from geometry in this isolated prefab scene.
            surface.RemoveData();
            surface.navMeshData = null;
            surface.BuildNavMesh();
            generatedData = surface.navMeshData;
            if (generatedData == null)
                throw new InvalidOperationException($"No {floorName} NavMesh was generated. Check the floor geometry.");

            if (!AssetDatabase.IsValidFolder(dataFolder))
                AssetDatabase.CreateFolder("Assets/Prefabs", System.IO.Path.GetFileName(dataFolder));

            generatedData.name = System.IO.Path.GetFileNameWithoutExtension(dataPath);
            NavMeshData savedData = AssetDatabase.LoadAssetAtPath<NavMeshData>(dataPath);
            if (savedData == null)
            {
                AssetDatabase.CreateAsset(generatedData, dataPath);
                savedData = generatedData;
            }
            else
            {
                // Preserve the asset GUID on subsequent bakes.
                EditorUtility.CopySerialized(generatedData, savedData);
                EditorUtility.SetDirty(savedData);
            }

            surface.RemoveData();
            surface.navMeshData = savedData;
            PrefabUtility.SaveAsPrefabAsset(root, prefabPath, out bool saved);
            if (!saved)
                throw new InvalidOperationException($"Could not save the {floorName} prefab after baking.");

            AssetDatabase.SaveAssets();
            Debug.Log(floorName + " navigation baked and assigned: " + dataPath);
        }
        catch (Exception exception)
        {
            throw new BuildFailedException(floorName + " navigation bake failed: " + exception.Message);
        }
        finally
        {
            if (root != null)
                PrefabUtility.UnloadPrefabContents(root);
            if (generatedData != null && !EditorUtility.IsPersistent(generatedData))
                UnityEngine.Object.DestroyImmediate(generatedData);
        }
    }
}
