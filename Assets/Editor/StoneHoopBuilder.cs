#if UNITY_EDITOR
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// Каменные кольца для второго уровня. Модель сделана в Blender (Assets/Models/StoneHoop/StoneHoop.fbx)
/// из модулей: верх (кольцо из клиньев с замковым камнем, железные стяжки, флагшток с вымпелом,
/// знамёна на капители), барабаны колонны (3 вида) и ступенчатое основание с обломками.
/// Колонна собирается из барабанов под высоту каждого кольца, основание садится на рельеф.
/// Набор A — красные флаги, набор B — зелёные. Камень и колонна твёрдые (коллайдеры).
///
/// Запускается вручную через меню Broom; открытие проекта не изменяет сцены.
/// </summary>
public static class StoneHoopBuilder
{
    const string Folder = "Assets/Models/StoneHoop";
    const string ModelPath = Folder + "/StoneHoop.fbx";
    const string TexFolder = Folder + "/Textures";
    const string MatFolder = Folder + "/Materials";
    const string Level2Scene = "Assets/Scenes/Level2.unity";
    const string ModelName = "Stone Model";

    // Размеры модели (как в Blender-скрипте)
    const float CapBottom = -3.85f;       // низ капители относительно центра кольца
    const float BaseTop = 0.9f;           // верх основания над его нижней точкой
    const float BaseHalf = 1.2f;          // половина ширины нижней ступени
    const float DrumRadius = 0.47f;
    const float OpeningRadius = 2.25f;    // внутренний радиус каменного кольца
    const float GlowRadius = 2.5f;        // светящиеся вставки на гранях кольца
    const float GlowThickness = 0.05f;
    const float GlowOffset = 0.275f;
    const float MarkerHeight = 6.2f;      // указатель Persona — над флагштоком

    class Assets
    {
        public readonly Dictionary<string, Mesh> meshes = new Dictionary<string, Mesh>();
        public Material stone, iron, bannerRed, bannerGreen, pennantRed, pennantGreen;
    }

    [MenuItem("Broom/Build Stone Hoops (Level 2)")]
    public static void BuildInLevel2()
    {
        if (!File.Exists(Level2Scene))
        {
            Debug.LogWarning("[Stone Hoops] Нет сцены Level2 — сначала Broom → Build Level 2 Scene.");
            return;
        }
        Scene scene = SceneManager.GetSceneByPath(Level2Scene);
        bool openedHere = false;
        if (!scene.isLoaded)
        {
            scene = EditorSceneManager.OpenScene(Level2Scene, OpenSceneMode.Additive);
            openedHere = true;
        }
        try
        {
            int count = 0;
            foreach (var root in scene.GetRootGameObjects())
                foreach (var level in root.GetComponentsInChildren<Level>(true))
                    count += DecorateLevel(level.transform);
            if (count > 0)
            {
                EditorSceneManager.MarkSceneDirty(scene);
                EditorSceneManager.SaveScene(scene);
            }
            Debug.Log($"[Stone Hoops] Каменных колец собрано: {count}.");
        }
        finally
        {
            if (openedHere) EditorSceneManager.CloseScene(scene, true);
        }
    }

    /// <summary>Ставит каменные модели на все кольца уровня. Возвращает, сколько колец оформлено.</summary>
    public static int DecorateLevel(Transform level)
    {
        if (!Prepare(out var assets)) return 0;
        Terrain terrain = null;
        foreach (var root in level.gameObject.scene.GetRootGameObjects())
            if ((terrain = root.GetComponentInChildren<Terrain>(true)) != null) break;

        int count = 0;
        foreach (var ring in level.GetComponentsInChildren<FlightRing>(true))
        {
            bool red = ring.name.Contains("Hoop A") || (ring.transform.parent != null && ring.transform.parent.name.Contains("Set A"));
            Decorate(ring, assets, red, terrain);
            count++;
        }
        return count;
    }

    static void Decorate(FlightRing ring, Assets a, bool red, Terrain terrain)
    {
        Transform t = ring.transform;
        var old = t.Find(ModelName);
        if (old != null) Object.DestroyImmediate(old.gameObject);

        var model = new GameObject(ModelName).transform;
        model.SetParent(t, false);
        var rnd = new System.Random(StableHash(ring.name));

        // Верх: камень, металл, флаги
        var top = Part(model, "Top Stone", a.meshes["Hoop_Top_Stone"], a.stone, Vector3.zero, Quaternion.identity, Vector3.one, true);
        top.AddComponent<MeshCollider>().sharedMesh = a.meshes["Hoop_Top_Stone"];
        Part(model, "Top Metal", a.meshes["Hoop_Top_Metal"], a.iron, Vector3.zero, Quaternion.identity, Vector3.one, true);
        var pennant = Part(model, "Pennant", a.meshes["Hoop_Pennant"], red ? a.pennantRed : a.pennantGreen,
            Vector3.zero, Quaternion.identity, Vector3.one, false);
        pennant.AddComponent<FlagWave>().Configure(FlagWave.Mode.Pennant, 0.11f, 3.4f, 1.0f);
        var banners = Part(model, "Banners", a.meshes["Hoop_Banners"], red ? a.bannerRed : a.bannerGreen,
            Vector3.zero, Quaternion.identity, Vector3.one, false);
        banners.AddComponent<FlagWave>().Configure(FlagWave.Mode.Banner, 0.07f, 1.7f, 2.4f);

        // Основание садится на самую низкую точку рельефа под ним (верхний край ступени не висит в воздухе)
        float hoopY = t.position.y;
        float ground = float.MaxValue;
        foreach (var offset in new[] { Vector3.zero, new Vector3(BaseHalf, 0, BaseHalf), new Vector3(-BaseHalf, 0, BaseHalf),
                                       new Vector3(BaseHalf, 0, -BaseHalf), new Vector3(-BaseHalf, 0, -BaseHalf) })
        {
            Vector3 p = t.position + t.rotation * offset;
            ground = Mathf.Min(ground, terrain != null ? terrain.SampleHeight(p) + terrain.transform.position.y : 0f);
        }
        float baseY = ground - hoopY - 0.05f;
        var baseGo = Part(model, "Base", a.meshes["Hoop_Base"], a.stone, new Vector3(0f, baseY, 0f),
            Quaternion.Euler(0f, 90f * rnd.Next(4), 0f), Vector3.one, true);
        var box = baseGo.AddComponent<BoxCollider>();
        box.center = new Vector3(0f, 0.3f, 0f);
        box.size = new Vector3(BaseHalf * 2f, 1.0f, BaseHalf * 2f);

        // Колонна из барабанов: целое число барабанов, чуть растянутых под нужную высоту
        float bottom = baseY + BaseTop;
        float length = CapBottom - bottom;
        var column = new GameObject("Column").transform;
        column.SetParent(model, false);
        if (length > 0.2f)
        {
            int drums = Mathf.Max(1, Mathf.RoundToInt(length));
            float h = length / drums;
            for (int i = 0; i < drums; i++)
            {
                string kind = i % 3 == 1 ? "Hoop_Drum_B" : (rnd.NextDouble() < 0.3 ? "Hoop_Drum_C" : "Hoop_Drum_A");
                Part(column, $"Drum {i + 1}", a.meshes[kind], a.stone, new Vector3(0f, bottom + i * h, 0f),
                    Quaternion.Euler(0f, rnd.Next(360), 0f), new Vector3(1f, h, 1f), true);
            }
            var capsule = column.gameObject.AddComponent<CapsuleCollider>();
            capsule.direction = 1;
            capsule.radius = DrumRadius;
            capsule.height = length + DrumRadius * 2f;
            capsule.center = new Vector3(0f, (bottom + CapBottom) * 0.5f, 0f);
        }

        // Свечение кольца переезжает на грани камня, проём — по внутреннему краю
        var so = new SerializedObject(ring);
        so.FindProperty("poleLength").floatValue = 0f;
        so.FindProperty("radius").floatValue = GlowRadius;
        so.FindProperty("thickness").floatValue = GlowThickness;
        so.FindProperty("openingRadius").floatValue = OpeningRadius;
        so.FindProperty("glowFaceOffset").floatValue = GlowOffset;
        so.FindProperty("markerHeight").floatValue = MarkerHeight;
        so.ApplyModifiedPropertiesWithoutUndo();
    }

    static GameObject Part(Transform parent, string name, Mesh mesh, Material material,
                           Vector3 position, Quaternion rotation, Vector3 scale, bool isStatic)
    {
        var go = new GameObject(name, typeof(MeshFilter), typeof(MeshRenderer));
        go.transform.SetParent(parent, false);
        go.transform.localPosition = position;
        go.transform.localRotation = rotation;
        go.transform.localScale = scale;
        go.GetComponent<MeshFilter>().sharedMesh = mesh;
        go.GetComponent<MeshRenderer>().sharedMaterial = material;
        if (isStatic) GameObjectUtility.SetStaticEditorFlags(go, StaticEditorFlags.BatchingStatic);
        return go;
    }

    static int StableHash(string s)
    {
        unchecked
        {
            int h = 17;
            foreach (char c in s) h = h * 31 + c;
            return h;
        }
    }

    // ───────────────────────── ассеты ─────────────────────────

    static bool Prepare(out Assets assets)
    {
        assets = new Assets();
        if (!File.Exists(ModelPath))
        {
            Debug.LogWarning("[Stone Hoops] Нет модели " + ModelPath);
            return false;
        }

        ConfigureModel();
        ConfigureTexture(TexFolder + "/StoneHoop_Albedo.png", false, true, 4096, TextureWrapMode.Repeat);
        ConfigureTexture(TexFolder + "/StoneHoop_Normal.png", true, false, 4096, TextureWrapMode.Repeat);
        ConfigureTexture(TexFolder + "/StoneHoop_MetallicSmoothness.png", false, false, 4096, TextureWrapMode.Repeat);
        foreach (var team in new[] { "Red", "Green" })
        {
            ConfigureTexture($"{TexFolder}/Banner_{team}.png", false, true, 2048, TextureWrapMode.Clamp);
            ConfigureTexture($"{TexFolder}/Pennant_{team}.png", false, true, 2048, TextureWrapMode.Clamp);
        }

        foreach (var obj in AssetDatabase.LoadAllAssetsAtPath(ModelPath))
            if (obj is Mesh mesh) assets.meshes[mesh.name] = mesh;
        foreach (var needed in new[] { "Hoop_Top_Stone", "Hoop_Top_Metal", "Hoop_Pennant", "Hoop_Banners", "Hoop_Base",
                                       "Hoop_Drum_A", "Hoop_Drum_B", "Hoop_Drum_C" })
        {
            if (!assets.meshes.ContainsKey(needed))
            {
                Debug.LogWarning("[Stone Hoops] В StoneHoop.fbx нет меша " + needed);
                return false;
            }
        }

        if (!AssetDatabase.IsValidFolder(MatFolder)) AssetDatabase.CreateFolder(Folder, "Materials");
        assets.stone = LitMaterial("StoneHoop_Stone", m =>
        {
            m.SetTexture("_BaseMap", Tex("StoneHoop_Albedo"));
            m.SetColor("_BaseColor", Color.white);
            m.SetTexture("_BumpMap", Tex("StoneHoop_Normal"));
            m.SetFloat("_BumpScale", 1.2f);
            m.EnableKeyword("_NORMALMAP");
            m.SetTexture("_MetallicGlossMap", Tex("StoneHoop_MetallicSmoothness"));
            m.EnableKeyword("_METALLICSPECGLOSSMAP");
            m.SetFloat("_Smoothness", 1f);
        });
        assets.iron = LitMaterial("StoneHoop_Iron", m =>
        {
            m.SetColor("_BaseColor", new Color(0.09f, 0.08f, 0.075f));
            m.SetFloat("_Metallic", 0.85f);
            m.SetFloat("_Smoothness", 0.5f);
        });
        assets.bannerRed = FlagMaterial("StoneHoop_Banner_Red", "Banner_Red");
        assets.bannerGreen = FlagMaterial("StoneHoop_Banner_Green", "Banner_Green");
        assets.pennantRed = FlagMaterial("StoneHoop_Pennant_Red", "Pennant_Red");
        assets.pennantGreen = FlagMaterial("StoneHoop_Pennant_Green", "Pennant_Green");
        AssetDatabase.SaveAssets();
        return true;
    }

    static Texture2D Tex(string name) => AssetDatabase.LoadAssetAtPath<Texture2D>($"{TexFolder}/{name}.png");

    static Material FlagMaterial(string name, string texture)
    {
        return LitMaterial(name, m =>
        {
            m.SetTexture("_BaseMap", Tex(texture));
            m.SetColor("_BaseColor", Color.white);
            m.SetFloat("_Smoothness", 0.12f);
            m.SetFloat("_Cull", 0f);             // ткань видно с обеих сторон
            m.doubleSidedGI = true;
        });
    }

    static Material LitMaterial(string name, System.Action<Material> setup)
    {
        string path = $"{MatFolder}/{name}.mat";
        var material = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (material == null)
        {
            material = new Material(Shader.Find("Universal Render Pipeline/Lit")) { name = name };
            AssetDatabase.CreateAsset(material, path);
        }
        setup(material);
        EditorUtility.SetDirty(material);
        return material;
    }

    static void ConfigureModel()
    {
        var importer = AssetImporter.GetAtPath(ModelPath) as ModelImporter;
        if (importer == null) return;
        bool changed = !importer.isReadable
                       || importer.materialImportMode != ModelImporterMaterialImportMode.None
                       || importer.importAnimation
                       || importer.animationType != ModelImporterAnimationType.None
                       || importer.importTangents != ModelImporterTangents.CalculateMikk;
        if (!changed) return;
        importer.isReadable = true;                                     // флаги колышутся — меш правится в игре
        importer.materialImportMode = ModelImporterMaterialImportMode.None;
        importer.importAnimation = false;
        importer.animationType = ModelImporterAnimationType.None;
        importer.importCameras = false;
        importer.importLights = false;
        importer.importNormals = ModelImporterNormals.Import;
        importer.importTangents = ModelImporterTangents.CalculateMikk;
        importer.SaveAndReimport();
    }

    static void ConfigureTexture(string path, bool normal, bool srgb, int maxSize, TextureWrapMode wrap)
    {
        var importer = AssetImporter.GetAtPath(path) as TextureImporter;
        if (importer == null) return;
        var type = normal ? TextureImporterType.NormalMap : TextureImporterType.Default;
        if (importer.textureType == type && importer.sRGBTexture == srgb && importer.maxTextureSize == maxSize && importer.wrapMode == wrap)
            return;
        importer.textureType = type;
        importer.sRGBTexture = srgb;
        importer.maxTextureSize = maxSize;
        importer.wrapMode = wrap;
        importer.anisoLevel = 4;
        importer.mipmapEnabled = true;
        importer.SaveAndReimport();
    }
}
#endif
