#if UNITY_EDITOR
using System;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Unity.XR.CoreUtils;

public static class BaselineValidation
{
    [MenuItem("Broom/Connect Baseline Navigation")]
    public static void ConnectNavigation()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode) return;
        foreach (var entry in EditorBuildSettings.scenes.Where(s => s.enabled))
        {
            var scene = SceneManager.GetSceneByPath(entry.path);
            bool opened = !scene.isLoaded;
            if (opened) scene = EditorSceneManager.OpenScene(entry.path, OpenSceneMode.Additive);
            try
            {
                if (scene.GetRootGameObjects().Any(r => r.GetComponentInChildren<GameFlow>(true) != null)) continue;
                var go = new GameObject("Game Flow", typeof(GameFlow));
                SceneManager.MoveGameObjectToScene(go, scene);
                EditorSceneManager.MarkSceneDirty(scene);
                EditorSceneManager.SaveScene(scene);
            }
            finally { if (opened) EditorSceneManager.CloseScene(scene, true); }
        }
        Debug.Log("[Baseline] Navigation connected in all five scenes.");
    }

    [MenuItem("Broom/Validate Baseline Scenes")]
    public static void Validate()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode) return;
        int errors = 0;
        foreach (var entry in EditorBuildSettings.scenes.Where(s => s.enabled))
        {
            var scene = SceneManager.GetSceneByPath(entry.path);
            bool opened = !scene.isLoaded;
            if (opened) scene = EditorSceneManager.OpenScene(entry.path, OpenSceneMode.Additive);
            try
            {
                var roots = scene.GetRootGameObjects();
                var components = roots.SelectMany(r => r.GetComponentsInChildren<Component>(true)).ToArray();
                void Check(bool ok, string message)
                {
                    if (!ok) { errors++; Debug.LogError("[Baseline] " + scene.name + ": " + message); }
                }
                Check(components.All(c => c != null), "Missing Script");
                Check(components.OfType<XROrigin>().Count() == 1, "Expected one XR Origin");
                Check(components.OfType<BroomController>().Count() == 1, "Expected one broom");
                Check(components.OfType<HatMenu>().Count() == 1, "Expected one hat menu");
                Check(components.OfType<GameFlow>().Count() == 1, "Expected one GameFlow");
                if (scene.name == "Level5")
                {
                    var match = components.OfType<QuidditchMatch>().SingleOrDefault();
                    Check(match != null, "Match missing");
                    Check(components.OfType<Quaffle>().Count() == 1, "Quaffle missing");
                    Check(components.OfType<Bludger>().Count() == 2, "Expected two bludgers");
                    Check(components.OfType<QuidditchPlayer>().Count() == 13, "Expected 13 bots before human spawns");
                    Check(components.OfType<FlightRing>().Count() == 6, "Expected six goal hoops");
                    if (match != null)
                    {
                        var so = new SerializedObject(match);
                        foreach (string key in new[] { "quaffle", "scoreBoard", "setA", "setB" })
                            Check(so.FindProperty(key).objectReferenceValue != null, "Missing match reference: " + key);
                    }
                }
                else if (scene.name == "Level4") Check(components.OfType<DodgeLevel>().Any(), "DodgeLevel missing");
                else Check(components.OfType<LevelManager>().Any(), "LevelManager missing");
                Debug.Log("[Baseline] Inspected " + scene.name);
            }
            finally { if (opened) EditorSceneManager.CloseScene(scene, true); }
        }
        if (errors == 0) Debug.Log("[Baseline] PASS: all five scenes and match references validated.");
        else Debug.LogError("[Baseline] FAIL: " + errors + " problems.");
    }

    [MenuItem("Broom/Smoke Test Match (Play Mode)")]
    public static async void SmokeMatch()
    {
        if (!EditorApplication.isPlaying) { Debug.LogWarning("[Baseline] Enter Play Mode in Level5 first."); return; }
        var match = UnityEngine.Object.FindAnyObjectByType<QuidditchMatch>();
        if (match == null) { Debug.LogError("[Baseline] Match missing."); return; }
        try
        {
            if (match.Players.Count != 14 || match.Human == null || match.Quaffle == null)
                throw new Exception("Roster or ball not initialized");
            if (!match.Mode.HasValue) match.SelectMode(MatchMode.Demo);
            var phase = typeof(QuidditchMatch).GetNestedType("Phase", BindingFlags.NonPublic);
            typeof(QuidditchMatch).GetMethod("SetPhase", BindingFlags.Instance | BindingFlags.NonPublic)
                .Invoke(match, new[] { Enum.Parse(phase, "Countdown") });
            typeof(QuidditchMatch).GetMethod("StartPlay", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(match, null);
            await Task.Delay(12000);
            if (!EditorApplication.isPlaying || match == null) return;
            if (!match.IsLive || match.Players.Any(p => !float.IsFinite(p.BodyPoint.x) || !float.IsFinite(p.BodyPoint.y) || !float.IsFinite(p.BodyPoint.z)))
                throw new Exception("Match stopped or player position invalid");
            typeof(QuidditchMatch).GetMethod("Finish", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(match, null);
            if (match.IsLive || match.Quaffle.State != Quaffle.QuaffleState.Waiting)
                throw new Exception("Match did not finish cleanly");
            Debug.Log("[Baseline] PASS: 14 players, live bot simulation, match finish and ball cleanup.");
        }
        catch (Exception e) { Debug.LogException(e); }
    }
}
#endif
