using System;
using Unity.AI.Navigation;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.AI;

/// <summary>Bakes only the third-floor prefab in an isolated prefab scene.</summary>
public sealed class ThirdFloorNavigationBaker : IPreprocessBuildWithReport
{
    private const string PrefabPath = "Assets/Prefabs/3rd Floor.prefab";
    private const string DataFolder = "Assets/Prefabs/3rdFloorNavigation";
    private const string DataPath = DataFolder + "/NavMesh-3rdFloor.asset";

    public int callbackOrder => 0;

    [MenuItem("Tools/Capstone/Play Mode Preview/2nd Floor")]
    public static void PreviewSecondFloor() => BeginPreview("QR");

    [MenuItem("Tools/Capstone/Play Mode Preview/3rd Floor")]
    public static void PreviewThirdFloor() => BeginPreview("QR_3");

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

    private static void Bake()
    {
        GameObject root = null;
        NavMeshData generatedData = null;
        try
        {
            root = PrefabUtility.LoadPrefabContents(PrefabPath);
            var surfaces = root.GetComponentsInChildren<NavMeshSurface>(true);
            if (surfaces.Length != 1)
                throw new InvalidOperationException("The 3rd Floor prefab must contain exactly one NavMeshSurface.");

            NavMeshSurface surface = surfaces[0];
            // Never modify the second floor's shared data. BuildNavMesh creates
            // new data from geometry in this isolated prefab scene.
            surface.RemoveData();
            surface.navMeshData = null;
            surface.BuildNavMesh();
            generatedData = surface.navMeshData;
            if (generatedData == null)
                throw new InvalidOperationException("No third-floor NavMesh was generated. Check the floor geometry.");

            if (!AssetDatabase.IsValidFolder(DataFolder))
                AssetDatabase.CreateFolder("Assets/Prefabs", "3rdFloorNavigation");

            generatedData.name = "NavMesh-3rdFloor";
            NavMeshData savedData = AssetDatabase.LoadAssetAtPath<NavMeshData>(DataPath);
            if (savedData == null)
            {
                AssetDatabase.CreateAsset(generatedData, DataPath);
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
            PrefabUtility.SaveAsPrefabAsset(root, PrefabPath, out bool saved);
            if (!saved)
                throw new InvalidOperationException("Could not save the 3rd Floor prefab after baking.");

            AssetDatabase.SaveAssets();
            Debug.Log("Third-floor navigation baked and assigned: " + DataPath);
        }
        catch (Exception exception)
        {
            throw new BuildFailedException("Third-floor navigation bake failed: " + exception.Message);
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
