#if UNITY_EDITOR
using System.Collections.Generic;
using System.IO;
using Unity.XR.CoreUtils;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

/// <summary>
/// Финальный уровень, этап 1 — стадион для квиддича. Сцена Assets/Scenes/Level5.unity (копия основной карты).
///   * рельеф под стадионом выровнен (у сцены своя копия TerrainData — другие уровни не меняются);
///   * стадион из Assets/Models/Arena/Arena.fbx: овальная чаша трибун на 18 рядов, 13 башен с ложами,
///     ложа комментатора, знамёна, полотнища на бортике, разметка поля 152 × 55 м, парящие фонари;
///   * по 3 каменных кольца на каждом конце поля (красные и зелёные флаги);
///   * свет: огни башен и фонарей; трибуны и башни твёрдые;
///   * игрок стоит в центре поля лицом к кольцам.
/// Запускается вручную через меню Broom; открытие проекта не изменяет сцены.
/// </summary>
public static class Level5SceneBuilder
{
    const string SourceScene = "Assets/Scenes/SampleScene.unity";
    const string ScenePath = "Assets/Scenes/Level5.unity";
    const string Folder = "Assets/Models/Arena";
    const string Model = Folder + "/Arena.fbx";
    const string TerrainCopy = "Assets/Terrain/Quidditch_TerrainData.asset";
    const string RootName = "Quidditch Arena";

    // Стадион (как в Blender-скрипте): поле 152 × 55 м, кольца у концов
    const float FlatA = 140f, FlatB = 95f;     // полуоси выровненной площадки, м
    const float Blend = 0.5f;                  // ширина плавного перехода к холмам, в долях полуоси
    const float HoopX = 68f;
    const float HoopSpacing = 9f;

    [MenuItem("Broom/Build Level 5 Arena")]
    public static void Build()
    {
        PrepareModel();
        if (!File.Exists(ScenePath) && !AssetDatabase.CopyAsset(SourceScene, ScenePath))
        {
            Debug.LogWarning("[Arena] Не получилось скопировать " + SourceScene);
            return;
        }
        Scene scene = SceneManager.GetSceneByPath(ScenePath);
        bool openedHere = false;
        if (!scene.isLoaded)
        {
            scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Additive);
            openedHere = true;
        }
        Scene previousActive = SceneManager.GetActiveScene();
        try
        {
            SceneManager.SetActiveScene(scene);       // туман и свет сцены настраиваются у активной
            if (Populate(scene)) EditorSceneManager.SaveScene(scene);
        }
        finally
        {
            if (previousActive.IsValid() && previousActive != scene) SceneManager.SetActiveScene(previousActive);
            if (openedHere) EditorSceneManager.CloseScene(scene, true);
        }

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
        if (terrain == null || broom == null || origin == null)
        {
            Debug.LogWarning("[Arena] В сцене нет террейна, метлы или XR Origin.");
            return false;
        }
        foreach (var root in scene.GetRootGameObjects())
            if (root.name == "Levels" || root.name == RootName) Object.DestroyImmediate(root);

        // 1. Своя копия рельефа, выровненная под стадион
        Vector3 center = Vector3.zero;
        float ground = FlattenTerrain(terrain, center);
        center.y = ground;

        // 2. Стадион
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(Model);
        var arena = (GameObject)PrefabUtility.InstantiatePrefab(prefab, scene);
        PrefabUtility.UnpackPrefabInstance(arena, PrefabUnpackMode.Completely, InteractionMode.AutomatedAction);
        arena.name = RootName;
        arena.transform.SetPositionAndRotation(center, Quaternion.identity);

        int lights = 0;
        foreach (var t in arena.GetComponentsInChildren<Transform>(true))
        {
            string n = t.name;
            if (n.StartsWith("Arena_Stands_") || n.StartsWith("Arena_Tower_"))
            {
                var mf = t.GetComponent<MeshFilter>();
                if (mf != null) t.gameObject.AddComponent<MeshCollider>().sharedMesh = mf.sharedMesh;
                GameObjectUtility.SetStaticEditorFlags(t.gameObject, StaticEditorFlags.BatchingStatic | StaticEditorFlags.OccluderStatic | StaticEditorFlags.OccludeeStatic);
            }
            else if (n.StartsWith("Arena_Pennant_"))
            {
                t.gameObject.AddComponent<FlagWave>().Configure(FlagWave.Mode.Pennant, 0.35f, 2.2f, 3.2f);
            }
            else if (n.StartsWith("LIGHT_Tower") || n.StartsWith("LIGHT_Lantern"))
            {
                bool tower = n.StartsWith("LIGHT_Tower");
                var light = t.gameObject.AddComponent<Light>();
                light.type = LightType.Point;
                light.color = tower ? new Color(1f, 0.68f, 0.38f) : new Color(1f, 0.86f, 0.62f);
                light.range = tower ? 48f : 65f;
                light.intensity = tower ? 9f : 7f;
                light.shadows = LightShadows.None;
                lights++;
            }
            if (n.StartsWith("Arena_") && t.GetComponent<Renderer>() != null && !n.StartsWith("Arena_Pennant_"))
            {
                var r = t.GetComponent<Renderer>();
                if (n.StartsWith("Arena_FieldLines") || n.StartsWith("Arena_Lanterns")) r.shadowCastingMode = ShadowCastingMode.Off;
            }
        }

        // 3. Кольца: по три на каждом конце поля
        var goals = new GameObject("Goals").transform;
        goals.SetParent(arena.transform, false);
        string[] slots = { "Left", "Center", "Right" };
        for (int set = 0; set < 2; set++)
        {
            float x = set == 0 ? -HoopX : HoopX;
            var setTr = new GameObject(set == 0 ? "Set A" : "Set B").transform;
            setTr.SetParent(goals, false);
            for (int s = -1; s <= 1; s++)
            {
                float height = s == 0 ? 15f : 12f;
                var hoop = new GameObject($"Hoop {(set == 0 ? "A" : "B")} {slots[s + 1]}");
                hoop.transform.SetParent(setTr, false);
                hoop.transform.SetPositionAndRotation(center + new Vector3(x, height, s * HoopSpacing),
                    Quaternion.LookRotation(set == 0 ? Vector3.right : Vector3.left, Vector3.up));
                hoop.AddComponent<FlightRing>();
            }
        }
        StoneHoopBuilder.DecorateLevel(goals);

        // Зрители на трибунах (если модели уже импортированы)
        CrowdBuilder.AddCrowd(arena.transform);

        // 4. Игрок — в центре поля лицом к кольцам набора B, метла перед ним
        Vector3 rigFrom = origin.transform.position;
        Quaternion turn = Quaternion.Euler(0f, 90f - origin.transform.eulerAngles.y, 0f);
        Vector3 rigTo = center + new Vector3(-6f, 0f, -14f);
        Vector3 broomOffset = broom.transform.position - rigFrom;
        origin.transform.SetPositionAndRotation(rigTo, turn * origin.transform.rotation);
        broom.transform.SetPositionAndRotation(rigTo + turn * new Vector3(broomOffset.x, 0f, broomOffset.z) + Vector3.up * 1.0f,
            turn * broom.transform.rotation);
        PrefabUtility.RecordPrefabInstancePropertyModifications(origin.transform);

        // 5. Туман пореже — дальний край стадиона в ~200 м не должен тонуть в дымке
        RenderSettings.fogDensity = 0.0022f;

        EditorSceneManager.MarkSceneDirty(scene);
        Debug.Log($"[Arena] Стадион поставлен на высоте {ground:0.0} м, огней: {lights}.");
        return true;
    }

    /// <summary>Копирует TerrainData для этой сцены и выравнивает овал под стадион. Возвращает высоту площадки.</summary>
    static float FlattenTerrain(Terrain terrain, Vector3 center)
    {
        var source = terrain.terrainData;
        string sourcePath = AssetDatabase.GetAssetPath(source);
        if (sourcePath != TerrainCopy)
        {
            if (!File.Exists(TerrainCopy)) AssetDatabase.CopyAsset(sourcePath, TerrainCopy);
            var copy = AssetDatabase.LoadAssetAtPath<TerrainData>(TerrainCopy);
            terrain.terrainData = copy;
            var tc = terrain.GetComponent<TerrainCollider>();
            if (tc != null) tc.terrainData = copy;
            // начинаем с исходного рельефа, чтобы повторная сборка не «копала» дальше
            copy.SetHeights(0, 0, source.GetHeights(0, 0, source.heightmapResolution, source.heightmapResolution));
        }
        var data = terrain.terrainData;
        int res = data.heightmapResolution;
        float[,] h = data.GetHeights(0, 0, res, res);
        Vector3 pos = terrain.transform.position;
        Vector3 size = data.size;

        double sum = 0;
        int count = 0;
        for (int y = 0; y < res; y++)
        for (int x = 0; x < res; x++)
        {
            float e = Ellipse(pos, size, res, x, y, center);
            if (e <= 1f) { sum += h[y, x]; count++; }
        }
        float level = count > 0 ? (float)(sum / count) : h[res / 2, res / 2];
        for (int y = 0; y < res; y++)
        for (int x = 0; x < res; x++)
        {
            float e = Ellipse(pos, size, res, x, y, center);
            float w = 1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(1f, 1f + Blend, e));
            h[y, x] = Mathf.Lerp(h[y, x], level, w);
        }
        data.SetHeights(0, 0, h);

        // Поле — сочная трава (первый слой текстуры)
        int ar = data.alphamapResolution, layers = data.alphamapLayers;
        if (layers > 0)
        {
            var a = data.GetAlphamaps(0, 0, ar, ar);
            for (int y = 0; y < ar; y++)
            for (int x = 0; x < ar; x++)
            {
                float wx = pos.x + x / (float)(ar - 1) * size.x;
                float wz = pos.z + y / (float)(ar - 1) * size.z;
                float e = Mathf.Sqrt(Sq((wx - center.x) / FlatA) + Sq((wz - center.z) / FlatB));
                if (e > 1f) continue;
                for (int l = 0; l < layers; l++) a[y, x, l] = l == 0 ? 1f : 0f;
            }
            data.SetAlphamaps(0, 0, a);
        }
        EditorUtility.SetDirty(data);
        AssetDatabase.SaveAssets();
        return pos.y + level * size.y;
    }

    static float Ellipse(Vector3 pos, Vector3 size, int res, int x, int y, Vector3 center)
    {
        float wx = pos.x + x / (float)(res - 1) * size.x;
        float wz = pos.z + y / (float)(res - 1) * size.z;
        return Mathf.Sqrt(Sq((wx - center.x) / FlatA) + Sq((wz - center.z) / FlatB));
    }

    static float Sq(float v) => v * v;

    // ───────────────────────── модель и материалы ─────────────────────────

    static void PrepareModel()
    {
        var importer = AssetImporter.GetAtPath(Model) as ModelImporter;
        if (importer == null) return;

        string tex = Folder + "/Textures/";
        string hoopTex = "Assets/Models/StoneHoop/Textures/";
        Texture(tex + "Arena_Stone_Normal.png", true); Texture(tex + "Arena_Wood_Normal.png", true); Texture(tex + "Arena_Roof_Normal.png", true);
        Texture(tex + "Arena_Stone_Albedo.png", false); Texture(tex + "Arena_Wood_Albedo.png", false); Texture(tex + "Arena_Roof_Albedo.png", false);
        Texture(tex + "Banner_Navy.png", false, TextureWrapMode.Clamp); Texture(tex + "Pennant_Navy.png", false, TextureWrapMode.Clamp);

        var map = new Dictionary<string, Material>
        {
            ["Arena_Stone"] = Lit("Arena_Stone", tex + "Arena_Stone", Color.white, 0.12f),
            ["Arena_Wood"] = Lit("Arena_Wood", tex + "Arena_Wood", Color.white, 0.18f),
            ["Arena_PaintRed"] = Lit("Arena_PaintRed", tex + "Arena_Wood", new Color(1.0f, 0.22f, 0.18f), 0.25f),
            ["Arena_PaintGreen"] = Lit("Arena_PaintGreen", tex + "Arena_Wood", new Color(0.3f, 0.95f, 0.38f), 0.25f),
            ["Arena_PaintNavy"] = Lit("Arena_PaintNavy", tex + "Arena_Wood", new Color(0.35f, 0.45f, 1.0f), 0.25f),
            ["Arena_RoofRed"] = Lit("Arena_RoofRed", tex + "Arena_Roof", new Color(0.85f, 0.16f, 0.13f), 0.3f),
            ["Arena_RoofGreen"] = Lit("Arena_RoofGreen", tex + "Arena_Roof", new Color(0.16f, 0.55f, 0.22f), 0.3f),
            ["Arena_RoofNavy"] = Lit("Arena_RoofNavy", tex + "Arena_Roof", new Color(0.2f, 0.25f, 0.62f), 0.3f),
            ["Arena_Iron"] = Lit("Arena_Iron", null, new Color(0.07f, 0.065f, 0.06f), 0.45f, metallic: 0.85f),
            ["Arena_Windows"] = Glow("Arena_Windows", new Color(3.2f, 1.9f, 0.8f)),
            ["Arena_Fire"] = Glow("Arena_Fire", new Color(6f, 2.4f, 0.6f)),
            ["Arena_Lantern"] = Glow("Arena_Lantern", new Color(5f, 4f, 2.4f)),
            ["Arena_Lines"] = Glow("Arena_Lines", new Color(0.55f, 0.55f, 0.5f)),
            ["Arena_BannerRed"] = Cloth("Arena_BannerRed", hoopTex + "Banner_Red.png"),
            ["Arena_BannerGreen"] = Cloth("Arena_BannerGreen", hoopTex + "Banner_Green.png"),
            ["Arena_BannerNavy"] = Cloth("Arena_BannerNavy", tex + "Banner_Navy.png"),
            ["Arena_PennantRed"] = Cloth("Arena_PennantRed", hoopTex + "Pennant_Red.png"),
            ["Arena_PennantGreen"] = Cloth("Arena_PennantGreen", hoopTex + "Pennant_Green.png"),
            ["Arena_PennantNavy"] = Cloth("Arena_PennantNavy", tex + "Pennant_Navy.png"),
        };

        bool changed = importer.materialImportMode != ModelImporterMaterialImportMode.ImportViaMaterialDescription
                       || !importer.isReadable || importer.importAnimation;
        importer.materialImportMode = ModelImporterMaterialImportMode.ImportViaMaterialDescription;
        importer.isReadable = true;                 // вымпелы колышутся
        importer.importAnimation = false;
        importer.animationType = ModelImporterAnimationType.None;
        importer.importCameras = false;
        importer.importLights = false;
        importer.importNormals = ModelImporterNormals.Import;
        importer.importTangents = ModelImporterTangents.CalculateMikk;
        var existing = importer.GetExternalObjectMap();
        foreach (var pair in map)
        {
            var id = new AssetImporter.SourceAssetIdentifier(typeof(Material), pair.Key);
            if (!existing.TryGetValue(id, out var current) || current != pair.Value)
            {
                importer.AddRemap(id, pair.Value);
                changed = true;
            }
        }
        AssetDatabase.SaveAssets();
        if (changed) importer.SaveAndReimport();
    }

    static Material Lit(string name, string texBase, Color tint, float smoothness, float metallic = 0f)
    {
        var m = MaterialAsset(name, "Universal Render Pipeline/Lit");
        m.SetColor("_BaseColor", tint);
        if (texBase != null)
        {
            m.SetTexture("_BaseMap", AssetDatabase.LoadAssetAtPath<Texture2D>(texBase + "_Albedo.png"));
            m.SetTexture("_BumpMap", AssetDatabase.LoadAssetAtPath<Texture2D>(texBase + "_Normal.png"));
            m.EnableKeyword("_NORMALMAP");
        }
        m.SetFloat("_Smoothness", smoothness);
        m.SetFloat("_Metallic", metallic);
        EditorUtility.SetDirty(m);
        return m;
    }

    static Material Cloth(string name, string texture)
    {
        var m = MaterialAsset(name, "Universal Render Pipeline/Lit");
        m.SetTexture("_BaseMap", AssetDatabase.LoadAssetAtPath<Texture2D>(texture));
        m.SetColor("_BaseColor", Color.white);
        m.SetFloat("_Smoothness", 0.1f);
        m.SetFloat("_Cull", 0f);
        m.doubleSidedGI = true;
        EditorUtility.SetDirty(m);
        return m;
    }

    static Material Glow(string name, Color hdr)
    {
        var m = MaterialAsset(name, "Universal Render Pipeline/Unlit");
        m.SetColor("_BaseColor", hdr);
        EditorUtility.SetDirty(m);
        return m;
    }

    static Material MaterialAsset(string name, string shader)
    {
        string folder = Folder + "/Materials";
        if (!AssetDatabase.IsValidFolder(folder)) AssetDatabase.CreateFolder(Folder, "Materials");
        string path = $"{folder}/{name}.mat";
        var m = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (m == null)
        {
            m = new Material(Shader.Find(shader)) { name = name };
            AssetDatabase.CreateAsset(m, path);
        }
        return m;
    }

    static void Texture(string path, bool normal, TextureWrapMode wrap = TextureWrapMode.Repeat)
    {
        var importer = AssetImporter.GetAtPath(path) as TextureImporter;
        if (importer == null) return;
        var type = normal ? TextureImporterType.NormalMap : TextureImporterType.Default;
        if (importer.textureType == type && importer.wrapMode == wrap) return;
        importer.textureType = type;
        importer.wrapMode = wrap;
        importer.anisoLevel = 8;          // трибуны видно под острым углом — так текстура меньше мылится
        importer.SaveAndReimport();
    }
}
#endif
