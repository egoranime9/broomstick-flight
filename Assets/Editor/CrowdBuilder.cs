#if UNITY_EDITOR
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

/// <summary>
/// Зрители на трибунах стадиона (уровень 5): ~7000 сидящих фигур без анимации.
/// Модели — Assets/Models/Arena/Crowd_A.fbx и Crowd_B.fbx (сделаны в Blender, по 8 секторов в файле):
/// все зрители сектора слиты в один меш, раскраска — из палитры Crowd_Palette.png (один материал на всех).
/// Красная трибуна болеет в красном, зелёная — в зелёном, торцы — вперемешку.
///
/// Запускается вручную через меню Broom; открытие проекта не изменяет сцены.
/// </summary>
public static class CrowdBuilder
{
    const string Folder = "Assets/Models/Arena";
    static readonly string[] Models = { Folder + "/Crowd_A.fbx", Folder + "/Crowd_B.fbx" };
    const string Palette = Folder + "/Textures/Crowd_Palette.png";
    const string ScenePath = "Assets/Scenes/Level5.unity";
    const string ArenaName = "Quidditch Arena";
    const string CrowdName = "Crowd";

    [MenuItem("Broom/Add Crowd (Level 5)")]
    public static void AddToLevel5()
    {
        Scene scene = SceneManager.GetSceneByPath(ScenePath);
        bool openedHere = false;
        if (!scene.isLoaded)
        {
            scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Additive);
            openedHere = true;
        }
        try
        {
            Transform arena = null;
            foreach (var root in scene.GetRootGameObjects())
                if (root.name == ArenaName) arena = root.transform;
            if (arena == null)
            {
                Debug.LogWarning("[Crowd] В сцене Level5 нет стадиона — сначала Broom → Build Level 5 Arena.");
                return;
            }
            if (AddCrowd(arena))
            {
                EditorSceneManager.MarkSceneDirty(scene);
                EditorSceneManager.SaveScene(scene);
            }
        }
        finally
        {
            if (openedHere) EditorSceneManager.CloseScene(scene, true);
        }
    }

    /// <summary>Сажает зрителей на трибуны стадиона (заменяет прежних).</summary>
    public static bool AddCrowd(Transform arena)
    {
        var material = Prepare();
        if (material == null) return false;

        var old = arena.Find(CrowdName);
        if (old != null) Object.DestroyImmediate(old.gameObject);
        var crowd = new GameObject(CrowdName).transform;
        crowd.SetParent(arena, false);

        int sectors = 0;
        foreach (var path in Models)
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            if (prefab == null) continue;
            var part = (GameObject)PrefabUtility.InstantiatePrefab(prefab, arena.gameObject.scene);
            PrefabUtility.UnpackPrefabInstance(part, PrefabUnpackMode.Completely, InteractionMode.AutomatedAction);
            part.transform.SetParent(crowd, false);
            part.transform.localPosition = Vector3.zero;
            part.transform.localRotation = Quaternion.identity;
            foreach (var r in part.GetComponentsInChildren<MeshRenderer>(true))
            {
                r.sharedMaterial = material;
                r.shadowCastingMode = ShadowCastingMode.Off;      // тени от 7000 фигур дорогие и с поля не видны
                r.receiveShadows = true;
                GameObjectUtility.SetStaticEditorFlags(r.gameObject, StaticEditorFlags.OccludeeStatic);
                sectors++;
            }
        }
        Debug.Log($"[Crowd] Зрители рассажены: {sectors} секторов.");
        return sectors > 0;
    }

    static Material Prepare()
    {
        var texImporter = AssetImporter.GetAtPath(Palette) as TextureImporter;
        if (texImporter == null)
        {
            Debug.LogWarning("[Crowd] Нет палитры " + Palette);
            return null;
        }
        if (texImporter.filterMode != FilterMode.Point || texImporter.mipmapEnabled)
        {
            // палитра — чистые клетки цвета: без сглаживания и мип-уровней, чтобы цвета не смешивались
            texImporter.filterMode = FilterMode.Point;
            texImporter.mipmapEnabled = false;
            texImporter.textureCompression = TextureImporterCompression.Uncompressed;
            texImporter.wrapMode = TextureWrapMode.Clamp;
            texImporter.SaveAndReimport();
        }

        string matFolder = Folder + "/Materials";
        if (!AssetDatabase.IsValidFolder(matFolder)) AssetDatabase.CreateFolder(Folder, "Materials");
        string matPath = matFolder + "/Arena_Crowd.mat";
        var material = AssetDatabase.LoadAssetAtPath<Material>(matPath);
        if (material == null)
        {
            material = new Material(Shader.Find("Universal Render Pipeline/Lit")) { name = "Arena_Crowd" };
            AssetDatabase.CreateAsset(material, matPath);
        }
        material.SetTexture("_BaseMap", AssetDatabase.LoadAssetAtPath<Texture2D>(Palette));
        material.SetColor("_BaseColor", Color.white);
        material.SetFloat("_Smoothness", 0.05f);
        material.enableInstancing = true;
        EditorUtility.SetDirty(material);

        foreach (var path in Models)
        {
            var importer = AssetImporter.GetAtPath(path) as ModelImporter;
            if (importer == null) continue;
            if (importer.materialImportMode == ModelImporterMaterialImportMode.None && !importer.importAnimation) continue;
            importer.materialImportMode = ModelImporterMaterialImportMode.None;
            importer.importAnimation = false;
            importer.animationType = ModelImporterAnimationType.None;
            importer.importCameras = false;
            importer.importLights = false;
            importer.importTangents = ModelImporterTangents.None;    // карты нормалей у зрителей нет
            importer.indexFormat = ModelImporterIndexFormat.UInt32;
            importer.SaveAndReimport();
        }
        AssetDatabase.SaveAssets();
        return material;
    }
}
#endif
