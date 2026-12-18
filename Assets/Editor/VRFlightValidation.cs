#if UNITY_EDITOR
using System;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using UnityEditor;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.XR.Interaction.Toolkit.Inputs.Simulation;
using Unity.XR.CoreUtils;
using UnityEngine.SceneManagement;

public static class VRFlightValidation
{
    const BindingFlags Flags = BindingFlags.Instance | BindingFlags.NonPublic;
    static bool _running;
    static void Button(UnityEngine.InputSystem.Controls.ButtonControl button, float value)
    {
        using (StateEvent.From(button.device, out var eventPtr))
        {
            button.WriteValueIntoEvent(value, eventPtr);
            InputState.Change(button.device, eventPtr);
        }
    }
    static void QueueButton(UnityEngine.InputSystem.Controls.ButtonControl button, float value)
    {
        using (StateEvent.From(button.device, out var eventPtr))
        {
            button.WriteValueIntoEvent(value, eventPtr);
            InputSystem.QueueEvent(eventPtr);
        }
    }
    static T Get<T>(object o, string name) => (T)o.GetType().GetField(name, Flags).GetValue(o);
    static void Put(object o, string name, object value) => o.GetType().GetField(name, Flags).SetValue(o, value);
    static object Call(object o, string name, params object[] values) => o.GetType().GetMethod(name, Flags).Invoke(o, values);
    static void Check(bool ok, string message) { if (!ok) throw new Exception("[VR Flight] " + message); }
    static void Tick(BroomController broom, float dt = 0.1f) => Call(broom, "UpdateFlying", dt);
    static bool BoundTo(InputAction action, string side) => action != null && action.controls.Count > 0
        && action.controls.All(c => c.device.usages.Any(u => u.ToString() == side + "Hand"));

    static async Task Load(string scene)
    {
        var load = SceneManager.LoadSceneAsync(scene);
        while (!load.isDone) await Task.Delay(50);
        await Task.Delay(300);
    }

    [MenuItem("Broom/Validate VR Menu Transitions (Play Mode)")]
    public static async void MenuTransitions()
    {
        if (!EditorApplication.isPlaying || _running) return;
        _running = true;
        try
        {
            var initial = UnityEngine.Object.FindAnyObjectByType<VRSetupMenu>();
            if (VRSetupMenu.IsOpen) initial.Complete();
            await Load("Level5");
            var match = UnityEngine.Object.FindAnyObjectByType<QuidditchMatch>();
            var setup = UnityEngine.Object.FindAnyObjectByType<VRSetupMenu>();
            var hat = UnityEngine.Object.FindAnyObjectByType<HatMenu>();
            Call(hat, "SpawnCard", true);
            setup.Open();
            QueueButton(Keyboard.current.enterKey, 1f);
            await Task.Delay(100);
            setup.Complete();
            await Task.Delay(700);
            Check(!match.Mode.HasValue, "Saving settings also selected match mode");
            Check(!hat.GetComponentsInChildren<Canvas>(true).Any(c => c.name.StartsWith("MenuCard_")), "Old hat card survived settings transition");
            QueueButton(Keyboard.current.enterKey, 0f);
            await Task.Delay(100);
            QueueButton(Keyboard.current.enterKey, 1f);
            await Task.Delay(300);
            Check(match.Mode == MatchMode.Canonical, "New confirmation after release did not select mode");
            Debug.Log("[VR Flight] PASS: settings confirmation cannot select match mode; fresh press works; old hat card removed.");
        }
        catch (Exception e) { Debug.LogException(e); }
        finally
        {
            if (Keyboard.current != null) QueueButton(Keyboard.current.enterKey, 0f);
            if (EditorApplication.isPlaying) await Load("Level5");
            _running = false;
        }
    }

    [MenuItem("Broom/Validate VR Flight (Play Mode)")]
    public static async void Run()
    {
        if (_running || !EditorApplication.isPlaying) { Debug.LogWarning("[VR Flight] Enter Play Mode first."); return; }
        _running = true;
        var oldHand = VRPreferences.Hand;
        var oldSteering = VRPreferences.Steering;
        float oldSeat = VRPreferences.SeatOffset;
        var oldTime = Time.timeScale;
        var broom = UnityEngine.Object.FindAnyObjectByType<BroomController>();
        var rig = UnityEngine.Object.FindAnyObjectByType<XROrigin>();
        var setup = UnityEngine.Object.FindAnyObjectByType<VRSetupMenu>();
        var simulator = UnityEngine.Object.FindObjectsByType<MonoBehaviour>(FindObjectsSortMode.None)
            .FirstOrDefault(b => b.GetType().Name == "XRInteractionSimulator");
        bool simulatorEnabled = simulator != null && simulator.enabled;
        Vector3 oldRig = rig != null ? rig.transform.position : Vector3.zero;
        Quaternion oldRot = rig != null ? rig.transform.rotation : Quaternion.identity;
        Quaternion oldHeadRot = rig != null ? rig.Camera.transform.localRotation : Quaternion.identity;
        try
        {
            Check(broom != null && rig != null && setup != null, "Missing broom, rig or settings");
            if (VRSetupMenu.IsOpen) setup.Complete();
            Time.timeScale = 0f;
            if (simulator != null) simulator.enabled = false;
            var devices = InputSystem.devices.OfType<XRSimulatedController>().ToArray();
            var left = devices.First(d => d.usages.Any(u => u.ToString() == "LeftHand"));
            var right = devices.First(d => d.usages.Any(u => u.ToString() == "RightHand"));
            void Neutral()
            {
                foreach (var d in new[] { left, right })
                {
                    InputState.Change(d.trigger, 0f); InputState.Change(d.grip, 0f);
                    InputState.Change(d.primary2DAxis, Vector2.zero);
                    Button(d.primaryButton, 0f); Button(d.secondaryButton, 0f);
                }
            }
            Neutral();
            var hat = UnityEngine.Object.FindAnyObjectByType<HatMenu>();
            foreach (var hand in new[] { DominantHand.Right, DominantHand.Left })
            {
                VRPreferences.Apply(hand, FlightSteering.HoldCourse);
                string main = hand == DominantHand.Right ? "Right" : "Left";
                string support = hand == DominantHand.Right ? "Left" : "Right";
                Check(BoundTo(Get<InputActionProperty>(broom, "throttleInput").action, main), "Throttle hand mapping");
                Check(BoundTo(Get<InputActionProperty>(broom, "brakeInput").action, support), "Brake hand mapping");
                Check(BoundTo(Get<InputActionProperty>(broom, "steerStick").action, main), "Steer hand mapping");
                Check(BoundTo(Get<InputAction>(broom, "_landAction"), main), "Land hand mapping");
                Check(BoundTo(Get<InputAction>(hat, "_hatGripAction"), support), "Hat grab mapping");
                Check(BoundTo(Get<InputAction>(hat, "_hatTriggerAction"), main), "Hat confirm mapping");
                Check(PlayerPrefs.GetInt(VRPreferences.HandKey, -1) == (int)hand, "Hand was not saved");
            }
            Debug.Log("[VR Flight] PASS: actual XR action controls mirrored for gas, brake, stick, landing and hat; preference saved.");

            Put(broom, "_state", BroomController.FlightState.OnFoot);
            float originalHead = rig.CameraInOriginSpaceHeight;
            var lHand = Get<Transform>(hat, "leftHand");
            float reachBefore = Vector3.Distance(lHand.position, rig.Camera.transform.position);
            Check(broom.CalibrateSeatedPose(), "Seated calibration failed");
            Check(Mathf.Abs(rig.CameraInOriginSpaceHeight - 1.25f) < 0.01f, "Seated eye height incorrect");
            Check(Mathf.Abs(Vector3.Distance(lHand.position, rig.Camera.transform.position) - reachBefore) < 0.001f, "Calibration moved hands independently from head");
            Check(broom.CalibrateSeatedPose() && Mathf.Abs(rig.CameraInOriginSpaceHeight - 1.25f) < 0.01f, "Calibration accumulates offset");
            Debug.Log("[VR Flight] PASS: seated 1.25m, head/hand alignment, repeated calibration stable.");

            rig.transform.position += Vector3.up * 20f;
            Put(broom, "_state", BroomController.FlightState.Flying);
            Check(!broom.CalibrateSeatedPose(), "Calibration allowed during flight");
            Put(broom, "_course", Vector3.forward);
            Put(broom, "_speed", 0f);
            Neutral(); Tick(broom);
            rig.Camera.transform.rotation = Quaternion.Euler(0f, 90f, 0f);
            InputState.Change(left.trigger, 1f);
            Tick(broom, 1f);
            Check(Vector3.Angle(broom.Course, Vector3.forward) < 0.01f && broom.CurrentSpeed > 0f, "Head look steered locked course or throttle failed");
            InputState.Change(right.trigger, 1f);
            Tick(broom, 1f);
            Check(broom.CurrentSpeed < 0.01f, "Brake did not stop with simultaneous throttle");
            Vector3 beforePause = rig.transform.position;
            Tick(broom, 0f);
            Check(rig.transform.position == beforePause, "Pause moved rig");
            Neutral(); Tick(broom);
            InputState.Change(left.primary2DAxis, Vector2.right);
            Vector3 beforeSnap = broom.Course;
            Tick(broom);
            Check(Mathf.Abs(Vector3.SignedAngle(beforeSnap, broom.Course, Vector3.up) - 45f) < 0.01f, "Snap not 45 degrees");
            Check(Mathf.Abs(broom.YawRateNow - 450f) < 0.1f, "Missing snap telemetry");
            var afterSnap = broom.Course;
            Tick(broom);
            Check(Vector3.Angle(afterSnap, broom.Course) < 0.01f, "Held stick repeated snap");
            Neutral(); Tick(broom);
            Button(left.secondaryButton, 1f);
            Tick(broom);
            Check(Vector3.Angle(broom.Course, Vector3.ProjectOnPlane(rig.Camera.transform.forward, Vector3.up)) < 0.01f, "Course aim button failed");
            Neutral();
            VRPreferences.Apply(DominantHand.Left, FlightSteering.FollowHead);
            Tick(broom);
            rig.Camera.transform.rotation = Quaternion.Euler(0f, 210f, 0f);
            Vector3 courseBefore = broom.Course;
            Tick(broom, 0.5f);
            Check(Vector3.Angle(courseBefore, broom.Course) > 10f, "Legacy gaze steering did not respond");
            // Exercise the new mapping on the actual XRI controls, including a left-handed player.
            Neutral();
            var game = QuidditchMatch.Instance;
            if (game != null && !game.Mode.HasValue) game.SelectMode(MatchMode.Demo);
            foreach (var hand in new[] { DominantHand.Right, DominantHand.Left })
            {
                VRPreferences.Apply(hand, FlightSteering.Simple);
                Check(BoundTo(Get<InputActionProperty>(broom, "throttleInput").action, "Right"), "Simple R2");
                Check(BoundTo(Get<InputActionProperty>(broom, "brakeInput").action, "Left"), "Simple L2");
                Check(BoundTo(Get<InputActionProperty>(broom, "steerStick").action, "Right"), "Simple yaw side");
            }
            Put(broom, "_state", BroomController.FlightState.OnFoot);
            InputState.Change(right.trigger, 1f);
            Call(broom, "UpdateOnFoot", 0.02f);
            Check(!broom.IsMounted, "Held menu confirmation took off");
            Neutral();
            Call(broom, "UpdateOnFoot", 0.02f);
            InputState.Change(right.trigger, 1f);
            Call(broom, "UpdateOnFoot", 0.02f);
            Check(broom.State == BroomController.FlightState.Mounting, "R2 did not mount");
            float startY = rig.transform.position.y;
            for (int i = 0; i < 24 && broom.State == BroomController.FlightState.Mounting; i++)
                Call(broom, "UpdateMounting", 0.05f);
            Check(broom.State == BroomController.FlightState.Flying && rig.transform.position.y > startY + 2.5f, "Takeoff height");
            Tick(broom, 0.4f);
            Check(broom.CurrentSpeed > 0, "R2 forward");
            Neutral();
            InputState.Change(left.trigger, 1f);
            Tick(broom, 0.3f);
            Check(Mathf.Abs(broom.CurrentSpeed) < 0.01f, "Reverse must brake first");
            Tick(broom, 0.45f);
            Check(broom.CurrentSpeed < 0f, "L2 reverse");
            InputState.Change(right.trigger, 1f);
            Tick(broom, 0.3f);
            Check(broom.CurrentSpeed == 0f, "Combined brake");
            Neutral();
            var course = broom.Course;
            rig.Camera.transform.rotation = Quaternion.Euler(20f, 130f, 0f);
            Tick(broom);
            Check(Vector3.Angle(course, broom.Course) < 0.1f, "Simple steering follows head");
            Vector3 headPos = rig.Camera.transform.position;
            var headDir = rig.Camera.transform.forward;
            InputState.Change(right.primary2DAxis, Vector2.right);
            Tick(broom, 0.05f); Tick(broom, 0.05f);
            float angle = Vector3.SignedAngle(course, broom.Course, Vector3.up);
            Check(angle > 6f && angle < 10f && broom.YawRateNow > 70f, "Smooth yaw or rig telemetry");
            Check(Vector3.Angle(headDir, rig.Camera.transform.forward) > 5f &&
                Vector3.Distance(headPos,rig.Camera.transform.position) < 0.08f, "Yaw pivot");
            Neutral();
            var beforeMove = rig.transform.position;
            InputState.Change(left.primary2DAxis, Vector2.up);
            Tick(broom, 0.2f);
            Check(rig.transform.position.y > beforeMove.y + 0.2f, "Left stick climb");
            InputState.Change(left.primary2DAxis, Vector2.down);
            Tick(broom, 0.25f); Tick(broom, 0.25f);
            Check(Get<float>(broom, "_vertical") < 0f, "Left stick descent");
            InputState.Change(left.primary2DAxis, Vector2.left);
            Tick(broom, 0.2f);
            Check(Get<float>(broom, "_sideSpeed") < 0f, "Left stick strafe");
            Neutral(); Tick(broom, 0.4f);
            Check(Get<float>(broom, "_sideSpeed") == 0 && Get<float>(broom,"_vertical") == 0, "Hover");
            InputState.Change(right.trigger, 1f);
            Button(left.primaryButton, 1f);
            Tick(broom);
            Check(broom.State == BroomController.FlightState.Landing, "Simple landing");
            Call(broom, "UpdateLanding", 0.05f);
            Check(broom.State == BroomController.FlightState.Landing, "Held R2 canceled landing");
            Neutral();
            Call(broom, "UpdateLanding", 0.05f);
            InputState.Change(right.trigger, 1f);
            Call(broom, "UpdateLanding", 0.05f);
            Check(broom.State == BroomController.FlightState.Flying, "Fresh R2 should cancel landing");
            Neutral();
            Debug.Log("[VR Flight] SIMPLE PASS: trigger takeoff, reverse, brake, smooth yaw, independent head, both hands, climb, descent, strafe, hover and landing.");
            broom.Knock(Vector3.right * 7f);
            Tick(broom);
            Check(float.IsFinite(broom.Velocity.x) && float.IsFinite(broom.Velocity.y), "Knock produced invalid motion");
            Debug.Log("[VR Flight] PASS: look independent from course, throttle, brake priority, paused pose, snap latch, aim button, gaze steering and knock.");
            Neutral();
        }
        catch (Exception e) { Debug.LogException(e); }
        finally
        {
            VRPreferences.Apply(oldHand, oldSteering);
            VRPreferences.SeatOffset = oldSeat;
            if (broom != null) Put(broom, "_state", BroomController.FlightState.OnFoot);
            if (rig != null) { rig.transform.SetPositionAndRotation(oldRig, oldRot); rig.Camera.transform.localRotation = oldHeadRot; }
            if (simulator != null) simulator.enabled = simulatorEnabled;
            Time.timeScale = oldTime > 0f ? oldTime : 1f;
            _running = false;
        }
        if (!EditorApplication.isPlaying) return;
        try
        {
            VRPreferences.Apply(DominantHand.Left, FlightSteering.HoldCourse);
            await Load("Level3");
            broom = UnityEngine.Object.FindAnyObjectByType<BroomController>();
            rig = UnityEngine.Object.FindAnyObjectByType<XROrigin>();
            var ball = UnityEngine.Object.FindAnyObjectByType<GameBall>();
            Check(VRPreferences.IsLeft && BoundTo(Get<InputActionProperty>(broom, "throttleInput").action, "Left"), "Scene reload lost hand mapping");
            Put(broom, "_state", BroomController.FlightState.Flying);
            Vector3 hover = (Vector3)Call(ball, "HoverTarget");
            var forward = Vector3.ProjectOnPlane(rig.Camera.transform.forward, Vector3.up).normalized;
            Check(Vector3.Dot(hover - rig.Camera.transform.position, Vector3.Cross(Vector3.up, forward)) < -0.1f,
                "Training ball did not hover on dominant side");
            await Load("Level4");
            var dodge = UnityEngine.Object.FindAnyObjectByType<DodgeLevel>();
            var confirm = Get<InputAction>(dodge, "_primary");
            var xr = confirm.controls.Where(c => c.device is UnityEngine.InputSystem.XR.XRController).ToArray();
            Check(xr.Length >= 2 && xr.All(c => c.device.usages.Any(u => u.ToString() == "LeftHand")), "Dodge briefing did not use left controller");
            setup = UnityEngine.Object.FindAnyObjectByType<VRSetupMenu>();
            setup.Open();
            Call(dodge, "Update");
            Check(Get<object>(dodge, "_phase").ToString() == "Briefing", "Settings skipped dodge briefing");
            setup.Complete();
            await Load("SampleScene");
            var flow = UnityEngine.Object.FindAnyObjectByType<GameFlow>();
            Check(flow != null && UnityEngine.Object.FindAnyObjectByType<LevelManager>() != null, "Tutorial transition failed");
            var hat = UnityEngine.Object.FindAnyObjectByType<HatMenu>();
            Check(Get<HatMenu.Entry[]>(hat, "entries").Any(e => e.label == "Ведущая рука и полёт"), "Settings entry missing in tutorial");
            Debug.Log("[VR Flight] PASS: saved hand across scenes, left-side training ball, left Level4 confirmation, no briefing skip and settings in tutorial.");
        }
        catch (Exception e) { Debug.LogException(e); }
        finally
        {
            VRPreferences.Apply(oldHand, oldSteering);
            VRPreferences.SeatOffset = oldSeat;
            if (EditorApplication.isPlaying) await Load("Level5");
            Debug.Log("[VR Flight] Reloaded Level5 and restored original preferences.");
        }
    }
}
#endif
