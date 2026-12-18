#if UNITY_EDITOR
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.XR.Interaction.Toolkit.Attachment;
using UnityEngine.XR.Interaction.Toolkit.Interactables;

/// <summary>
/// Финальный уровень, этап 3 — ядро матча на стадионе (сцена Level5):
///   * «Quidditch Match» в центре поля: правила, счёт, свисток, подсказки;
///   * сундук судьи с мячами: квоффл (багровый мяч из 3-го уровня) и два бладжера (чугунные мячи из 4-го);
///   * огромное табло над полем;
///   * 13 игроков-заглушек (пока простые фигуры из примитивов, на этапах 4–5 станут настоящими ботами);
///   * ты — третий охотник красных. Красные защищают кольца «Set A», зелёные — «Set B».
/// Запускается вручную через меню Broom; открытие проекта не изменяет сцены.
/// </summary>
public static class QuidditchSetup
{
    const string ScenePath = "Assets/Scenes/Level5.unity";
    const string RootName = "Quidditch Match";
    const string MatFolder = "Assets/Models/Quidditch/Materials";

    // Расстановка заглушек (относительно центра поля). Красные атакуют в +X, зелёные — в −X.
    static readonly (QTeam team, QRole role, Vector3 pos)[] Roster =
    {
        (QTeam.Red, QRole.Keeper, new Vector3(-60f, 13f, 0f)),
        (QTeam.Red, QRole.Chaser, new Vector3(-15f, 10f, -12f)),
        (QTeam.Red, QRole.Chaser, new Vector3(-15f, 10f, 12f)),
        (QTeam.Red, QRole.Beater, new Vector3(-25f, 16f, -8f)),
        (QTeam.Red, QRole.Beater, new Vector3(-25f, 16f, 8f)),
        (QTeam.Red, QRole.Seeker, new Vector3(-5f, 28f, -4f)),
        (QTeam.Green, QRole.Keeper, new Vector3(60f, 13f, 0f)),
        (QTeam.Green, QRole.Chaser, new Vector3(15f, 10f, -15f)),
        (QTeam.Green, QRole.Chaser, new Vector3(15f, 10f, 0f)),
        (QTeam.Green, QRole.Chaser, new Vector3(15f, 10f, 15f)),
        (QTeam.Green, QRole.Beater, new Vector3(25f, 16f, -8f)),
        (QTeam.Green, QRole.Beater, new Vector3(25f, 16f, 8f)),
        (QTeam.Green, QRole.Seeker, new Vector3(5f, 30f, 4f)),
    };

    [MenuItem("Broom/Build Quidditch Match")]
    public static void Build()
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
            if (Populate(scene))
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

    static bool Populate(Scene scene)
    {
        Transform arena = null;
        foreach (var sceneRoot in scene.GetRootGameObjects())
        {
            if (sceneRoot.name == "Quidditch Arena") arena = sceneRoot.transform;
            if (sceneRoot.name == RootName) Object.DestroyImmediate(sceneRoot);
        }
        if (arena == null)
        {
            Debug.LogWarning("[Quidditch] Нет стадиона — сначала Broom → Build Level 5 Arena.");
            return false;
        }
        Vector3 center = arena.position;

        var root = new GameObject(RootName);
        SceneManager.MoveGameObjectToScene(root, scene);
        root.transform.position = center;
        var match = root.AddComponent<QuidditchMatch>();

        // Сундук судьи
        var wood = AssetDatabase.LoadAssetAtPath<Material>("Assets/Models/Arena/Materials/Arena_Wood.mat");
        var iron = AssetDatabase.LoadAssetAtPath<Material>("Assets/Models/Arena/Materials/Arena_Iron.mat");
        var chest = new GameObject("Referee Chest").transform;
        chest.SetParent(root.transform, false);
        Prim(chest, PrimitiveType.Cube, "Body", new Vector3(0f, 0.4f, 0f), new Vector3(1.9f, 0.8f, 1.0f), wood, true);
        Prim(chest, PrimitiveType.Cube, "Lid", new Vector3(0f, 0.86f, -0.55f), new Vector3(1.95f, 0.08f, 0.3f), wood, false);
        foreach (float x in new[] { -0.75f, 0f, 0.75f })
            Prim(chest, PrimitiveType.Cube, "Band", new Vector3(x, 0.4f, 0f), new Vector3(0.08f, 0.84f, 1.04f), iron, false);

        // Квоффл
        var ballMesh = LoadMesh("Assets/Models/Ball/Ball.fbx");
        var ballMat = AssetDatabase.LoadAssetAtPath<Material>("Assets/Models/Ball/Materials/Ball_Leather.mat");
        var quaffleGo = new GameObject("Quaffle", typeof(MeshFilter), typeof(MeshRenderer), typeof(SphereCollider), typeof(Rigidbody));
        quaffleGo.transform.SetParent(root.transform, false);
        quaffleGo.transform.localPosition = new Vector3(0f, 1.05f, 0f);
        quaffleGo.GetComponent<MeshFilter>().sharedMesh = ballMesh;
        quaffleGo.GetComponent<MeshRenderer>().sharedMaterial = ballMat;
        quaffleGo.GetComponent<SphereCollider>().radius = 0.16f;
        var body = quaffleGo.GetComponent<Rigidbody>();
        body.mass = 0.45f;
        body.useGravity = false;
        body.linearDamping = 0.05f;
        body.angularDamping = 0.3f;
        body.interpolation = RigidbodyInterpolation.Interpolate;
        body.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
        var grab = quaffleGo.AddComponent<XRGrabInteractable>();
        grab.selectMode = InteractableSelectMode.Single;
        grab.movementType = XRBaseInteractable.MovementType.Instantaneous;
        grab.throwOnDetach = true;
        grab.throwVelocityScale = 1.4f;
        grab.throwAngularVelocityScale = 0.6f;
        grab.useDynamicAttach = true;
        grab.matchAttachPosition = true;
        grab.matchAttachRotation = true;
        grab.snapToColliderVolume = true;
        grab.attachEaseInTime = 0.06f;
        grab.farAttachMode = InteractableFarAttachMode.Far;
        grab.trackScale = false;
        var quaffle = quaffleGo.AddComponent<Quaffle>();

        // Бладжеры
        var ironMesh = LoadMesh("Assets/Models/IronBall/IronBall.fbx");
        var ironMat = AssetDatabase.LoadAssetAtPath<Material>("Assets/Models/IronBall/Materials/IronBall.mat");
        var bludgers = new Bludger[2];
        for (int i = 0; i < 2; i++)
        {
            var b = new GameObject($"Bludger {i + 1}", typeof(MeshFilter), typeof(MeshRenderer));
            b.transform.SetParent(root.transform, false);
            b.transform.localPosition = new Vector3(i == 0 ? -0.45f : 0.45f, 1.05f, 0f);
            b.GetComponent<MeshFilter>().sharedMesh = ironMesh;
            b.GetComponent<MeshRenderer>().sharedMaterial = ironMat;
            bludgers[i] = b.AddComponent<Bludger>();
        }

        // Табло
        var board = new GameObject("Score Board");
        board.transform.SetParent(root.transform, false);
        board.transform.localPosition = new Vector3(0f, 46f, 0f);
        var scoreBoard = board.AddComponent<ScoreBoard>();

        // Игроки-заглушки и судья
        var players = new GameObject("Players").transform;
        players.SetParent(root.transform, false);
        var red = Lit("Dummy_Red", new Color(0.62f, 0.07f, 0.05f), 0.25f);
        var green = Lit("Dummy_Green", new Color(0.07f, 0.4f, 0.13f), 0.25f);
        var navy = Lit("Dummy_Navy", new Color(0.08f, 0.1f, 0.3f), 0.25f);
        var skin = Lit("Dummy_Skin", new Color(0.85f, 0.66f, 0.52f), 0.2f);
        var broomWood = Lit("Dummy_Broom", new Color(0.32f, 0.2f, 0.1f), 0.3f);
        var gold = Lit("Dummy_Gold", new Color(0.9f, 0.68f, 0.2f), 0.6f, 0.8f);
        var dark = Lit("Dummy_Dark", new Color(0.05f, 0.05f, 0.05f), 0.4f);
        int index = 0;
        foreach (var entry in Roster)
        {
            QTeam team = entry.team;
            QRole role = entry.role;
            Vector3 pos = entry.pos;
            var rider = Dummy(players, $"{team} {role} {++index}", center + pos, team == QTeam.Red ? Vector3.right : Vector3.left,
                team == QTeam.Red ? red : green, skin, broomWood, role, gold, dark);
            var qp = rider.AddComponent<QuidditchPlayer>();
            var so = new SerializedObject(qp);
            so.FindProperty("team").enumValueIndex = (int)team;
            so.FindProperty("role").enumValueIndex = (int)role;
            so.FindProperty("home").vector3Value = center + pos;
            so.ApplyModifiedPropertiesWithoutUndo();
        }
        Dummy(players, "Referee", center + new Vector3(0f, 7f, 14f), Vector3.back, navy, skin, broomWood, QRole.Seeker, gold, dark);

        // Ссылки матча
        var mso = new SerializedObject(match);
        mso.FindProperty("quaffle").objectReferenceValue = quaffle;
        var list = mso.FindProperty("bludgers");
        list.arraySize = bludgers.Length;
        for (int i = 0; i < bludgers.Length; i++) list.GetArrayElementAtIndex(i).objectReferenceValue = bludgers[i];
        mso.FindProperty("scoreBoard").objectReferenceValue = scoreBoard;
        mso.FindProperty("setA").objectReferenceValue = arena.Find("Goals/Set A");
        mso.FindProperty("setB").objectReferenceValue = arena.Find("Goals/Set B");
        mso.ApplyModifiedPropertiesWithoutUndo();

        // Модели игроков вместо заглушек (если модель уже импортирована)
        RiderBuilder.DressAll(root.transform);

        Debug.Log("[Quidditch] Матч готов: квоффл, 2 бладжера, табло и 13 игроков. Ты — охотник красных.");
        return true;
    }

    /// <summary>Простая фигура на метле из примитивов (временная — до моделей этапа 5).</summary>
    static GameObject Dummy(Transform parent, string name, Vector3 position, Vector3 facing, Material robe, Material skin,
                            Material broomWood, QRole role, Material gold, Material dark)
    {
        var root = new GameObject(name);
        root.transform.SetParent(parent, false);
        root.transform.SetPositionAndRotation(position, Quaternion.LookRotation(facing, Vector3.up));
        var t = root.transform;
        bool seeker = role == QRole.Seeker;
        float s = seeker ? 0.85f : 1f;          // ловцы — самые лёгкие и маленькие
        Prim(t, PrimitiveType.Capsule, "Body", new Vector3(0f, 0.55f, -0.1f) * s, new Vector3(0.45f, 0.45f, 0.4f) * s, robe, true);
        Prim(t, PrimitiveType.Sphere, "Head", new Vector3(0f, 1.15f, 0f) * s, Vector3.one * 0.26f * s, skin, false);
        Prim(t, PrimitiveType.Cylinder, "Broom", new Vector3(0f, 0.2f, 0.2f), new Vector3(0.05f, 1.0f, 0.05f), broomWood, false, Quaternion.Euler(90f, 0f, 0f));
        Prim(t, PrimitiveType.Capsule, "Bristles", new Vector3(0f, 0.2f, -0.95f), new Vector3(0.28f, 0.35f, 0.28f), broomWood, false, Quaternion.Euler(90f, 0f, 0f));
        switch (role)
        {
            case QRole.Keeper:
                Prim(t, PrimitiveType.Cube, "Keeper Band", new Vector3(0f, 0.8f, -0.1f), new Vector3(0.48f, 0.08f, 0.42f), gold, false);
                break;
            case QRole.Beater:
                Prim(t, PrimitiveType.Cylinder, "Bat", new Vector3(0.38f, 0.75f, 0.15f), new Vector3(0.07f, 0.35f, 0.07f), broomWood, false, Quaternion.Euler(-30f, 0f, -20f));
                break;
            case QRole.Seeker:
                Prim(t, PrimitiveType.Sphere, "Goggles", new Vector3(0f, 1.17f * s, 0.11f), new Vector3(0.22f, 0.06f, 0.06f), gold, false);
                break;
            default:
                Prim(t, PrimitiveType.Cube, "Chaser Band", new Vector3(0f, 0.8f, -0.1f), new Vector3(0.48f, 0.06f, 0.42f), dark, false);
                break;
        }
        return root;
    }

    static GameObject Prim(Transform parent, PrimitiveType type, string name, Vector3 localPos, Vector3 scale, Material material,
                           bool keepCollider, Quaternion? rotation = null)
    {
        var go = GameObject.CreatePrimitive(type);
        go.name = name;
        go.transform.SetParent(parent, false);
        go.transform.localPosition = localPos;
        go.transform.localRotation = rotation ?? Quaternion.identity;
        go.transform.localScale = scale;
        go.GetComponent<MeshRenderer>().sharedMaterial = material;
        if (!keepCollider) Object.DestroyImmediate(go.GetComponent<Collider>());
        return go;
    }

    static Mesh LoadMesh(string path)
    {
        foreach (var obj in AssetDatabase.LoadAllAssetsAtPath(path))
            if (obj is Mesh m) return m;
        return null;
    }

    static Material Lit(string name, Color color, float smoothness, float metallic = 0f)
    {
        if (!AssetDatabase.IsValidFolder("Assets/Models/Quidditch")) AssetDatabase.CreateFolder("Assets/Models", "Quidditch");
        if (!AssetDatabase.IsValidFolder(MatFolder)) AssetDatabase.CreateFolder("Assets/Models/Quidditch", "Materials");
        string path = $"{MatFolder}/{name}.mat";
        var m = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (m == null)
        {
            m = new Material(Shader.Find("Universal Render Pipeline/Lit")) { name = name };
            AssetDatabase.CreateAsset(m, path);
        }
        m.SetColor("_BaseColor", color);
        m.SetFloat("_Smoothness", smoothness);
        m.SetFloat("_Metallic", metallic);
        EditorUtility.SetDirty(m);
        return m;
    }
}
#endif
