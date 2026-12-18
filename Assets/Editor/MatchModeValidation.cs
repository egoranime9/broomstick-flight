#if UNITY_EDITOR
using System;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>Проверяет реальные переходы матча, ускоряя только границы таймера.</summary>
public static class MatchModeValidation
{
    const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
    static bool _running;
    static void Check(bool ok, string message) { if (!ok) throw new Exception("[Match Modes] " + message); }
    static void Call(QuidditchMatch match, string method) => typeof(QuidditchMatch).GetMethod(method, Private).Invoke(match, null);
    static void Clock(QuidditchMatch match, float time) => typeof(QuidditchMatch).GetField("_clock", Private).SetValue(match, time);
    static void Begin(QuidditchMatch match)
    {
        var phase = typeof(QuidditchMatch).GetNestedType("Phase", BindingFlags.NonPublic);
        typeof(QuidditchMatch).GetMethod("SetPhase", Private).Invoke(match, new[] { Enum.Parse(phase, "Countdown") });
        Call(match, "StartPlay");
        Check(match.IsLive, "Did not start after selection and countdown");
    }
    static bool CatchAt(QuidditchMatch match, QuidditchPlayer seeker)
    {
        // Фикстура проверки правил: реальный снитч находится в досягаемости руки.
        match.Snitch.transform.position = seeker.GetComponent<QuidditchBot>().HandPoint;
        return match.TryCatchSnitch(seeker);
    }
    static async Task<QuidditchMatch> Fresh()
    {
        Time.timeScale = 1f;
        var load = SceneManager.LoadSceneAsync("Level5");
        while (!load.isDone) await Task.Delay(50);
        await Task.Delay(300);
        if (!EditorApplication.isPlaying) throw new Exception("Play mode stopped");
        var match = UnityEngine.Object.FindAnyObjectByType<QuidditchMatch>();
        Check(match != null && match.Players.Count == 14, "Scene initialization failed");
        return match;
    }

    [MenuItem("Broom/Validate Match Modes (Play Mode)")]
    public static async void Run()
    {
        if (_running || !EditorApplication.isPlaying) { Debug.LogWarning("[Match Modes] Enter Play Mode first."); return; }
        _running = true;
        try
        {
            var demo = await Fresh();
            Call(demo, "StartPlay");
            Check(!demo.IsLive && !demo.Mode.HasValue && demo.Elapsed == 0f, "Match started before selection");
            Check(demo.SelectMode(MatchMode.Demo), "Demo selection rejected");
            Check(!demo.SelectMode(MatchMode.Canonical), "Changed rules during match");
            Begin(demo);
            Time.timeScale = 0f;
            float pausedClock = demo.Elapsed;
            await Task.Delay(300);
            Check(demo.Elapsed == pausedClock && demo.IsLive, "Pause advanced match clock");
            Time.timeScale = 1f;
            Clock(demo, 419.9f);
            await Task.Delay(450);
            Check(demo.IsFinished && demo.Elapsed == 420f && demo.Quaffle.State == Quaffle.QuaffleState.Waiting,
                "Demo did not finish at 420 seconds and park the ball");
            Check(new MatchRules(MatchMode.Demo).DisplayTime(420f) == 0f, "Demo countdown did not reach zero");
            Debug.Log("[Match Modes] PASS: selection gate, immutable mode, pause and 7-minute deadline.");

            var canon = await Fresh();
            canon.SelectMode(MatchMode.Canonical);
            Begin(canon);
            Clock(canon, 3600f);
            await Task.Delay(250);
            Check(canon.IsLive && canon.Elapsed > 3600f, "Canonical match stopped on time limit");
            Check(!canon.TryCatchSnitch(canon.Players.First(p => p.Role != QRole.Seeker)), "Non-seeker caught snitch");
            var seeker = canon.Players.First(p => p.Role == QRole.Seeker && p.Team == QTeam.Red);
            var scores = (int[])typeof(QuidditchMatch).GetField("_score", Private).GetValue(canon);
            scores[0] = 0; scores[1] = 200;
            Check(CatchAt(canon, seeker), "Seeker catch rejected");
            Check(canon.IsFinished && canon.RedScore == 150 && canon.GreenScore == 200, "Catch did not add 150 and preserve losing score");
            Check(!CatchAt(canon, seeker) && canon.RedScore == 150, "Duplicate catch awarded points");
            Debug.Log("[Match Modes] PASS: canonical unlimited time, seeker-only +150, losing catch and duplicate protection.");

            demo = await Fresh();
            demo.SelectMode(MatchMode.Demo);
            Begin(demo);
            Check(!demo.EndByAgreement(), "Demo accepted canonical agreement end");
            seeker = demo.Players.First(p => p.Role == QRole.Seeker);
            Check(CatchAt(demo, seeker) && demo.IsFinished && demo.Elapsed < 420f, "Demo catch did not finish early");
            canon = await Fresh();
            canon.SelectMode(MatchMode.Canonical);
            Begin(canon);
            Check(canon.EndByAgreement() && canon.IsFinished, "Canonical agreement end failed");
            await Fresh();
            Debug.Log("[Match Modes] PASS ALL: demo early catch, canonical agreement, reload asks for mode again. Boundary time injected; real gameplay state used.");
        }
        catch (Exception e) { Debug.LogException(e); }
        finally { Time.timeScale = 1f; _running = false; }
    }
}
#endif
