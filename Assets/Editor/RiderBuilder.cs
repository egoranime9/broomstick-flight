#if UNITY_EDITOR
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// Финальный уровень, этап 5 — модели игроков. Заменяет фигуры-заглушки из примитивов на всадников
/// из Assets/Models/Rider/Rider.fbx (сделаны в Blender): тело в мантии, руки, плащ с номером, метла,
/// снаряжение по роли — бита у загонщиков, перчатки и щитки у вратарей, очки у ловцов.
/// Запускается вручную через меню Broom; открытие проекта не изменяет сцены.
/// </summary>
public static class RiderBuilder
{
    const string Folder = "Assets/Models/Rider";
    const string Model = Folder + "/Rider.fbx";
    const string ScenePath = "Assets/Scenes/Level5.unity";
    const string RiderName = "Rider";

    [MenuItem("Broom/Dress Quidditch Players")]
    public static void DressLevel5()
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
            foreach (var root in scene.GetRootGameObjects())
                if (root.name == "Quidditch Match" && DressAll(root.transform) > 0)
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

    /// <summary>Одеть всех игроков и судью внутри объекта матча. Возвращает число одетых.</summary>
    public static int DressAll(Transform matchRoot)
    {
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(Model);
        if (prefab == null) return 0;
        var palette = PrepareMaterials();
        if (palette == null) return 0;

        var players = matchRoot.Find("Players");
        if (players == null) return 0;
        int redIndex = 0, greenIndex = 0, count = 0;
        foreach (Transform t in players)
        {
            var qp = t.GetComponent<QuidditchPlayer>();
            bool referee = qp == null;
            QTeam team = referee ? QTeam.Red : qp.Team;
            QRole role = referee ? QRole.Chaser : qp.Role;

            // убрать заглушку
            for (int i = t.childCount - 1; i >= 0; i--) Object.DestroyImmediate(t.GetChild(i).gameObject);

            var rider = (GameObject)PrefabUtility.InstantiatePrefab(prefab, t.gameObject.scene);
            PrefabUtility.UnpackPrefabInstance(rider, PrefabUnpackMode.Completely, InteractionMode.AutomatedAction);
            rider.name = RiderName;
            rider.transform.SetParent(t, false);
            rider.transform.localPosition = new Vector3(0f, 0.2f, 0f);
            rider.transform.localRotation = Quaternion.identity;

            bool keeper = role == QRole.Keeper;
            Keep(rider.transform, "Rider_Arm_L", !keeper);
            Keep(rider.transform, "Rider_Arm_R", !keeper);
            Keep(rider.transform, "Rider_Arm_L_Keeper", keeper);
            Keep(rider.transform, "Rider_Arm_R_Keeper", keeper);
            Keep(rider.transform, "Rider_Bat", role == QRole.Beater && !referee);
            Keep(rider.transform, "Rider_Goggles", role == QRole.Seeker && !referee);

            // хитбокс — чтобы в игрока можно было врезаться, а квоффл от него отскакивал
            var hitbox = new GameObject("Hitbox").AddComponent<CapsuleCollider>();
            hitbox.transform.SetParent(t, false);
            hitbox.center = new Vector3(0f, 0.55f, -0.05f);
            hitbox.height = 1.3f;
            hitbox.radius = 0.32f;

            int row = referee ? 15 : (team == QTeam.Red ? redIndex++ : 8 + greenIndex++);
            int number = referee ? 8 : RoleNumber(role, team == QTeam.Red ? redIndex : greenIndex);
            var look = t.GetComponent<RiderLook>();
            if (look == null) look = t.gameObject.AddComponent<RiderLook>();
            look.armLeft = Find(rider.transform, keeper ? "Rider_Arm_L_Keeper" : "Rider_Arm_L");
            look.armRight = Find(rider.transform, keeper ? "Rider_Arm_R_Keeper" : "Rider_Arm_R");
            look.cape = Find(rider.transform, "Rider_Cape");
            look.bat = Find(rider.transform, "Rider_Bat");
            look.body = Find(rider.transform, "Rider_Body");
            var number_ = Find(rider.transform, "Rider_Number");
            if (number_ != null && look.cape != null) number_.SetParent(look.cape, true);   // нашивка двигается вместе с плащом
            if (look.bat != null && look.armRight != null) look.bat.SetParent(look.armRight, true);
            look.Configure(Mathf.Min(row, 15), number);
            EditorUtility.SetDirty(look);
            count++;
        }
        Debug.Log($"[Riders] Одето игроков: {count}.");
        return count;
    }

    static int RoleNumber(QRole role, int order)
    {
        switch (role)
        {
            case QRole.Keeper: return 1;
            case QRole.Seeker: return 7;
            case QRole.Beater: return 5 + (order % 2);
            default: return 2 + (order % 3);
        }
    }

    static void Keep(Transform rider, string name, bool keep)
    {
        var t = rider.Find(name);
        if (t != null && !keep) Object.DestroyImmediate(t.gameObject);
    }

    static Transform Find(Transform root, string name)
    {
        foreach (var t in root.GetComponentsInChildren<Transform>(true))
            if (t.name == name) return t;
        return null;
    }

    static Material PrepareMaterials()
    {
        string tex = Folder + "/Textures/";
        var pal = AssetImporter.GetAtPath(tex + "Rider_Palette.png") as TextureImporter;
        if (pal == null) return null;
        if (pal.filterMode != FilterMode.Point || pal.mipmapEnabled)
        {
            pal.filterMode = FilterMode.Point;
            pal.mipmapEnabled = false;
            pal.textureCompression = TextureImporterCompression.Uncompressed;
            pal.wrapMode = TextureWrapMode.Clamp;
            pal.SaveAndReimport();
        }
        var nums = AssetImporter.GetAtPath(tex + "Rider_Numbers.png") as TextureImporter;
        if (nums != null && nums.wrapMode != TextureWrapMode.Clamp)
        {
            nums.wrapMode = TextureWrapMode.Clamp;
            nums.SaveAndReimport();
        }

        string folder = Folder + "/Materials";
        if (!AssetDatabase.IsValidFolder(folder)) AssetDatabase.CreateFolder(Folder, "Materials");
        var palette = Lit(folder + "/Rider_Palette.mat", "Rider_Palette", tex + "Rider_Palette.png", 0.22f);
        var number = Lit(folder + "/Rider_Number.mat", "Rider_Number", tex + "Rider_Numbers.png", 0.3f);

        var importer = AssetImporter.GetAtPath(Model) as ModelImporter;
        if (importer != null)
        {
            var map = importer.GetExternalObjectMap();
            var idPal = new AssetImporter.SourceAssetIdentifier(typeof(Material), "Rider_Palette");
            var idNum = new AssetImporter.SourceAssetIdentifier(typeof(Material), "Rider_Number");
            bool changed = importer.materialImportMode != ModelImporterMaterialImportMode.ImportViaMaterialDescription
                           || !map.TryGetValue(idPal, out var a) || a != palette || !map.TryGetValue(idNum, out var b) || b != number;
            if (changed)
            {
                importer.materialImportMode = ModelImporterMaterialImportMode.ImportViaMaterialDescription;
                importer.AddRemap(idPal, palette);
                importer.AddRemap(idNum, number);
                importer.importAnimation = false;
                importer.animationType = ModelImporterAnimationType.None;
                importer.importCameras = false;
                importer.importLights = false;
                importer.SaveAndReimport();
            }
        }
        AssetDatabase.SaveAssets();
        return palette;
    }

    static Material Lit(string path, string name, string texture, float smoothness)
    {
        var m = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (m == null)
        {
            m = new Material(Shader.Find("Universal Render Pipeline/Lit")) { name = name };
            AssetDatabase.CreateAsset(m, path);
        }
        m.SetTexture("_BaseMap", AssetDatabase.LoadAssetAtPath<Texture2D>(texture));
        m.SetColor("_BaseColor", Color.white);
        m.SetFloat("_Smoothness", smoothness);
        EditorUtility.SetDirty(m);
        return m;
    }
}
#endif
