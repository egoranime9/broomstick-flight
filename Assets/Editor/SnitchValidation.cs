#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.XR.Interaction.Toolkit;
using UnityEngine.XR.Interaction.Toolkit.Interactables;
using UnityEngine.XR.Interaction.Toolkit.Interactors;
using Unity.XR.CoreUtils;

/// <summary>Настоящие XRI-захваты и автономная погоня; изменения фикстур не сохраняются в сцену.</summary>
public static class SnitchValidation
{
    const BindingFlags Private = BindingFlags.NonPublic | BindingFlags.Instance;
    static bool _running;
    static void Check(bool ok, string text) { if (!ok) throw new Exception("[Snitch] " + text); }
    static void Set(object o, string field, object value) => o.GetType().GetField(field, Private).SetValue(o, value);
    static void Call(object o, string name) => o.GetType().GetMethod(name, Private).Invoke(o, null);
    static void Phase(QuidditchMatch match, string name)
    {
        var type = typeof(QuidditchMatch).GetNestedType("Phase", BindingFlags.NonPublic);
        typeof(QuidditchMatch).GetMethod("SetPhase", Private).Invoke(match, new[] { Enum.Parse(type, name) });
    }
    static async Task<QuidditchMatch> Fresh()
    {
        var setup = UnityEngine.Object.FindAnyObjectByType<VRSetupMenu>();
        if (VRSetupMenu.IsOpen && setup != null) setup.Complete();
        Time.timeScale = 1f;
        var load = SceneManager.LoadSceneAsync("Level5");
        while (!load.isDone) await Task.Delay(50);
        await Task.Delay(400);
        Check(EditorApplication.isPlaying, "Play mode stopped");
        await MatchValidationHands.Ready(UnityEngine.Object.FindAnyObjectByType<XROrigin>());
        var match = QuidditchMatch.Instance;
        Check(match != null && match.Players.Count == 14 && match.Snitch != null, "Match initialization");
        return match;
    }
    static void Begin(QuidditchMatch match, MatchMode mode)
    {
        Check(match.SelectMode(mode), "Mode selection");
        Phase(match, "Countdown"); Call(match, "StartPlay");
        Check(match.IsLive && match.Snitch.IsFlying, "Snitch not released at start");
    }
    static void Roster(QuidditchMatch match)
    {
        foreach (QTeam team in new[] { QTeam.Red, QTeam.Green })
        foreach (QRole role in Enum.GetValues(typeof(QRole)))
        {
            int expected = role == QRole.Chaser ? 3 : role == QRole.Beater ? 2 : 1;
            Check(match.Players.Count(p => p.Team == team && p.Role == role) == expected, "Roster imbalance " + team + " " + role);
        }
    }
    static void Isolate(QuidditchMatch match)
    {
        foreach (var ai in UnityEngine.Object.FindObjectsByType<QuidditchBot>(FindObjectsSortMode.None)) ai.enabled = false;
        foreach (var b in match.Bludgers) b.Park(match.FieldCenter);
        var broom = UnityEngine.Object.FindAnyObjectByType<BroomController>(); broom.enabled = false;
    }
    [MenuItem("Broom/Snitch/Validate Rules And Hands (Play Mode)")]
    public static async void Run()
    {
        if (_running || !EditorApplication.isPlaying) return;
        _running = true;
        try
        {
            var m = await Fresh(); Roster(m);
            Check(!m.Snitch.Released && !m.Snitch.CanHumanCatch(m.Human.BodyPoint), "Catch before release");
            Check(!m.SelectHumanRole((QRole)100), "Invalid role opened");
            Check(m.SelectHumanRole(QRole.Seeker), "Seeker selection"); Roster(m);
            Check(m.SelectHumanRole(QRole.Chaser), "Return to chaser"); Roster(m);
            Check(m.SelectHumanRole(QRole.Seeker), "Select seeker twice"); Roster(m);
            Begin(m, MatchMode.Demo);
            Check(!m.SelectHumanRole(QRole.Chaser), "Role changed after selection");
            Isolate(m);
            Vector3 before = m.Snitch.transform.position;
            await Task.Delay(600);
            Check(Vector3.Distance(before, m.Snitch.transform.position) > 0.1f, "Snitch does not fly");
            Set(m.Snitch, "_flightTime", 11f);
            Check(m.Snitch.IsSlow && Mathf.Approximately(m.Snitch.TargetSpeed, 5.5f), "No repeating slow interval");
            float speed = m.Snitch.TargetSpeed;
            Set(m, "_clock", 410f);
            Check(m.Snitch.TargetSpeed == speed, "End-of-demo changes snitch speed");
            Set(m.Snitch, "_flightTime", 1f);
            Check(Mathf.Approximately(m.Snitch.TargetSpeed, 18f), "Fast interval missing");
            Set(m, "_clock", 0f);
            Time.timeScale = 0f;
            before = m.Snitch.transform.position; float flightTime = m.Snitch.FlightTime;
            await Task.Delay(350);
            Check(before == m.Snitch.transform.position && m.Snitch.FlightTime == flightTime, "Pause advances snitch");
            Check(!m.Snitch.CanHumanCatch(before), "Paused catch accepted");
            Time.timeScale = 1f;
            Debug.Log("[Snitch] PASS: 3/2/1/1 roster through role swaps, selection lock, release, movement, repeating speed cycle, demo time independence and pause.");

            for (int index = 0; index < 2; index++)
            {
                m = await Fresh(); m.SelectHumanRole(QRole.Seeker);
                Begin(m, index == 0 ? MatchMode.Canonical : MatchMode.Demo); Isolate(m);
                m.Snitch.enabled = false; // геометрическая фикстура, настоящие события XRI остаются включены
                var rig = UnityEngine.Object.FindAnyObjectByType<XROrigin>();
                var hands = MatchValidationHands.Active(rig);
                Check(hands.Length >= 2, "Missing real XRI hands");
                var hand = hands[index];
                var interactable = m.Snitch.GetComponent<XRSimpleInteractable>();
                m.Snitch.transform.position = hand.transform.position + Vector3.forward * 3f;
                Check(!m.Snitch.CanHumanCatch(hand.transform.position) && !m.Snitch.Process(hand, interactable), "Remote ray catch accepted");
                m.Snitch.transform.position = hand.transform.position;
                Check(m.Snitch.Process(hand, interactable), "Near hand rejected");
                Set(m.Human, "_stunnedUntil", Time.time + 2f);
                Check(!m.Snitch.Process(hand, interactable), "Stunned human catches");
                Set(m.Human, "_stunnedUntil", -1f);
                Check(!m.TryCatchSnitch(m.Human), "Human bypassed XRI hand validation");
                var scores = (int[])typeof(QuidditchMatch).GetField("_score", Private).GetValue(m);
                scores[0] = 0; scores[1] = index == 0 ? 200 : 0;
                var manager = UnityEngine.Object.FindAnyObjectByType<XRInteractionManager>();
                manager.SelectEnter((IXRSelectInteractor)hand, (IXRSelectInteractable)interactable);
                Check(m.IsFinished && m.Snitch.Catcher == m.Human && m.RedScore == 150, "XRI hand catch failed");
                Check(m.GreenScore == (index == 0 ? 200 : 0) && m.Elapsed < 420f, "Catch changed opponent score or failed to end early");
                Check(!m.TryCatchSnitch(m.Human) && m.RedScore == 150 && !m.Snitch.IsFlying, "Duplicate award/flight after finish");
            }
            Debug.Log("[Snitch] PASS: both real XRI hands, nearby grip only, remote and stunned rejection, +150 once, early demo finish and losing canonical catch.");

            foreach (string phase in new[] { "Playing", "AfterGoal", "PenaltySetup" })
            {
                m = await Fresh(); Begin(m, MatchMode.Canonical); Isolate(m);
                var seeker = m.Players.First(p => p.Team == QTeam.Green && p.Role == QRole.Seeker);
                var ai = seeker.GetComponent<QuidditchBot>(); ai.enabled = true;
                Check(!m.TryCatchSnitch(seeker), "Remote bot catch accepted");
                var chaser = m.Players.First(p => p.Role == QRole.Chaser && !p.IsHuman);
                m.Snitch.transform.position = chaser.GetComponent<QuidditchBot>().HandPoint;
                Check(!m.TryCatchSnitch(chaser), "Non-seeker caught");
                m.Snitch.transform.position = ai.HandPoint;
                Set(seeker, "_stunnedUntil", Time.time + 2f);
                Check(!m.TryCatchSnitch(seeker), "Stunned bot caught");
                Set(seeker, "_stunnedUntil", -1f);
                Phase(m, phase);
                Check(m.TryCatchSnitch(seeker) && m.IsFinished && m.GreenScore == 150, "Physical bot catch failed in " + phase);
                Check(!m.TryCatchSnitch(seeker) && m.GreenScore == 150, "Duplicate bot award");
            }
            m = await Fresh();
            Check(m.Human.Role == QRole.Chaser && !m.Snitch.Released && !m.Mode.HasValue, "Reload retained temporary role or active snitch");
            Debug.Log("[Snitch] PASS ALL: bot reach/role/stun guards, catch during restart/penalty, clean replay and hand scenarios.");
        }
        catch (Exception e) { Debug.LogException(e); }
        finally { Time.timeScale = 1f; if (EditorApplication.isPlaying) await Fresh(); _running = false; }
    }
    [Serializable] public class Row { public int seed, red, green; public string catcher, mode; public float seconds; public bool finished; }
    [Serializable] public class Report { public Row[] matches; }
    [MenuItem("Broom/Snitch/Simulate Pursuits (Play Mode)")]
    public static async void Pursuit()
    {
        if (_running || !EditorApplication.isPlaying) return;
        _running = true;
        var random = UnityEngine.Random.state;
        var results = new List<Row>();
        try
        {
            for (int i = 0; i < 3; i++)
            {
                int seed = new[] { 11, 29, 47 }[i];
                UnityEngine.Random.InitState(seed);
                var m = await Fresh();
                var mode = i == 1 ? MatchMode.Canonical : MatchMode.Demo;
                if (i != 0)
                {
                    QTeam disabled = i == 1 ? QTeam.Green : QTeam.Red;
                    m.Players.First(p => p.Team == disabled && p.Role == QRole.Seeker).GetComponent<QuidditchBot>().enabled = false;
                }
                Begin(m, mode);
                Time.timeScale = 6f;
                var deadline = DateTime.UtcNow.AddSeconds(150);
                int progress = 60;
                while (!m.IsFinished && m.Elapsed < 600f)
                {
                    Check(EditorApplication.isPlaying && DateTime.UtcNow < deadline, "Pursuit timed out");
                    Check(m.Players.All(p => QuidditchGoalRules.Finite(p.BodyPoint)) && QuidditchGoalRules.Finite(m.Snitch.transform.position), "Invalid positions");
                    if (m.Elapsed > progress)
                    {
                        var seekers = m.Players.Where(p => p.Role == QRole.Seeker).Select(p => p.Team + ":" + Vector3.Distance(p.GetComponent<QuidditchBot>().HandPoint, m.Snitch.transform.position).ToString("F1"));
                        Debug.Log("[Snitch] Pursuit " + seed + ", " + m.Elapsed.ToString("F0") + "s, distances " + string.Join(", ", seekers)); progress += 60;
                    }
                    await Task.Delay(50);
                }
                Time.timeScale = 1f;
                var row = new Row { seed = seed, mode = mode.ToString(), red = m.RedScore, green = m.GreenScore,
                    catcher = m.Snitch.Catcher != null ? m.Snitch.Catcher.Team.ToString() : "none", seconds = m.Elapsed, finished = m.IsFinished };
                results.Add(row);
                File.WriteAllText("/Users/egor/Documents/ChatGPT/курсовая за 3 сем/stage6/pursuits.json", JsonUtility.ToJson(new Report { matches = results.ToArray() }, true));
                Check(m.IsFinished && m.Snitch.Catcher != null, "No autonomous physical catch for seed " + seed);
                Check(i == 0 || m.Snitch.Catcher.Team == (i == 1 ? QTeam.Red : QTeam.Green), "Wrong active seeker");
                Debug.Log($"[Snitch] RESULT seed {seed}, {mode}: {row.seconds:F1}s, {row.red}:{row.green}, catcher {row.catcher}");
            }
            Debug.Log("[Snitch] PASS PURSUITS: competitive seekers and autonomous catches by each team; no injected positions, catches or score.");
        }
        catch (Exception e) { Debug.LogException(e); }
        finally { Time.timeScale = 1f; UnityEngine.Random.state = random; if (EditorApplication.isPlaying) await Fresh(); _running = false; }
    }
}
#endif
