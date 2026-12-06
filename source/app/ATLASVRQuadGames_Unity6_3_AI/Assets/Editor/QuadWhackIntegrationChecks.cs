#if UNITY_EDITOR
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using Whacamole;
using Whacamole.Core;
using Whacamole.Gameplay;
using Object = UnityEngine.Object;

/// <summary>Explicit, simulated Editor checks; never a substitute for physical Quest acceptance.</summary>
[InitializeOnLoad]
public static class QuadWhackIntegrationChecks
{
    const string Key = "QuadWhackIntegrationChecks.";
    const string ScenePath = "Assets/Scenes/QuadProjectAlexanderLau.unity";
    static readonly BindingFlags PrivateInstance = BindingFlags.Instance | BindingFlags.NonPublic;
    [Serializable] public sealed class Assertion { public string name; public bool passed; public string detail; }
    [Serializable] public sealed class Report
    {
        public string scope = "Editor Play Mode, simulated API/trigger contacts and scene wiring. No physical controller, headset, microphone, cloud or audibility test.";
        public string startedUtc, finishedUtc;
        public bool completed, passed;
        public List<Assertion> assertions = new List<Assertion>();
    }
    static Report report;
    static IEnumerator routine;
    static CustomYieldInstruction waiting;
    static double deadline;
    static int lastFrame = -1;
    static bool finishing;
    static string Output => Path.Combine(Path.GetDirectoryName(Application.dataPath), "Diagnostics", "2026-12-06-QuadIntegration");
    static string AudioReport => Path.Combine(Path.GetDirectoryName(Application.dataPath), "Diagnostics", "2026-11-29-QuadAudio", "checks.json");

    static QuadWhackIntegrationChecks()
    {
        EditorApplication.playModeStateChanged += ModeChanged;
        EditorApplication.update += Tick;
        if (SessionState.GetBool(Key + "active", false))
        {
            report = JsonUtility.FromJson<Report>(SessionState.GetString(Key + "report", "{}"));
            deadline = EditorApplication.timeSinceStartup + 120;
        }
    }

    public static void RunBatch()
    {
        if (!Application.isBatchMode || EditorApplication.isPlayingOrWillChangePlaymode)
            throw new InvalidOperationException("Run in a fresh batch Editor with -executeMethod QuadWhackIntegrationChecks.RunBatch and without -quit.");
        Directory.CreateDirectory(Output);
        report = new Report { startedUtc = DateTime.UtcNow.ToString("O") };
        SessionState.SetBool(Key + "active", true);
        SessionState.SetBool(Key + "done", false);
        deadline = EditorApplication.timeSinceStartup + 120;
        try
        {
            EditorSceneManager.OpenScene(ScenePath);
            var managers = Object.FindObjectsByType<GameManager>(FindObjectsSortMode.None);
            var spawners = Object.FindObjectsByType<NutSpawner>(FindObjectsSortMode.None);
            Check(managers.Length == 1 && spawners.Length == 1, "Exactly one new game manager and spawner");
            var gm = managers.Single();
            var spawner = spawners.Single();
            Check(gm.Settings != null, "Game settings assigned");
            Check(!Get<bool>(gm, "startOnPlay") && !Get<bool>(spawner, "spawnOnPlay"), "Game waits for explicit start");
            foreach (string field in new[] { "nutHitChannel", "nutMissedChannel", "gameStartedChannel", "gameOverChannel" })
                Check(Get<Object>(gm, field) != null && Get<Object>(gm, field) == Get<Object>(spawner, field), "Shared event channel: " + field);
            var arena = GameObject.Find("Arena");
            Check(arena != null && arena.GetComponent<SnapToGround>() != null, "Arena ground placement is connected");
            Check(arena != null && arena.GetComponentsInChildren<Transform>(true).All(t => GameObjectUtility.GetMonoBehavioursWithMissingScriptCount(t.gameObject) == 0), "Arena has no missing scripts");
            Check(gm.GetComponentsInChildren<Transform>(true).All(t => GameObjectUtility.GetMonoBehavioursWithMissingScriptCount(t.gameObject) == 0), "Game systems have no missing scripts");
            Check(Object.FindObjectsByType<OVRCameraRig>(FindObjectsSortMode.None).Length == 1, "Existing single active OVR rig retained");
            var sound = Object.FindFirstObjectByType<QuadSoundscape>();
            Check(sound != null, "Campus soundscape retained");
            var expected = new Dictionary<string, float> { { "step_soft", .225f }, { "step_hard", .2f }, { "jump", .18f }, { "land_soft", .225f }, { "land_hard", .2f } };
            foreach (var pair in expected)
                Check(sound != null && sound.cues.Count(c => c.id == pair.Key && Mathf.Abs(c.volume - pair.Value) < .00001f) == 1, "Reduced cue gain: " + pair.Key, pair.Value.ToString("R"));
            Check(sound != null && Mathf.Approximately(sound.effectsLevel, .65f) && Mathf.Approximately(sound.ambienceLevel, .65f), "Shared sound levels preserved");
            var sun = Object.FindObjectsByType<Light>(FindObjectsSortMode.None).FirstOrDefault(l => l.type == LightType.Directional);
            Check(sun != null && Mathf.Approximately(sun.shadowStrength, .4f), "User's shadow strength retained");

            // Test-only deactivation is never saved. Prevent unrelated voice/cloud work during gameplay checks.
            foreach (var behaviour in Object.FindObjectsByType<MonoBehaviour>(FindObjectsInactive.Include, FindObjectsSortMode.None))
                if (behaviour != null && new[] { "AIManager", "WakeWordManager", "LiveTranslationManager", "OnEnableActivateAI", "AppVoiceExperience" }.Contains(behaviour.GetType().Name))
                    behaviour.enabled = false;
            foreach (var t in Object.FindObjectsByType<Transform>(FindObjectsInactive.Include, FindObjectsSortMode.None))
                if (t.name.StartsWith("XR Assistant Rig", StringComparison.Ordinal)) t.gameObject.SetActive(false);
            if (File.Exists(AudioReport)) File.Copy(AudioReport, Path.Combine(Output, "audio-previous.json"), true);
            SessionState.SetString(Key + "report", JsonUtility.ToJson(report));
            EditorApplication.isPlaying = true;
        }
        catch (Exception e) { Check(false, "Batch setup exception", e.GetBaseException().ToString()); Finish(false); }
    }

    static void ModeChanged(PlayModeStateChange state)
    {
        if (!SessionState.GetBool(Key + "active", false)) return;
        if (state == PlayModeStateChange.EnteredPlayMode)
        {
            if (report == null) report = JsonUtility.FromJson<Report>(SessionState.GetString(Key + "report", "{}"));
            routine = Run();
            deadline = EditorApplication.timeSinceStartup + 90;
        }
        if (state == PlayModeStateChange.EnteredEditMode && SessionState.GetBool(Key + "done", false)) Quit();
    }

    static void Tick()
    {
        if (!SessionState.GetBool(Key + "active", false) || finishing) return;
        if (EditorApplication.timeSinceStartup > deadline) { Check(false, "Validation timeout"); Finish(false); return; }
        if (!Application.isPlaying || routine == null || lastFrame == Time.frameCount) return;
        lastFrame = Time.frameCount;
        try
        {
            if (waiting != null && waiting.keepWaiting) return;
            waiting = null;
            if (!routine.MoveNext()) { Finish(true); return; }
            waiting = routine.Current as CustomYieldInstruction;
        }
        catch (Exception e) { Check(false, "Runtime check exception", e.GetBaseException().ToString()); Finish(false); }
    }

    static IEnumerator Run()
    {
        yield return new WaitForSecondsRealtime(1f);
        GameManager gm = Object.FindFirstObjectByType<GameManager>();
        NutSpawner spawner = Object.FindFirstObjectByType<NutSpawner>();
        Check(gm.State == GameState.Idle && !spawner.IsSpawning, "Game remains idle on campus entry");
        Check(gm.NutCount == 9 && gm.Hammers.Count == 2, "Nine nuts and both hammers registered");
        Check(gm.Hammers.All(h => h.HeadCollider != null && h.GetComponent<Rigidbody>().isKinematic), "Both hammer head colliders wired");
        CaptureBoard();
        var probe = new GameObject("Temporary whack test hand");
        foreach (var candidate in gm.Hammers)
        {
            candidate.Grab(probe.transform, candidate.Hand);
            Check(candidate.IsHeld && candidate.transform.parent == probe.transform, "Hammer grab API: " + candidate.name);
            candidate.Release();
        }
        var playArea = Get<Transform>(gm, "playArea");
        var originalHead = Get<Transform>(gm, "playerHead");
        Set(gm, "playerHead", probe.transform);
        probe.transform.position = playArea.position + Vector3.right * 10f;
        Check(!gm.IsPlayerInPlayArea(), "Start rejected outside four-meter play area");
        probe.transform.position = playArea.position + Vector3.up * 1.7f;
        Check(gm.IsPlayerInPlayArea(), "Start allowed beside board regardless of head height");
        Set(gm, "playerHead", originalHead);
        QuadGameplayInput.SuppressJumpForCurrentFrame();
        Check(QuadGameplayInput.JumpSuppressedThisFrame, "Accepted start press can suppress same-frame jump");
        yield return null;
        Check(!QuadGameplayInput.JumpSuppressedThisFrame, "Jump suppression expires on next frame");
        gm.StartGame();
        Check(gm.IsPlaying && gm.Score == 0 && gm.Lives == gm.Settings.startingLives, "Starting initializes score and lives");
        Check(spawner.IsSpawning, "Game-start event starts spawner");
        yield return new WaitForSecondsRealtime(.7f);
        spawner.StopSpawning(); // Keep subsequent simulated contact tests deterministic.
        foreach (Nut n in gm.Nuts) Call(n, "HideImmediate");
        var nut = gm.Nuts[0];
        var hammer = gm.Hammers[0];
        var other = probe.AddComponent<BoxCollider>();
        nut.Launch(.25f, 0f, 10f);
        Call(nut, "OnTriggerEnter", other);
        Check(gm.Score == 0 && nut.IsHittable, "Non-hammer contact does not score");
        Call(nut, "OnTriggerEnter", hammer.HeadCollider);
        Check(gm.Score == 0 && nut.IsHittable, "Resting hammer does not score");
        hammer.Grab(probe.transform, Hand.Right);
        Call(nut, "OnTriggerEnter", hammer.HeadCollider);
        Check(gm.Hits == 1 && gm.Score == gm.Settings.pointsPerHit && !nut.IsHittable, "Held hammer scores through nut and spawner event chain");
        int firstScore = gm.Score;
        Call(nut, "OnTriggerEnter", hammer.HeadCollider);
        Check(gm.Hits == 1 && gm.Score == firstScore, "Repeated contact cannot score twice");
        hammer.Release();
        yield return new WaitForSecondsRealtime(.35f);
        Check(!hammer.IsHeld && hammer.transform.parent != probe.transform, "Released hammer returns to its stand parent");
        int beforeLives = gm.Lives;
        Call(nut, "HideImmediate");
        nut.Launch(.25f, 0f, .001f);
        Call(nut, "FixedUpdate");
        Check(gm.Misses == 1 && gm.Lives == beforeLives - 1, "Expired nut costs one life through miss event");
        hammer.Grab(probe.transform, Hand.Left);
        Call(nut, "HideImmediate");
        nut.Launch(.25f, 0f, 10f, Nut.NutKind.Bomb);
        Call(nut, "OnTriggerEnter", hammer.HeadCollider);
        Check(gm.BombsHit == 1 && gm.Lives == beforeLives - 2 && gm.Combo == 0, "Bomb costs a life and clears combo");
        gm.BombHit();
        Check(gm.State == GameState.GameOver && !spawner.IsSpawning, "Game-over event stops spawning");
        int stoppedScore = gm.Score;
        gm.BombHit();
        Check(gm.Score == stoppedScore && gm.Lives == 0, "Game-over state rejects extra bomb effects");
        gm.StartGame();
        spawner.StopSpawning();
        yield return new WaitForSecondsRealtime(.7f);
        spawner.StopSpawning();
        Check(gm.IsPlaying && gm.Score == 0 && gm.Lives == gm.Settings.startingLives && gm.Hits == 0, "Restart resets run statistics");
        // Every hit still goes through Nut -> NutSpawner -> event channel -> GameManager.
        int hitsNeeded = gm.CurrentLevel.hitsToAdvance;
        for (int i = 0; i < hitsNeeded; i++)
        {
            Call(nut, "HideImmediate"); nut.Launch(.25f, 0f, 10f);
            Call(nut, "OnTriggerEnter", hammer.HeadCollider);
        }
        Check(gm.Level == 2 && gm.HitsThisLevel == 0, "Hit threshold advances to next level");
        gm.EndGame();
        Check(gm.NextStartLevel == 2, "Game over remembers reached level");
        gm.StartGame();
        Check(gm.Level == 2 && gm.Score == 0 && gm.Lives == gm.Settings.startingLives, "Restart resumes reached level with fresh stats");
        gm.EndGame();
        spawner.StopAllCoroutines();
        foreach (Nut n in gm.Nuts) Call(n, "HideImmediate");
        var board = Object.FindFirstObjectByType<BoardLayout>();
        Check(board != null && board.Apply(4, 5, .7f), "Final-size board expansion succeeds");
        Check(board.Rows == 4 && board.Columns == 5 && gm.NutCount == 20, "Expanded board registers twenty nuts");
        Check(Mathf.Approximately(Time.timeScale, 1f), "Game never changed global time scale");
        hammer.Release();
        Object.Destroy(probe);
        QuadAudioChecks.Begin();
        FieldInfo running = typeof(QuadAudioChecks).GetField("running", BindingFlags.Static | BindingFlags.NonPublic);
        while ((bool)running.GetValue(null)) yield return null;
        string audioJson = File.ReadAllText(AudioReport);
        File.WriteAllText(Path.Combine(Output, "audio-checks.json"), audioJson);
        Check(JsonUtility.FromJson<Report>(audioJson).passed, "Existing spatial-audio regression checks pass", "See audio-checks.json");
        if (File.Exists(Path.Combine(Output, "audio-previous.json"))) File.Copy(Path.Combine(Output, "audio-previous.json"), AudioReport, true);
    }

    static T Get<T>(object obj, string field) => (T)obj.GetType().GetField(field, PrivateInstance).GetValue(obj);
    static void Set(object obj, string field, object value) => obj.GetType().GetField(field, PrivateInstance).SetValue(obj, value);
    static void Call(object obj, string method, params object[] args) => obj.GetType().GetMethod(method, PrivateInstance).Invoke(obj, args);
    static void Check(bool passed, string name, string detail = "") => report.assertions.Add(new Assertion { name = name, passed = passed, detail = detail });
    static void CaptureBoard()
    {
        if (SystemInfo.graphicsDeviceType == UnityEngine.Rendering.GraphicsDeviceType.Null) return;
        GameObject fixture = null;
        RenderTexture target = null;
        Texture2D pixels = null;
        RenderTexture previous = RenderTexture.active;
        try
        {
            Transform board = GameObject.Find("WhackBoard").transform;
            fixture = new GameObject("Temporary board evidence camera");
            var camera = fixture.AddComponent<Camera>();
            camera.enabled = false;
            camera.stereoTargetEye = StereoTargetEyeMask.None;
            camera.clearFlags = CameraClearFlags.Skybox;
            camera.fieldOfView = 55f;
            camera.nearClipPlane = .05f;
            camera.farClipPlane = 500f;
            camera.transform.position = board.TransformPoint(new Vector3(1.4f, 1.9f, -2.4f));
            camera.transform.LookAt(board.TransformPoint(new Vector3(0f, .85f, .1f)));
            target = new RenderTexture(1280, 720, 24);
            camera.targetTexture = target;
            camera.Render();
            RenderTexture.active = target;
            pixels = new Texture2D(1280, 720, TextureFormat.RGB24, false);
            pixels.ReadPixels(new Rect(0, 0, 1280, 720), 0, 0);
            pixels.Apply();
            File.WriteAllBytes(Path.Combine(Output, "whack-board-editor.png"), pixels.EncodeToPNG());
        }
        finally
        {
            RenderTexture.active = previous;
            if (fixture != null) Object.DestroyImmediate(fixture);
            if (pixels != null) Object.DestroyImmediate(pixels);
            if (target != null) { target.Release(); Object.DestroyImmediate(target); }
        }
    }
    static void Finish(bool completed)
    {
        if (finishing) return;
        finishing = true;
        report.completed = completed;
        report.passed = completed && report.assertions.All(a => a.passed);
        report.finishedUtc = DateTime.UtcNow.ToString("O");
        Directory.CreateDirectory(Output);
        File.WriteAllText(Path.Combine(Output, "whack-checks.json"), JsonUtility.ToJson(report, true));
        SessionState.SetBool(Key + "pass", report.passed);
        SessionState.SetBool(Key + "done", true);
        Debug.Log("[QuadWhackIntegrationChecks] " + (report.passed ? "PASS " : "FAIL ") + report.assertions.Count(a => a.passed) + "/" + report.assertions.Count);
        if (EditorApplication.isPlayingOrWillChangePlaymode) EditorApplication.isPlaying = false;
        else Quit();
    }
    static void Quit()
    {
        bool passed = SessionState.GetBool(Key + "pass", false);
        SessionState.EraseBool(Key + "active");
        SessionState.EraseBool(Key + "done");
        SessionState.EraseString(Key + "report");
        if (File.Exists(Path.Combine(Output, "audio-previous.json"))) File.Copy(Path.Combine(Output, "audio-previous.json"), AudioReport, true);
        // Discard only the temporary test-time service deactivation in this fresh batch process.
        EditorSceneManager.OpenScene(ScenePath);
        EditorApplication.Exit(passed ? 0 : 1);
    }
}
#endif
