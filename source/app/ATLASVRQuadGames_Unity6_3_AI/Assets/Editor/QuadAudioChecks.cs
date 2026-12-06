#if UNITY_EDITOR
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Oculus.Interaction;
using UnityEditor;
using UnityEngine;

/// <summary>Explicit local audio checks. Does not start microphones, cloud requests, or real music.</summary>
public sealed class QuadAudioChecks
{
    private static bool running;
    private static readonly string[] Required = {
        "step_soft", "step_hard", "jump", "land_soft", "land_hard",
        "bow_draw", "bow_nock", "bow_release", "arrow_hit", "block_snap", "ring_hit", "paper",
        "mammoth_step", "mammoth_call", "mammoth_capture", "portal", "respawn", "score", "celebration",
        "checkpoint", "discovery", "timer_start", "timer_fail", "ui_select", "ui_back", "navigation_start", "arrival",
        "pickup", "prop_impact", "climb"
    };

    [Serializable] private sealed class Result
    {
        public string name;
        public bool passed;
        public string detail;
    }
    [Serializable] private sealed class Report
    {
        public string startedUtc;
        public string finishedUtc;
        public bool completed;
        public bool passed;
        public string scope = "Editor Play Mode: live scene configuration, isolated muted effect playback, pool bounds, simulated Assistant ducking, and simulated prop pickup transitions. No physical hand/controller, headset audibility, gameplay movement, microphone, or cloud testing.";
        public List<Result> assertions = new List<Result>();
    }

    private readonly Report report = new Report();
    private QuadSoundscape original;
    private QuadSoundscape isolated;
    private RayBanMusicBridge stubMusic;
    private GameObject fixture;
    private bool finalized;
    private MethodInfo updateSoundscape;
    private IEnumerator routine;
    private CustomYieldInstruction waiting;
    private int lastFrame = -1;
    private Action<string, Vector3, float> pickupListener;
    private readonly Vector3 pickupFixturePosition = new Vector3(3000f, -3000f, 3000f);

    [MenuItem("ATLAS VR/Audio/Validate Quad audio in Play Mode")]
    public static void Begin()
    {
        if (!Application.isPlaying) throw new InvalidOperationException("Quad audio checks require Play Mode.");
        if (running) throw new InvalidOperationException("Quad audio checks are already running.");
        if (QuadAudio.Current == null) throw new InvalidOperationException("The scene has no active Quad soundscape.");
        running = true;
        var runner = new QuadAudioChecks();
        runner.report.startedUtc = DateTime.UtcNow.ToString("O");
        runner.routine = runner.Run();
        EditorApplication.update += runner.Tick;
        EditorApplication.playModeStateChanged += runner.PlayModeChanged;
        AssemblyReloadEvents.beforeAssemblyReload += runner.Interrupted;
    }

    private bool Check(bool passed, string name, string detail = "")
    {
        report.assertions.Add(new Result { name = name, passed = passed, detail = detail });
        return passed;
    }

    private void Tick()
    {
        if (finalized) return;
        if (!Application.isPlaying) { Interrupted(); return; }
        // Editor updates can outnumber game frames; advance smoothing only once per actual Play frame.
        if (lastFrame == Time.frameCount) return;
        lastFrame = Time.frameCount;
        try
        {
            if (waiting != null && waiting.keepWaiting) return;
            waiting = null;
            if (!routine.MoveNext())
            {
                report.completed = true;
                Finish();
                return;
            }
            waiting = routine.Current as CustomYieldInstruction;
            if (routine.Current != null && waiting == null)
                throw new InvalidOperationException("Unsupported validation wait type.");
        }
        catch (Exception error)
        {
            Check(false, "Validation exception", error.GetBaseException().ToString());
            Finish();
        }
    }

    private void PlayModeChanged(PlayModeStateChange state)
    {
        if (state == PlayModeStateChange.ExitingPlayMode) Interrupted();
    }

    private void Interrupted()
    {
        if (finalized) return;
        Check(false, "Validation was interrupted before completion");
        Finish();
    }

    private IEnumerator Run()
    {
        original = QuadAudio.Current;
        Check(original.isActiveAndEnabled, "Main soundscape is active");
        var listeners = UnityEngine.Object.FindObjectsByType<AudioListener>(FindObjectsSortMode.None)
            .Where(a => a.isActiveAndEnabled).ToArray();
        Check(listeners.Length == 1, "Exactly one active audio listener", "count=" + listeners.Length);
        var bank = original.cues ?? Array.Empty<QuadSoundCue>();
        Check(bank.Length == Required.Length, "Bank has 30 cue definitions", "count=" + bank.Length);
        foreach (string id in Required)
        {
            var matches = bank.Where(c => c != null && c.id == id).ToArray();
            Check(matches.Length == 1 && matches[0].clips != null && matches[0].clips.Length > 0 &&
                matches[0].clips.All(c => c != null && c.samples > 0 && c.length > 0f),
                "Cue and playable clips: " + id);
        }
        Check(bank.All(c => c != null && Finite(c.volume) && c.volume > 0f && c.volume <= 1f), "Cue gains are positive and bounded");
        Check(bank.All(c => c != null && Finite(c.near) && Finite(c.far) && c.near > 0f && c.far > c.near), "Cue distance ranges are valid");
        Check(bank.All(c => c != null && Finite(c.pitchVariation) && c.pitchVariation >= 0f && c.pitchVariation <= .2f), "Pitch variation is bounded");
        Check(Finite(original.effectsLevel) && original.effectsLevel > 0f && original.effectsLevel <= 1f &&
            Finite(original.ambienceLevel) && original.ambienceLevel > 0f && original.ambienceLevel <= 1f,
            "Scene effect and ambience gains are positive and bounded");

        var blocks = UnityEngine.Object.FindObjectsByType<SnapBlock>(FindObjectsInactive.Include, FindObjectsSortMode.None)
            .Where(b => b.gameObject.scene == original.gameObject.scene && b.GetComponent<Rigidbody>() != null).ToArray();
        var blockAudio = blocks.Select(b => b.GetComponent<QuadPropAudio>()).ToArray();
        Check(blocks.Length > 0 && blockAudio.Count(a => a != null) == blocks.Length &&
            blocks.All(b => b.GetComponents<QuadPropAudio>().Length == 1),
            "One configured handling observer per Block Snap piece", "pieces=" + blocks.Length + ", observers=" + blockAudio.Count(a => a != null));
        Check(blockAudio.All(a => a != null && a.body == a.GetComponent<Rigidbody>() && a.grabbable != null &&
            a.grabbable.transform.IsChildOf(a.body.transform)), "Block handling body and Grabbable references are connected");
        Check(blockAudio.All(a => a != null && a.playPickup && a.playImpact), "Block pickup and impact cues are enabled");

        var loops = original.ambience ?? Array.Empty<AudioSource>();
        Check(loops.Length > 0 && loops.Length <= 24 && loops.Distinct().Count() == loops.Length,
            "Ambient sources are unique and bounded", "count=" + loops.Length);
        Check(new[] { "Orchard Wind", "Orchard Birds", "Mammoth Breathing" }.All(name =>
            loops.Any(source => source != null && source.clip != null && source.clip.name == name)),
            "Wind, birds, and mammoth ambience are retained");
        foreach (var source in loops)
        {
            if (!Check(source != null, "Ambient source assigned")) continue;
            Check(source.clip != null && source.loop && source.isActiveAndEnabled && source.isPlaying,
                "Ambient loop running: " + source.name);
            Check(source.spatialBlend >= .999f && source.rolloffMode == AudioRolloffMode.Custom &&
                source.minDistance > 0f && source.maxDistance > source.minDistance &&
                source.volume > 0f && source.volume <= 1f, "Ambient spatial gain: " + source.name);
            AnimationCurve curve = source.GetCustomCurve(AudioSourceCurveType.CustomRolloff);
            Check(MonotonicFade(curve), "Smooth nonincreasing fade reaches zero: " + source.name);
        }

        fixture = new GameObject("Isolated audio service (temporary)");
        fixture.SetActive(false);
        isolated = fixture.AddComponent<QuadSoundscape>();
        isolated.enabled = false; // Never competes for QuadAudio.Current or updates real ambience.
        isolated.cues = bank;
        isolated.ambience = Array.Empty<AudioSource>();
        isolated.effectsLevel = original.effectsLevel;
        isolated.ambienceLevel = original.ambienceLevel;
        fixture.SetActive(true); // Awake initializes the isolated pool even though the component is disabled.
        var stub = new GameObject("Isolated music state (temporary)");
        stub.transform.SetParent(fixture.transform, false);
        stubMusic = stub.AddComponent<RayBanMusicBridge>();
        isolated.music = stubMusic;
        updateSoundscape = typeof(QuadSoundscape).GetMethod("Update", BindingFlags.Instance | BindingFlags.NonPublic);
        AudioSource[] voices = isolated.GetComponentsInChildren<AudioSource>(true);
        foreach (var voice in voices) voice.mute = true;
        if (!Check(voices.Length == isolated.VoiceCapacity && voices.Length == 18,
            "Isolated service initialized 18 effect voices", "count=" + voices.Length)) yield break;
        Check(QuadAudio.Current == original, "Live audio ownership unchanged by fixture");
        Check(!isolated.Emit("unknown_test_cue", Vector3.zero, 1f), "Unknown cue is safely rejected");
        Check(!isolated.Emit("bow_release", Vector3.zero, float.NaN), "Invalid strength is safely rejected");

        foreach (string id in new[] { "bow_release", "mammoth_call", "paper", "celebration" })
        {
            yield return new WaitForSecondsRealtime(.05f);
            bool emitted = isolated.Emit(id, new Vector3(2000f, -2000f, 2000f), 1f);
            QuadSoundCue cue = bank.FirstOrDefault(c => c != null && c.id == id);
            AudioSource playing = cue == null ? null : voices.FirstOrDefault(v => v.isPlaying && cue.clips.Contains(v.clip));
            Check(emitted && playing != null, "Actual muted source starts: " + id);
            int before = playing != null ? playing.timeSamples : 0;
            float observedAt = Time.realtimeSinceStartup;
            float remaining = playing != null ? (playing.clip.length - playing.time) / playing.pitch : float.PositiveInfinity;
            yield return new WaitForSecondsRealtime(.04f);
            Check(playing != null && (playing.timeSamples > before ||
                !playing.isPlaying && Time.realtimeSinceStartup - observedAt >= remaining - .01f),
                "Playback advances: " + id);
        }

        yield return new WaitForSecondsRealtime(.05f);
        int accepted = 0;
        foreach (string id in Required)
            if (isolated.Emit(id, Vector3.zero, 1f)) accepted++;
        Check(accepted == Required.Length, "Burst accepts all 30 distinct cue requests", "accepted=" + accepted);
        Check(isolated.GetComponentsInChildren<AudioSource>(true).Length == 18 && voices.Count(v => v.isPlaying) <= 18,
            "Burst keeps the voice pool bounded at 18");
        Check(voices.All(v => v.volume >= 0f && v.volume <= 1f && v.mute), "Test voices remain muted with bounded gains");

        stubMusic.SetAssistantAudioActive(true, false);
        Check(stubMusic.IsAssistantAudioActive, "Isolated Assistant activity signal is accepted");
        float until = Time.realtimeSinceStartup + .35f;
        while (Time.realtimeSinceStartup < until)
        {
            updateSoundscape.Invoke(isolated, null);
            yield return null;
        }
        Check(Mathf.Abs(isolated.CurrentDucking - .18f) < .02f, "Assistant activity ducks the soundscape", "gain=" + isolated.CurrentDucking);
        stubMusic.SetAssistantAudioActive(false, false);
        until = Time.realtimeSinceStartup + .7f;
        while (Time.realtimeSinceStartup < until)
        {
            updateSoundscape.Invoke(isolated, null);
            yield return null;
        }
        Check(!stubMusic.IsAssistantAudioActive && isolated.CurrentDucking >= .98f,
            "Ducking recovers after Assistant activity", "gain=" + isolated.CurrentDucking);
        Check(stubMusic.player == null && !stubMusic.IsAcquired, "Ducking test never acquires or plays real music");

        var propObject = new GameObject("Simulated pickup prop (temporary)");
        propObject.transform.SetParent(fixture.transform, false);
        propObject.transform.position = pickupFixturePosition;
        var propBody = propObject.AddComponent<Rigidbody>();
        propBody.useGravity = false;
        propBody.isKinematic = true;
        var prop = propObject.AddComponent<QuadPropAudio>();
        prop.playImpact = false;
        MethodInfo handlePointer = typeof(QuadPropAudio).GetMethod("HandlePointerEvent", BindingFlags.Instance | BindingFlags.NonPublic);
        int pickups = 0;
        pickupListener = (id, position, gain) =>
        {
            if (id == "pickup" && (position - pickupFixturePosition).sqrMagnitude < 1f) pickups++;
        };
        QuadAudio.Played += pickupListener;
        // Invoke only the observer's state handler, not SDK grabs or the player's real controls.
        Action<int, PointerEventType> simulate = (id, type) => handlePointer.Invoke(prop,
            new object[] { new PointerEvent(id, type, new Pose(pickupFixturePosition, Quaternion.identity)) });
        yield return new WaitForSecondsRealtime(.06f);
        simulate(4242, PointerEventType.Select);
        Check(pickups == 1, "Simulated prop Select emits one pickup");
        yield return new WaitForSecondsRealtime(.18f);
        simulate(4242, PointerEventType.Select);
        Check(pickups == 1, "Duplicate Select stays silent beyond cooldown");
        simulate(4343, PointerEventType.Select);
        Check(pickups == 1, "Second hand joining an existing hold stays silent");
        simulate(4242, PointerEventType.Unselect);
        yield return new WaitForSecondsRealtime(.18f);
        simulate(4242, PointerEventType.Select);
        Check(pickups == 1, "Rejoining while another hand holds stays silent");
        simulate(4242, PointerEventType.Unselect);
        simulate(4343, PointerEventType.Unselect);
        yield return new WaitForSecondsRealtime(.18f);
        simulate(4444, PointerEventType.Select);
        Check(pickups == 2, "Fresh Select after complete release emits another pickup");
        simulate(4444, PointerEventType.Cancel);
        yield return new WaitForSecondsRealtime(.18f);
        simulate(4444, PointerEventType.Select);
        Check(pickups == 3, "Cancel releases simulated pickup state");
        simulate(4444, PointerEventType.Unselect);
        QuadAudio.Played -= pickupListener;
        pickupListener = null;
        Check(QuadAudio.Current == original && original.isActiveAndEnabled, "Live soundscape remains active and owned");
    }

    private static bool Finite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);
    private static bool MonotonicFade(AnimationCurve curve)
    {
        if (curve == null || curve.length < 2 || Mathf.Abs(curve.Evaluate(1f)) > .001f) return false;
        float previous = curve.Evaluate(0f);
        if (!Finite(previous) || Mathf.Abs(previous - 1f) > .001f) return false;
        for (int i = 1; i <= 512; i++)
        {
            float value = curve.Evaluate(i / 512f);
            if (!Finite(value) || value < -.001f || value > previous + .001f) return false;
            previous = value;
        }
        return true;
    }

    private void Finish()
    {
        if (finalized) return;
        finalized = true;
        EditorApplication.update -= Tick;
        EditorApplication.playModeStateChanged -= PlayModeChanged;
        AssemblyReloadEvents.beforeAssemblyReload -= Interrupted;
        (routine as IDisposable)?.Dispose();
        routine = null;
        try
        {
            if (pickupListener != null) { QuadAudio.Played -= pickupListener; pickupListener = null; }
            if (original != null)
                foreach (var source in original.GetComponentsInChildren<AudioSource>(true))
                    if (source.name.StartsWith("Effect voice ", StringComparison.Ordinal) &&
                        (source.transform.position - pickupFixturePosition).sqrMagnitude < 1f) source.Stop();
            if (stubMusic != null) stubMusic.SetAssistantAudioActive(false, false);
            if (fixture != null)
            {
                foreach (var source in fixture.GetComponentsInChildren<AudioSource>(true)) source.Stop();
                UnityEngine.Object.DestroyImmediate(fixture);
            }
            if (original != null) Check(QuadAudio.Current == original, "Cleanup preserves the main audio service");
            report.finishedUtc = DateTime.UtcNow.ToString("O");
            report.passed = report.completed && report.assertions.Count > 0 && report.assertions.All(r => r.passed);
            string directory = Path.Combine(Path.GetDirectoryName(Application.dataPath), "Diagnostics", "2026-11-29-QuadAudio");
            Directory.CreateDirectory(directory);
            File.WriteAllText(Path.Combine(directory, "checks.json"), JsonUtility.ToJson(report, true));
            Debug.Log("[QuadAudioChecks] " + (report.passed ? "PASS" : "FAIL") + ": " +
                report.assertions.Count(r => r.passed) + "/" + report.assertions.Count + " assertions; checks.json saved.");
        }
        finally { running = false; }
    }

}
#endif
