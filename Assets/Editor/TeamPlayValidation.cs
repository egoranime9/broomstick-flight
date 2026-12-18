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

public static class TeamPlayValidation
{
    const string Reports = "/Users/egor/Documents/ChatGPT/курсовая за 3 сем/stage5";
    const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
    static bool _running;
    [Serializable] public class Result
    {
        public int seed, red, green, passes, shots, catches, turnovers, invalidPositions;
        public float elapsed, maxInactiveSeconds, maxInactiveAt;
        public string maxInactiveContext;
        public int stagnantRecoveries, stuckEscapes;
        public bool finished;
    }
    [Serializable] public class Results { public string label; public Result[] matches; }
    static void Check(bool ok, string text) { if (!ok) throw new Exception("[Team Play] " + text); }
    static void Call(object obj, string method, params object[] args) => obj.GetType().GetMethod(method, Private).Invoke(obj, args);

    [MenuItem("Broom/Team AI/Baseline Match (Play Mode)")]
    public static void Baseline() => Run("baseline", new[] { 11 });
    [MenuItem("Broom/Team AI/Simulate Three Matches (Play Mode)")]
    public static void Series() => Run("team-ai", new[] { 11, 29, 47 });

    static object Invoke(object obj, string name, params object[] args) => obj.GetType().GetMethod(name, Private).Invoke(obj, args);
    static void Put(object obj, string field, object value) => obj.GetType().GetField(field, Private).SetValue(obj, value);
    static T Get<T>(object obj, string field) => (T)obj.GetType().GetField(field, Private).GetValue(obj);

    [MenuItem("Broom/Team AI/Validate Assignments (Play Mode)")]
    public static async void Assignments()
    {
        if (_running || !EditorApplication.isPlaying) return;
        _running = true;
        try
        {
            var setup = UnityEngine.Object.FindAnyObjectByType<VRSetupMenu>();
            if (VRSetupMenu.IsOpen && setup != null) setup.Complete();
            Time.timeScale = 1f;
            var load = SceneManager.LoadSceneAsync("Level5");
            while (!load.isDone) await Task.Delay(50);
            await Task.Delay(1300);
            var m = UnityEngine.Object.FindAnyObjectByType<QuidditchMatch>();
            m.SelectMode(MatchMode.Demo);
            var phase = typeof(QuidditchMatch).GetNestedType("Phase", BindingFlags.NonPublic);
            Call(m, "SetPhase", Enum.Parse(phase, "Countdown")); Call(m, "StartPlay");
            m.enabled = false;
            foreach (var b in m.Bludgers) b.Park(m.FieldCenter);
            var ball = m.Quaffle; var tactics = m.Tactics;
            ball.Throw(m.FieldCenter + Vector3.up * 13f, Vector3.zero, null, null);
            tactics.RefreshPlans();
            foreach (QTeam team in new[] { QTeam.Red, QTeam.Green })
            {
                var retriever = tactics.Retriever(team);
                Check(retriever != null && retriever.Team == team && retriever.Role == QRole.Chaser && !retriever.IsHuman,
                    "Retriever must be an available chaser");
                int pursuing = 0;
                foreach (var p in m.Players.Where(p => !p.IsHuman && p.Team == team && p.Role == QRole.Chaser))
                {
                    var ai = p.GetComponent<QuidditchBot>();
                    Call(ai, "ThinkChaser", m);
                    if (Vector3.Distance(Get<Vector3>(ai, "_target"), ball.transform.position) < 4f) pursuing++;
                }
                Check(pursuing == 1, "Multiple chasers chase the free ball");
                retriever.Hit(Vector3.zero, 1f);
                tactics.RefreshPlans();
                Check(tactics.Retriever(team) != retriever, "Stunned retriever was not replaced");
                Put(retriever, "_stunnedUntil", -1f);
            }
            Debug.Log("[Team Play] PASS: exactly one retriever per team; immediate replacement of stunned retriever.");

            var reds = m.Players.Where(p => !p.IsHuman && p.Team == QTeam.Red && p.Role == QRole.Chaser).ToArray();
            var carrier = reds[0]; var receiver = reds[1];
            var direction = m.AttackDirection(QTeam.Red);
            carrier.transform.position = m.HoopCenter(QTeam.Green) - direction * 10f - Vector3.up * 0.55f;
            ball.Carry(carrier);
            var supports = m.Players.Where(p => p.Team == QTeam.Red && p.Role == QRole.Chaser && p != carrier).ToArray();
            var first = tactics.SupportPosition(supports[0], false);
            var second = tactics.SupportPosition(supports[1], false);
            Check(Vector3.Distance(first, second) > 5f, "Support lanes overlap");
            foreach (var p in supports)
                Check(Vector3.Dot(m.HoopCenter(QTeam.Green) - tactics.SupportPosition(p, false), direction) >= 25.9f,
                    "Second attacking chaser enters scoring zone");
            carrier.transform.position = m.FieldCenter + Vector3.up * 12.45f;
            receiver.transform.position = carrier.transform.position + direction * 20f;
            foreach (var enemy in m.Players.Where(p => p.Team == QTeam.Green))
                enemy.transform.position = m.FieldCenter + new Vector3(0f, 13f, 28f);
            var blocker = m.Players.First(p => p.Team == QTeam.Green && p.Role == QRole.Chaser);
            blocker.transform.position = carrier.transform.position + direction * 10f;
            Check(tactics.PassSafety(carrier, receiver) < 2.8f, "Intercepted pass line considered safe");
            Check(Invoke(carrier.GetComponent<QuidditchBot>(), "BestPassTarget", m, direction) == null, "Bot selected blocked pass");
            blocker.transform.position += Vector3.forward * 25f;
            Check(Invoke(carrier.GetComponent<QuidditchBot>(), "BestPassTarget", m, direction) == receiver, "Open forward pass rejected");
            for (int i = 0; i < QuidditchTeamCoordinator.PassesBeforeShot; i++)
            {
                ball.Throw(m.FieldCenter + Vector3.up * 13f, direction * 15f, carrier, receiver);
                ball.Carry(receiver);
                var swap = carrier; carrier = receiver; receiver = swap;
            }
            Check(tactics.NeedShot(QTeam.Red), "Endless pass chain not limited");
            var hoop = m.HoopsOf(QTeam.Green).First();
            carrier.transform.position = hoop.transform.position - direction * 24f - Vector3.up * 0.85f;
            Put(carrier.GetComponent<QuidditchBot>(), "_holdSince", Time.time - 1f);
            Call(carrier.GetComponent<QuidditchBot>(), "ThinkChaser", m);
            Check(ball.ThrownBy == carrier && ball.PassTarget == null && ball.State == Quaffle.QuaffleState.Free,
                "Long pass chain did not lead to shot: now=" + Time.time + ", holder=" + ball.Holder + ", thrower=" + ball.ThrownBy + ", state=" + ball.State);
            Debug.Log("[Team Play] PASS: distinct support lanes, one attacking chaser in scoring area, blocked/open pass choice and pass-chain shot.");

            var keeper = m.KeeperOf(QTeam.Green);
            var keeperAI = keeper.GetComponent<QuidditchBot>();
            ball.Throw(keeperAI.HandPoint + m.AttackDirection(keeper.Team) * 0.5f,
                -m.AttackDirection(keeper.Team) * 18f, carrier, null);
            Call(keeperAI, "Act", m);
            Check(ball.Holder == null && ball.ThrownBy == carrier, "Keeper reacted without delay");
            Put(keeperAI, "_keeperReadyAt", Time.time - 1f);
            Call(keeperAI, "Act", m);
            Check(ball.Holder == keeper || ball.ThrownBy == keeper, "Keeper did not react after its delay");
            var beaters = m.Players.Where(p => p.Team == QTeam.Red && p.Role == QRole.Beater).ToArray();
            for (int i = 0; i < 2; i++) m.Bludgers[i].Release(beaters[i].BodyPoint + Vector3.up * 2f, Vector3.zero);
            tactics.RefreshPlans();
            Check(tactics.BludgerFor(beaters[0]) != null && tactics.BludgerFor(beaters[1]) != null
                && tactics.BludgerFor(beaters[0]) != tactics.BludgerFor(beaters[1]), "Beaters received same bludger");
            Debug.Log("[Team Play] PASS: keeper reaction delay and separate beater assignments.");

            ball.Throw(m.FieldCenter + Vector3.up * 40f, Vector3.zero, null, null);
            Call(tactics, "Update");
            Put(tactics, "_freeMovedAt", Time.time - 11f);
            int score = m.RedScore + m.GreenScore;
            Call(tactics, "Update");
            Check(tactics.Recoveries == 1 && ball.State == Quaffle.QuaffleState.Waiting && m.RedScore + m.GreenScore == score,
                "Stalled free-ball recovery changed score or failed");
            Call(m, "SetPhase", Enum.Parse(phase, "Playing"));
            ball.Throw(m.FieldCenter + Vector3.up * 13f, Vector3.zero, null, null); ball.Carry(carrier);
            Put(tactics, "_freeMovedAt", Time.time - 30f); Call(tactics, "Update");
            Check(ball.Holder == carrier && tactics.Recoveries == 1, "Recovery took a controlled ball");
            var aiCarrier = carrier.GetComponent<QuidditchBot>();
            Vector3 position = carrier.transform.position;
            Put(aiCarrier, "_progressAnchor", position); Put(aiCarrier, "_progressAt", Time.time - 2f);
            Put(aiCarrier, "_target", position + direction * 20f);
            int escapes = tactics.Escapes; Call(aiCarrier, "RecoverMovement", m);
            Check(tactics.Escapes == escapes + 1 && carrier.transform.position == position,
                "Stuck recovery failed or teleported player");
            Debug.Log("[Team Play] PASS ASSIGNMENTS: stalled recovery preserves score and held balls; escape changes route without teleporting.");
        }
        catch (Exception error) { Debug.LogException(error); }
        finally
        {
            Time.timeScale = 1f;
            if (EditorApplication.isPlaying)
            {
                var load = SceneManager.LoadSceneAsync("Level5");
                while (!load.isDone) await Task.Delay(50);
            }
            _running = false;
        }
    }

    static async void Run(string label, int[] seeds)
    {
        if (_running || !EditorApplication.isPlaying) { Debug.LogWarning("[Team Play] Enter Play Mode first."); return; }
        _running = true;
        var oldRandom = UnityEngine.Random.state;
        float oldTime = Time.timeScale;
        var results = new List<Result>();
        try
        {
            var setup = UnityEngine.Object.FindAnyObjectByType<VRSetupMenu>();
            if (VRSetupMenu.IsOpen && setup != null) setup.Complete();
            foreach (int seed in seeds)
            {
                Time.timeScale = 1f;
                UnityEngine.Random.InitState(seed);
                var load = SceneManager.LoadSceneAsync("Level5");
                while (!load.isDone) await Task.Delay(50);
                await Task.Delay(300);
                var match = UnityEngine.Object.FindAnyObjectByType<QuidditchMatch>();
                Check(match != null && match.Players.Count == 14, "Expected a full roster");
                var broom = UnityEngine.Object.FindAnyObjectByType<BroomController>();
                broom.enabled = false;
                var body = match.Human.GetComponent<CharacterController>();
                if (body != null) body.enabled = false;
                // Только испытательный автопилот: в сохранённой сцене игрок остаётся человеком.
                var pilot = match.Human;
                pilot.SetupBot(pilot.Team, pilot.Role, match.FieldCenter + new Vector3(-15f, 10f, 0f));
                pilot.transform.position = pilot.Home;
                var ai = pilot.gameObject.AddComponent<QuidditchBot>();
                ai.Skill = 0.6f;
                match.SelectMode(MatchMode.Demo);
                var phase = typeof(QuidditchMatch).GetNestedType("Phase", BindingFlags.NonPublic);
                Call(match, "SetPhase", Enum.Parse(phase, "Countdown"));
                Call(match, "StartPlay");
                var row = new Result { seed = seed };
                var ball = match.Quaffle;
                QTeam? lastTeam = null;
                float lastAction = match.Elapsed;
                Action<QuidditchPlayer, QuidditchPlayer> thrown = (by, to) =>
                {
                    if (by == null) return;
                    if (to != null) row.passes++;
                    else if (by.Role == QRole.Chaser)
                    {
                        Vector3 toward = match.HoopCenter(by.Team == QTeam.Red ? QTeam.Green : QTeam.Red) - ball.transform.position;
                        if (Vector3.Angle(ball.Velocity, toward) < 40f) row.shots++;
                    }
                    lastAction = match.Elapsed;
                };
                Action<QuidditchPlayer> controlled = by =>
                {
                    if (by == null) return;
                    row.catches++;
                    if (lastTeam.HasValue && lastTeam != by.Team) row.turnovers++;
                    lastTeam = by.Team;
                    lastAction = match.Elapsed;
                };
                ball.Thrown += thrown;
                ball.Controlled += controlled;
                int goals = 0;
                int nextReport = 60;
                Time.timeScale = 6f;
                var deadline = DateTime.UtcNow.AddMinutes(7);
                while (match != null && !match.IsFinished)
                {
                    if (!EditorApplication.isPlaying) throw new Exception("Play mode stopped");
                    Check(DateTime.UtcNow < deadline, "Simulation exceeded wall time limit");
                    foreach (var p in match.Players)
                        if (p == null || !QuidditchGoalRules.Finite(p.BodyPoint)) row.invalidPositions++;
                    int score = match.RedScore + match.GreenScore;
                    if (score != goals) { goals = score; lastAction = match.Elapsed; lastTeam = null; }
                    float inactive = match.Elapsed - lastAction;
                    if (inactive > row.maxInactiveSeconds)
                    {
                        row.maxInactiveSeconds = inactive;
                        row.maxInactiveAt = match.Elapsed;
                        row.maxInactiveContext = match.GetType().GetField("_phase", Private).GetValue(match)
                            + " / " + ball.State + " / " + (ball.Holder != null ? ball.Holder.name : "no holder");
                    }
                    if (match.Elapsed >= nextReport)
                    {
                        Debug.Log($"[Team Play] {label}, seed {seed}: {match.Elapsed:F0}s, score {match.RedScore}:{match.GreenScore}, shots {row.shots}, passes {row.passes}, catches {row.catches}");
                        nextReport += 60;
                    }
                    await Task.Delay(50);
                }
                Time.timeScale = 1f;
                Check(match != null, "Scene disappeared");
                row.red = match.RedScore; row.green = match.GreenScore; row.elapsed = match.Elapsed; row.finished = match.IsFinished;
                var tactics = match.GetComponent("QuidditchTeamCoordinator");
                if (tactics != null)
                {
                    row.stagnantRecoveries = (int)tactics.GetType().GetProperty("Recoveries").GetValue(tactics);
                    row.stuckEscapes = (int)tactics.GetType().GetProperty("Escapes").GetValue(tactics);
                }
                ball.Thrown -= thrown; ball.Controlled -= controlled;
                results.Add(row);
                Directory.CreateDirectory(Reports);
                File.WriteAllText(Path.Combine(Reports, label + ".json"), JsonUtility.ToJson(new Results { label = label, matches = results.ToArray() }, true));
                Check(row.finished && (Mathf.Abs(row.elapsed - 420f) < 0.01f || (match.Snitch.Catcher != null && row.elapsed < 420f))
                    && row.invalidPositions == 0, "Match did not finish by deadline or physical snitch catch");
                Debug.Log($"[Team Play] RESULT {label}, seed {seed}: {row.red}:{row.green}, shots={row.shots}, passes={row.passes}, catches={row.catches}, turnovers={row.turnovers}, maxIdle={row.maxInactiveSeconds:F1}s");
            }
            Debug.Log("[Team Play] PASS SERIES: " + label + ", " + results.Count + " full matches.");
        }
        catch (Exception error) { Debug.LogException(error); }
        finally
        {
            Time.timeScale = oldTime > 0f ? oldTime : 1f;
            UnityEngine.Random.state = oldRandom;
            if (EditorApplication.isPlaying)
            {
                Time.timeScale = 1f;
                var load = SceneManager.LoadSceneAsync("Level5");
                while (!load.isDone) await Task.Delay(50);
            }
            _running = false;
        }
    }
}
#endif
