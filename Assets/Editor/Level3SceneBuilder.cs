#if UNITY_EDITOR
using System.Collections.Generic;
using System.IO;
using Unity.XR.CoreUtils;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.XR.Interaction.Toolkit.Attachment;
using UnityEngine.XR.Interaction.Toolkit.Interactables;

/// <summary>
/// Третий уровень — отдельная сцена Assets/Scenes/Level3.unity, копия второго (те же каменные кольца).
/// Добавляется большой багровый мяч (Assets/Models/Ball): сесть на метлу, взять мяч свободной рукой
/// и забросить его в кольцо, на которое показывает стрелка, — или влететь в кольцо вместе с мячом.
///
/// Запускается вручную через меню Broom; открытие проекта не изменяет сцены.
/// </summary>
public static class Level3SceneBuilder
{
    const string SourceScene = "Assets/Scenes/Level2.unity";
    const string ScenePath = "Assets/Scenes/Level3.unity";
    const string LevelName = "Level 3 · Мяч";
    const string BallFolder = "Assets/Models/Ball";
    const string BallModel = BallFolder + "/Ball.fbx";
    const string BallName = "Game Ball";
    const float BallRadius = 0.16f;

    // Порядок колец (набор A — ближний, B — дальний; место: -1 левое, 0 среднее, 1 правое)
    static readonly (string set, string slot)[] Order =
        { ("A", "Right"), ("B", "Center"), ("A", "Left"), ("B", "Right"), ("A", "Center"), ("B", "Left") };
    static readonly string[] Hints =
    {
        "Брось мяч в кольцо, на которое показывает стрелка, — или влети в него с мячом",
        "Бросок — отпусти кнопку хвата во время замаха",
        "Мяч летит вместе с метлой: на скорости бросай с упреждением",
        "",
        "Упавший мяч сам вернётся к тебе",
        "Последнее кольцо!",
    };

    [MenuItem("Broom/Build Level 3 Scene")]
    public static void Build()
    {
        if (!File.Exists(ScenePath) && !AssetDatabase.CopyAsset(SourceScene, ScenePath))
        {
            Debug.LogWarning("[Level 3] Не получилось скопировать " + SourceScene);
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

        var scenes = new List<EditorBuildSettingsScene>(EditorBuildSettings.scenes);
        if (!scenes.Exists(s => s.path == ScenePath))
        {
            scenes.Add(new EditorBuildSettingsScene(ScenePath, true));
            EditorBuildSettings.scenes = scenes.ToArray();
        }
    }

    static bool Populate(Scene scene)
    {
        Level level = null;
        GameObject broom = null;
        XROrigin origin = null;
        foreach (var root in scene.GetRootGameObjects())
        {
            if (level == null) level = root.GetComponentInChildren<Level>(true);
            if (origin == null) origin = root.GetComponentInChildren<XROrigin>(true);
            if (broom == null && root.name == "Broom") broom = root;
        }
        if (level == null || broom == null)
        {
            Debug.LogWarning("[Level 3] В копии второго уровня не нашлось уровня или метлы.");
            return false;
        }

        // 1. Уровень: мяч вместо полёта сквозь кольца, свой порядок и подсказки
        level.gameObject.name = LevelName;
        bool needsStone = false;
        foreach (var ring in level.GetComponentsInChildren<FlightRing>(true))
            if (ring.transform.Find("Stone Model") == null) needsStone = true;
        if (needsStone) StoneHoopBuilder.DecorateLevel(level.transform);

        var hoops = new Dictionary<string, FlightRing>();
        foreach (var ring in level.GetComponentsInChildren<FlightRing>(true)) hoops[ring.name] = ring;

        var lso = new SerializedObject(level);
        lso.FindProperty("title").stringValue = "Забрось мяч";
        lso.FindProperty("passBy").enumValueIndex = (int)Level.PassMode.Ball;
        lso.FindProperty("defaultHint").stringValue = "Брось мяч в кольцо, на которое показывает стрелка";
        lso.FindProperty("mountHint").stringValue = "Сядь на метлу — возьми её обеими руками. Мяч подождёт рядом";
        var order = lso.FindProperty("order");
        order.arraySize = Order.Length;
        for (int i = 0; i < Order.Length; i++)
        {
            string name = $"Hoop {Order[i].set} {Order[i].slot}";
            if (!hoops.TryGetValue(name, out var ring))
            {
                Debug.LogWarning("[Level 3] Нет кольца " + name);
                continue;
            }
            order.GetArrayElementAtIndex(i).objectReferenceValue = ring;
            var rso = new SerializedObject(ring);
            rso.FindProperty("hint").stringValue = Hints[i];
            rso.ApplyModifiedPropertiesWithoutUndo();
        }
        lso.ApplyModifiedPropertiesWithoutUndo();

        // 2. Мяч: парит справа от метлы на высоте груди
        foreach (var root in scene.GetRootGameObjects())
            if (root.name == BallName) Object.DestroyImmediate(root);
        var ball = CreateBall();
        if (ball == null) return false;
        SceneManager.MoveGameObjectToScene(ball, scene);
        Vector3 right = origin != null ? origin.transform.right : Vector3.right;
        ball.transform.position = broom.transform.position + right * 0.75f + Vector3.up * 0.3f;

        EditorSceneManager.MarkSceneDirty(scene);
        Debug.Log("[Level 3] Сцена Level3: мяч и 6 каменных колец.");
        return true;
    }

    static GameObject CreateBall()
    {
        Mesh mesh = null;
        foreach (var obj in AssetDatabase.LoadAllAssetsAtPath(BallModel))
            if (obj is Mesh m) mesh = m;
        if (mesh == null)
        {
            Debug.LogWarning("[Level 3] Нет меша в " + BallModel);
            return null;
        }
        var material = BallMaterial();

        var ball = new GameObject(BallName, typeof(MeshFilter), typeof(MeshRenderer), typeof(SphereCollider), typeof(Rigidbody));
        ball.GetComponent<MeshFilter>().sharedMesh = mesh;
        ball.GetComponent<MeshRenderer>().sharedMaterial = material;
        ball.GetComponent<SphereCollider>().radius = BallRadius;

        var body = ball.GetComponent<Rigidbody>();
        body.mass = 0.45f;
        body.useGravity = false;
        body.linearDamping = 0.05f;
        body.angularDamping = 0.3f;
        body.interpolation = RigidbodyInterpolation.Interpolate;
        body.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;

        var grab = ball.AddComponent<XRGrabInteractable>();
        grab.selectMode = InteractableSelectMode.Single;
        grab.movementType = XRBaseInteractable.MovementType.Instantaneous;
        grab.throwOnDetach = true;
        grab.throwVelocityScale = 1.4f;
        grab.throwAngularVelocityScale = 0.6f;
        grab.useDynamicAttach = true;              // берётся там, где схватил
        grab.matchAttachPosition = true;
        grab.matchAttachRotation = true;
        grab.snapToColliderVolume = true;
        grab.attachEaseInTime = 0.06f;
        grab.farAttachMode = InteractableFarAttachMode.Far;   // лучом тоже можно притянуть в руку
        grab.trackScale = false;

        ball.AddComponent<GameBall>();
        return ball;
    }

    static Material BallMaterial()
    {
        string tex = BallFolder + "/Textures/";
        Configure(tex + "Ball_Albedo.png", false, true);
        Configure(tex + "Ball_Normal.png", true, false);
        Configure(tex + "Ball_MetallicSmoothness.png", false, false);

        var importer = AssetImporter.GetAtPath(BallModel) as ModelImporter;
        if (importer != null && importer.materialImportMode != ModelImporterMaterialImportMode.None)
        {
            importer.materialImportMode = ModelImporterMaterialImportMode.None;
            importer.importAnimation = false;
            importer.animationType = ModelImporterAnimationType.None;
            importer.importTangents = ModelImporterTangents.CalculateMikk;
            importer.SaveAndReimport();
        }

        string folder = BallFolder + "/Materials";
        if (!AssetDatabase.IsValidFolder(folder)) AssetDatabase.CreateFolder(BallFolder, "Materials");
        string path = folder + "/Ball_Leather.mat";
        var m = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (m == null)
        {
            m = new Material(Shader.Find("Universal Render Pipeline/Lit")) { name = "Ball_Leather" };
            AssetDatabase.CreateAsset(m, path);
        }
        m.SetTexture("_BaseMap", AssetDatabase.LoadAssetAtPath<Texture2D>(tex + "Ball_Albedo.png"));
        m.SetColor("_BaseColor", Color.white);
        m.SetTexture("_BumpMap", AssetDatabase.LoadAssetAtPath<Texture2D>(tex + "Ball_Normal.png"));
        m.SetFloat("_BumpScale", 1f);
        m.EnableKeyword("_NORMALMAP");
        m.SetTexture("_MetallicGlossMap", AssetDatabase.LoadAssetAtPath<Texture2D>(tex + "Ball_MetallicSmoothness.png"));
        m.EnableKeyword("_METALLICSPECGLOSSMAP");
        m.SetFloat("_Smoothness", 1f);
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
