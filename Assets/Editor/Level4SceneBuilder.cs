#if UNITY_EDITOR
using System.Collections.Generic;
using System.IO;
using Unity.XR.CoreUtils;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// Четвёртый уровень — сцена Assets/Scenes/Level4.unity, копия основной карты без колец обучения.
/// В небе перед игроком — зона (цилиндр радиусом 22 м и высотой 16 м), в ней два чёрных чугунных мяча
/// (Assets/Models/IronBall). Логика — компонент DodgeLevel на объекте «Dodge Level».
///
/// Запускается вручную через меню Broom; открытие проекта не изменяет сцены.
/// </summary>
public static class Level4SceneBuilder
{
    const string SourceScene = "Assets/Scenes/SampleScene.unity";
    const string ScenePath = "Assets/Scenes/Level4.unity";
    const string Folder = "Assets/Models/IronBall";
    const string Model = Folder + "/IronBall.fbx";
    const string RootName = "Dodge Level";

    const float ZoneDistance = 55f;     // от игрока до центра зоны, м
    const float ZoneRadius = 22f;
    const float ZoneHeight = 16f;
    const float ZoneClearance = 6f;     // дно зоны над самым высоким холмом под ней, м

    [MenuItem("Broom/Build Level 4 Scene")]
    public static void Build()
    {
        if (!File.Exists(ScenePath) && !AssetDatabase.CopyAsset(SourceScene, ScenePath))
        {
            Debug.LogWarning("[Level 4] Не получилось скопировать " + SourceScene);
            return;
        }
        Scene scene = SceneManager.GetSceneByPath(ScenePath);
        bool openedHere = false;
        if (!scene.isLoaded)
        {
            scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Additive);
            openedHere = true;
        }
        try
        {
            if (Populate(scene)) EditorSceneManager.SaveScene(scene);
        }
        finally
        {
            if (openedHere) EditorSceneManager.CloseScene(scene, true);
        }

        // В Build Settings — по порядку: обучение, 2, 3, 4 (переход «на следующий» идёт по этому списку)
        var scenes = new List<EditorBuildSettingsScene>(EditorBuildSettings.scenes);
        if (!scenes.Exists(s => s.path == ScenePath))
        {
            scenes.Add(new EditorBuildSettingsScene(ScenePath, true));
            EditorBuildSettings.scenes = scenes.ToArray();
        }
    }

    static bool Populate(Scene scene)
    {
        GameObject broom = null;
        XROrigin origin = null;
        Terrain terrain = null;
        foreach (var root in scene.GetRootGameObjects())
        {
            if (root.name == "Broom") broom = root;
            if (origin == null) origin = root.GetComponentInChildren<XROrigin>(true);
            if (terrain == null) terrain = root.GetComponentInChildren<Terrain>(true);
        }
        if (broom == null || terrain == null)
        {
            Debug.LogWarning("[Level 4] В сцене нет метлы или террейна.");
            return false;
        }

        // Кольца обучения здесь не нужны
        foreach (var root in scene.GetRootGameObjects())
            if (root.name == "Levels" || root.name == RootName || root.name.StartsWith("Iron Ball"))
                Object.DestroyImmediate(root);

        // Зона: перед игроком, дно выше самого высокого холма под ней
        Vector3 start = origin != null ? origin.transform.position : broom.transform.position;
        Vector3 forward = broom.transform.position - start;
        forward.y = 0f;
        if (forward.sqrMagnitude < 0.01f) forward = Vector3.forward;
        forward.Normalize();
        Vector3 center = start + forward * ZoneDistance;
        float highest = float.MinValue;
        for (int i = 0; i <= 16; i++)
        for (int r = 0; r <= 4; r++)
        {
            float a = i / 16f * Mathf.PI * 2f;
            Vector3 p = center + new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a)) * (ZoneRadius * r / 4f);
            highest = Mathf.Max(highest, terrain.SampleHeight(p) + terrain.transform.position.y);
        }
        center.y = highest + ZoneClearance;

        var rootGo = new GameObject(RootName);
        SceneManager.MoveGameObjectToScene(rootGo, scene);
        rootGo.transform.position = center;
        var level = rootGo.AddComponent<DodgeLevel>();

        // Два чёрных мяча
        var mesh = LoadMesh();
        var material = IronMaterial();
        if (mesh == null) return false;
        var balls = new DodgeBall[2];
        for (int i = 0; i < 2; i++)
        {
            var ball = new GameObject($"Iron Ball {i + 1}", typeof(MeshFilter), typeof(MeshRenderer));
            SceneManager.MoveGameObjectToScene(ball, scene);
            ball.GetComponent<MeshFilter>().sharedMesh = mesh;
            ball.GetComponent<MeshRenderer>().sharedMaterial = material;
            ball.transform.position = center + Vector3.up * (ZoneHeight * 0.5f) + Vector3.right * (i == 0 ? -3f : 3f);
            balls[i] = ball.AddComponent<DodgeBall>();
        }

        var so = new SerializedObject(level);
        so.FindProperty("zoneRadius").floatValue = ZoneRadius;
        so.FindProperty("zoneHeight").floatValue = ZoneHeight;
        so.FindProperty("broom").objectReferenceValue = broom.GetComponent<BroomController>();
        if (origin != null && origin.Camera != null)
            so.FindProperty("head").objectReferenceValue = origin.Camera.transform;
        var list = so.FindProperty("balls");
        list.arraySize = balls.Length;
        for (int i = 0; i < balls.Length; i++) list.GetArrayElementAtIndex(i).objectReferenceValue = balls[i];
        so.ApplyModifiedPropertiesWithoutUndo();

        EditorSceneManager.MarkSceneDirty(scene);
        Debug.Log($"[Level 4] Сцена Level4: зона Ø{ZoneRadius * 2:0} м на высоте {center.y:0} м, два чугунных мяча.");
        return true;
    }

    static Mesh LoadMesh()
    {
        var importer = AssetImporter.GetAtPath(Model) as ModelImporter;
        if (importer != null && importer.materialImportMode != ModelImporterMaterialImportMode.None)
        {
            importer.materialImportMode = ModelImporterMaterialImportMode.None;
            importer.importAnimation = false;
            importer.animationType = ModelImporterAnimationType.None;
            importer.importTangents = ModelImporterTangents.CalculateMikk;
            importer.SaveAndReimport();
        }
        foreach (var obj in AssetDatabase.LoadAllAssetsAtPath(Model))
            if (obj is Mesh m) return m;
        Debug.LogWarning("[Level 4] Нет меша в " + Model);
        return null;
    }

    static Material IronMaterial()
    {
        string tex = Folder + "/Textures/";
        Configure(tex + "IronBall_Albedo.png", false, true);
        Configure(tex + "IronBall_Normal.png", true, false);
        Configure(tex + "IronBall_MetallicSmoothness.png", false, false);
        Configure(tex + "IronBall_Emission.png", false, true);

        string folder = Folder + "/Materials";
        if (!AssetDatabase.IsValidFolder(folder)) AssetDatabase.CreateFolder(Folder, "Materials");
        string path = folder + "/IronBall.mat";
        var m = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (m == null)
        {
            m = new Material(Shader.Find("Universal Render Pipeline/Lit")) { name = "IronBall" };
            AssetDatabase.CreateAsset(m, path);
        }
        m.SetTexture("_BaseMap", AssetDatabase.LoadAssetAtPath<Texture2D>(tex + "IronBall_Albedo.png"));
        m.SetColor("_BaseColor", Color.white);
        m.SetTexture("_BumpMap", AssetDatabase.LoadAssetAtPath<Texture2D>(tex + "IronBall_Normal.png"));
        m.SetFloat("_BumpScale", 1f);
        m.EnableKeyword("_NORMALMAP");
        m.SetTexture("_MetallicGlossMap", AssetDatabase.LoadAssetAtPath<Texture2D>(tex + "IronBall_MetallicSmoothness.png"));
        m.EnableKeyword("_METALLICSPECGLOSSMAP");
        m.SetFloat("_Smoothness", 1f);
        m.SetTexture("_EmissionMap", AssetDatabase.LoadAssetAtPath<Texture2D>(tex + "IronBall_Emission.png"));
        m.SetColor("_EmissionColor", new Color(4f, 4f, 4f));     // HDR — светится через Bloom
        m.EnableKeyword("_EMISSION");
        m.globalIlluminationFlags = MaterialGlobalIlluminationFlags.RealtimeEmissive;
        EditorUtility.SetDirty(m);
        AssetDatabase.SaveAssets();
        return m;
    }

    static void Configure(string path, bool normal, bool srgb)
    {
        var importer = AssetImporter.GetAtPath(path) as TextureImporter;
        if (importer == null) return;
        var type = normal ? TextureImporterType.NormalMap : TextureImporterType.Default;
        if (importer.textureType == type && importer.sRGBTexture == srgb && importer.maxTextureSize == 4096) return;
        importer.textureType = type;
        importer.sRGBTexture = srgb;
        importer.maxTextureSize = 4096;
        importer.anisoLevel = 4;
        importer.SaveAndReimport();
    }
}
#endif
