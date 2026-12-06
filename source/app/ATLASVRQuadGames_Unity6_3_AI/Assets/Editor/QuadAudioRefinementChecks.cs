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
using Object = UnityEngine.Object;

/// <summary>Scoped, simulated audio checks. Never substitutes for a Quest listening test.</summary>
[InitializeOnLoad]
public static class QuadAudioRefinementChecks
{
    const string Key = "QuadAudioRefinementChecks.";
    const string ScenePath = "Assets/Scenes/QuadProjectAlexanderLau.unity";
    static readonly BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
    [Serializable] public sealed class Assertion { public string name, detail; public bool passed; }
    [Serializable] public sealed class Report
    {
        public string scope = "Saved-scene ambience coverage and deterministic Editor Play Mode movement observation. Reflected LateUpdate receives real CharacterController movement at a fixed test timestep. No physical controller, headset audibility, cloud or microphone testing.";
        public string startedUtc, finishedUtc;
        public bool completed, passed;
        public List<Assertion> assertions = new List<Assertion>();
    }
    static Report report;
    static IEnumerator routine;
    static int lastFrame = -1;
    static double deadline;
    static bool finishing;
    static QuadPlayerMovementAudio observer;
    static CharacterController character;
    static Transform floor;
    static QuadSoundscape sound;
    static MethodInfo observe;
    static readonly List<float> steps = new List<float>();
    static readonly List<string> emitted = new List<string>();
    static string Output => Path.Combine(Path.GetDirectoryName(Application.dataPath), "Diagnostics", "2026-12-06-QuadAudioRefinement");

    static QuadAudioRefinementChecks()
    {
        EditorApplication.update += Tick;
        EditorApplication.playModeStateChanged += ModeChanged;
        if (SessionState.GetBool(Key + "active", false))
        {
            report = JsonUtility.FromJson<Report>(SessionState.GetString(Key + "report", "{}"));
            deadline = EditorApplication.timeSinceStartup + 180;
        }
    }

    public static void ApplySceneAndRunBatch() => StartBatch(true);
    public static void RunBatch() => StartBatch(false);

    static void StartBatch(bool author)
    {
        if (!Application.isBatchMode || EditorApplication.isPlayingOrWillChangePlaymode)
            throw new InvalidOperationException("Use a fresh batch Editor, without -quit.");
        report = new Report { startedUtc = DateTime.UtcNow.ToString("O") };
        SessionState.SetBool(Key + "active", true);
        SessionState.SetBool(Key + "done", false);
        deadline = EditorApplication.timeSinceStartup + 180;
        try
        {
            var scene = EditorSceneManager.OpenScene(ScenePath);
            if (author)
            {
                QuadAudioSetup.RefreshCampusAmbience();
                var gait = Object.FindFirstObjectByType<QuadPlayerMovementAudio>();
                gait.secondsPerStep = .55f;
                EditorUtility.SetDirty(gait);
                EditorSceneManager.MarkSceneDirty(scene);
                if (!EditorSceneManager.SaveScene(scene)) throw new IOException("Could not save scoped sound changes.");
            }
            sound = Object.FindFirstObjectByType<QuadSoundscape>();
            Check(sound != null, "Main soundscape exists");
            var movement = Object.FindFirstObjectByType<QuadPlayerMovementAudio>();
            Check(movement != null && Mathf.Approximately(movement.secondsPerStep, .55f), "Saved walking cadence is 0.55 seconds");
            foreach (var pair in new Dictionary<string, float> { { "step_soft", .225f }, { "step_hard", .2f }, { "jump", .18f }, { "land_soft", .225f }, { "land_hard", .2f } })
                Check(sound.cues.Count(c => c.id == pair.Key && Mathf.Abs(c.volume - pair.Value) < .00001f) == 1, "Quiet movement gain preserved: " + pair.Key);
            Check(Object.FindObjectsByType<AudioListener>(FindObjectsSortMode.None).Count(a => a.isActiveAndEnabled) == 1, "Saved scene retains one active listener");
            CheckAmbience();
            // Discarded on exit; only the sound service stays active. No voice/cloud or game input starts.
            foreach (var root in scene.GetRootGameObjects()) if (root != sound.transform.root.gameObject) root.SetActive(false);
            sound.music = null;
            sound.assistantSpeaker = null;
            SessionState.SetString(Key + "report", JsonUtility.ToJson(report));
            EditorApplication.isPlaying = true;
        }
        catch (Exception e) { Check(false, "Setup exception", e.GetBaseException().ToString()); Finish(false); }
    }

    static void CheckAmbience()
    {
        var wind = sound.ambience.Where(a => a && a.clip && a.clip.name == "Orchard Wind").ToArray();
        var birds = sound.ambience.Where(a => a && a.clip && a.clip.name == "Orchard Birds").ToArray();
        Check(wind.Length > 6 && birds.Length > 3 && sound.ambience.Length <= 24, "Nature zones distributed with bounded source count", $"wind={wind.Length}, birds={birds.Length}, total={sound.ambience.Length}");
        Check(wind.All(a => a.volume <= .0851f), "Each wind source is at most half its former gain");
        Check(birds.All(a => a.volume <= .1401f), "Bird source gains do not exceed previous levels");
        Check(sound.ambience.All(a => a && a.clip && a.loop && !a.playOnAwake && a.spatialBlend > .99f && a.rolloffMode == AudioRolloffMode.Custom), "Saved ambience references and spatial playback are valid");
        var map = AssetDatabase.LoadAssetAtPath<QuadWaypointMap>("Assets/Resources/Quad_WaypointMap.asset");
        var serialized = new SerializedObject(map);
        var nodes = serialized.FindProperty("nodes");
        if (!Check(nodes != null && nodes.isArray && nodes.arraySize > 100, "Actual navigation network available for coverage sampling")) return;
        float minWind = float.PositiveInfinity, maxWind = 0f, minBird = float.PositiveInfinity;
        int zeroWind = 0, zeroBird = 0;
        for (int i = 0; i < nodes.arraySize; i++)
        {
            var item = nodes.GetArrayElementAtIndex(i);
            var position = item.propertyType == SerializedPropertyType.Vector3 ? item : item.FindPropertyRelative("position");
            if (position == null) throw new InvalidOperationException("Unknown waypoint node position schema.");
            Vector3 head = position.vector3Value + Vector3.up * 1.65f;
            float w = Gain(wind, head), b = Gain(birds, head);
            minWind = Mathf.Min(minWind, w); maxWind = Mathf.Max(maxWind, w); minBird = Mathf.Min(minBird, b);
            if (w < .0001f) zeroWind++;
            if (b < .0001f) zeroBird++;
        }
        Check(zeroWind == 0 && zeroBird == 0, "Wind and birds reach every authored ground-route node", $"nodes={nodes.arraySize}, silentWind={zeroWind}, silentBirds={zeroBird}, minimumWind={minWind:R}, minimumBirds={minBird:R}");
        // Sum, rather than strongest source, catches volume growth from overlapping zones.
        float sampledPeak = maxWind;
        for (float x = -350; x <= 115; x += 5)
            for (float z = -260; z <= 230; z += 5)
                sampledPeak = Mathf.Max(sampledPeak, Gain(wind, new Vector3(x, 1.65f, z)));
        Check(sampledPeak <= .0851f, "Overlapping wind stays below half the old single-source peak", "summed authored gain peak=" + sampledPeak.ToString("R"));
    }
    static float Gain(IEnumerable<AudioSource> sources, Vector3 at) => sources.Sum(a => a.volume * Mathf.Clamp01(a.GetCustomCurve(AudioSourceCurveType.CustomRolloff).Evaluate(Vector3.Distance(at, a.transform.position) / a.maxDistance)));

    static void ModeChanged(PlayModeStateChange state)
    {
        if (!SessionState.GetBool(Key + "active", false)) return;
        if (state == PlayModeStateChange.EnteredPlayMode)
        {
            report = JsonUtility.FromJson<Report>(SessionState.GetString(Key + "report", "{}"));
            Time.captureDeltaTime = 1f / 60f; // Isolated test timing, never persisted.
            routine = Run(); deadline = EditorApplication.timeSinceStartup + 180;
        }
        if (state == PlayModeStateChange.EnteredEditMode && SessionState.GetBool(Key + "done", false)) Quit();
    }
    static void Tick()
    {
        if (!SessionState.GetBool(Key + "active", false) || finishing) return;
        if (EditorApplication.timeSinceStartup > deadline) { Check(false, "Validation timeout"); Finish(false); return; }
        if (!Application.isPlaying || routine == null || lastFrame == Time.frameCount) return;
        lastFrame = Time.frameCount;
        try { if (!routine.MoveNext()) Finish(true); }
        catch (Exception e) { Check(false, "Play Mode exception", e.GetBaseException().ToString()); Finish(false); }
    }

    static IEnumerator Run()
    {
        yield return null;
        sound = Object.FindFirstObjectByType<QuadSoundscape>();
        foreach (var source in sound.GetComponentsInChildren<AudioSource>(true)) source.mute = true;
        foreach (var source in sound.ambience) source.mute = true;
        var listener = new GameObject("Temporary audio check listener").AddComponent<AudioListener>();
        listener.transform.position = new Vector3(3000, 2, 3000);
        var activeLoops = sound.ambience.Where(a => a.gameObject.activeInHierarchy).ToArray();
        Check(activeLoops.Length >= 21 && activeLoops.All(a => a.isPlaying), "All active nature loops start in Play Mode");
        sound.enabled = false;
        Check(sound.ambience.All(a => !a.isPlaying), "Disabling soundscape stops loops");
        sound.enabled = true;
        yield return null;
        Check(activeLoops.All(a => a.isPlaying), "Re-enabling soundscape restarts active loops");

        var floorObject = new GameObject("Temporary movement test floor");
        floor = floorObject.transform;
        floor.position = new Vector3(3000, -0.5f, 3000);
        floorObject.AddComponent<BoxCollider>().size = new Vector3(600, 1, 600);
        var player = new GameObject("Temporary movement test capsule");
        player.transform.position = new Vector3(3000, .025f, 3000);
        character = player.AddComponent<CharacterController>();
        character.height = 1.8f; character.center = Vector3.up * .9f; character.radius = .25f; character.skinWidth = .02f;
        observer = player.AddComponent<QuadPlayerMovementAudio>();
        observer.character = character; observer.enabled = false;
        observe = typeof(QuadPlayerMovementAudio).GetMethod("LateUpdate", Private);
        QuadAudio.Played += Heard;
        foreach (var wait in Drive(50, Vector3.zero)) yield return wait;
        Check(observer.LastFrameGrounded, "Fixture capsule reaches real ground");

        steps.Clear(); emitted.Clear();
        foreach (var wait in Drive(216, Vector3.right * .75f)) yield return wait;
        var slow = steps.ToArray();
        CheckCadence(slow, "Slow walking");
        foreach (var wait in Drive(50, Vector3.zero)) yield return wait;
        steps.Clear(); emitted.Clear();
        foreach (var wait in Drive(216, Vector3.right * 6f)) yield return wait;
        var fast = steps.ToArray();
        CheckCadence(fast, "Fast controller walking");
        Check(Math.Abs(slow.Length - fast.Length) <= 1, "Faster travel does not increase step frequency", $"slow={slow.Length}, fast={fast.Length}");
        Check(emitted.All(id => id == "step_hard"), "Paved-surface cue selection preserved");

        steps.Clear();
        foreach (var wait in Drive(90, Vector3.zero)) yield return wait;
        Check(steps.Count == 0, "Idle capsule emits no footsteps");
        foreach (var wait in Drive(120, Vector3.right * 4f, alternate: true)) yield return wait;
        Check(steps.Count <= 4 && Intervals(steps).All(t => t >= .54f), "Rapid stop/start cannot produce a footstep burst", "count=" + steps.Count);

        steps.Clear();
        character.enabled = false; character.transform.position += Vector3.up * 5f; character.enabled = true;
        foreach (var wait in Drive(90, Vector3.right * 3f, airborne: true)) yield return wait;
        Check(!observer.LastFrameGrounded && steps.Count == 0, "Airborne horizontal movement emits no footsteps");
        character.enabled = false; character.transform.position = new Vector3(3000, .025f, 3000); character.enabled = true;
        foreach (var wait in Drive(60, Vector3.zero)) yield return wait;
        steps.Clear();
        character.enabled = false; character.transform.position += Vector3.right * 80f; character.enabled = true;
        foreach (var wait in Drive(60, Vector3.zero)) yield return wait;
        Check(steps.Count == 0, "Teleport emits no walking burst");

        steps.Clear();
        foreach (var wait in Drive(120, Vector3.right * 3f, carry: true)) yield return wait;
        Check(observer.LastFrameGrounded && steps.Count == 0, "Moving platform alone emits no walking steps", observer.MotionStatus);
        observer.softSurfaces = new Collider[] { floor.GetComponent<Collider>() };
        steps.Clear(); emitted.Clear();
        foreach (var wait in Drive(100, Vector3.right * 2f)) yield return wait;
        Check(steps.Count > 0 && emitted.All(id => id == "step_soft"), "Soft-surface cue selection preserved");
        QuadAudio.Played -= Heard;
    }
    static IEnumerable<object> Drive(int frames, Vector3 speed, bool airborne = false, bool carry = false, bool alternate = false)
    {
        for (int i = 0; i < frames; i++)
        {
            Vector3 movement = (alternate && i % 2 == 0 ? Vector3.zero : speed) * Time.deltaTime;
            if (carry) { floor.position += movement; Physics.SyncTransforms(); }
            character.Move(movement + (airborne ? Vector3.zero : Vector3.down * .1f));
            Physics.SyncTransforms();
            observe.Invoke(observer, null);
            yield return null;
        }
    }
    static void Heard(string id, Vector3 position, float gain)
    {
        if (position.x < 2500) return;
        emitted.Add(id);
        if (id.StartsWith("step_", StringComparison.Ordinal)) steps.Add(Time.time);
    }
    static IEnumerable<float> Intervals(IList<float> values) { for (int i = 1; i < values.Count; i++) yield return values[i] - values[i - 1]; }
    static void CheckCadence(float[] values, string name)
    {
        Check(values.Length >= 5 && values.Length <= 7, name + " has a steady nonzero cadence", "steps=" + values.Length);
        Check(values.Length > 1 && Intervals(values).All(t => t >= .54f && t <= .60f), name + " stays near the 0.55-second interval", string.Join(",", Intervals(values).Select(t => t.ToString("F3"))));
    }
    static bool Check(bool passed, string name, string detail = "") { report.assertions.Add(new Assertion { passed = passed, name = name, detail = detail }); return passed; }
    static void Finish(bool completed)
    {
        if (finishing) return;
        finishing = true;
        QuadAudio.Played -= Heard;
        Time.captureDeltaTime = 0;
        report.completed = completed; report.passed = completed && report.assertions.All(a => a.passed); report.finishedUtc = DateTime.UtcNow.ToString("O");
        Directory.CreateDirectory(Output);
        File.WriteAllText(Path.Combine(Output, "checks.json"), JsonUtility.ToJson(report, true));
        SessionState.SetBool(Key + "pass", report.passed); SessionState.SetBool(Key + "done", true);
        Debug.Log("[QuadAudioRefinementChecks] " + (report.passed ? "PASS " : "FAIL ") + report.assertions.Count(a => a.passed) + "/" + report.assertions.Count);
        if (EditorApplication.isPlayingOrWillChangePlaymode) EditorApplication.isPlaying = false; else Quit();
    }
    static void Quit()
    {
        bool passed = SessionState.GetBool(Key + "pass", false);
        SessionState.EraseBool(Key + "active"); SessionState.EraseBool(Key + "done"); SessionState.EraseString(Key + "report");
        EditorSceneManager.OpenScene(ScenePath); // Discard temporary deactivation and fixtures only.
        EditorApplication.Exit(passed ? 0 : 1);
    }
}
#endif
