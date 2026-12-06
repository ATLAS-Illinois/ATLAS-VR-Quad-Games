using System;
using System.Collections.Generic;
using UnityEngine;

[Serializable]
public sealed class QuadSoundCue
{
    public string id;
    public AudioClip[] clips;
    [Range(0f, 1f)] public float volume = .25f;
    public float near = 1.5f, far = 18f;
    public bool spatial = true;
    [Range(0f, .2f)] public float pitchVariation = .06f;
}

/// <summary>Optional scene-owned sound service. Other scenes remain silent when it is absent.</summary>
public static class QuadAudio
{
    public static QuadSoundscape Current { get; internal set; }
    public static event Action<string, Vector3, float> Played;
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void Reset() { Current = null; Played = null; }
    public static void Play(string cue, Vector3 position, float strength = 1f)
    {
        if (Current != null && Current.isActiveAndEnabled && Current.Emit(cue, position, strength))
            Played?.Invoke(cue, position, strength);
    }
}

/// <summary>Quiet positional ambience and bounded effect voices; reuses the rig listener.</summary>
[DisallowMultipleComponent]
public sealed class QuadSoundscape : MonoBehaviour
{
    public QuadSoundCue[] cues = Array.Empty<QuadSoundCue>();
    public AudioSource[] ambience = Array.Empty<AudioSource>();
    public RayBanMusicBridge music;
    public AudioSource assistantSpeaker;
    [Range(0f, 1f)] public float effectsLevel = .65f;
    [Range(0f, 1f)] public float ambienceLevel = .65f;
    const int VoiceCount = 18;
    readonly Dictionary<string, QuadSoundCue> lookup = new Dictionary<string, QuadSoundCue>();
    readonly Dictionary<string, float> lastPlayed = new Dictionary<string, float>();
    AudioSource[] voices;
    float[] levels, loopLevels;
    float duck = 1f;
    int nextVoice;
    public float CurrentDucking => duck;
    public int VoiceCapacity => VoiceCount;

    void Awake()
    {
        foreach (var cue in cues)
            if (cue != null && !string.IsNullOrEmpty(cue.id)) lookup[cue.id] = cue;
        voices = new AudioSource[VoiceCount]; levels = new float[VoiceCount];
        for (int i = 0; i < VoiceCount; i++)
        {
            var child = new GameObject("Effect voice " + (i + 1));
            child.transform.SetParent(transform, false);
            voices[i] = child.AddComponent<AudioSource>();
            voices[i].playOnAwake = false;
            voices[i].dopplerLevel = 0f;
            voices[i].priority = 96;
        }
        loopLevels = new float[ambience.Length];
        for (int i = 0; i < ambience.Length; i++)
            if (ambience[i]) loopLevels[i] = ambience[i].volume;
    }

    void OnEnable()
    {
        if (QuadAudio.Current != null && QuadAudio.Current != this) { enabled = false; return; }
        QuadAudio.Current = this;
        lastPlayed.Clear();
        for (int i = 0; i < ambience.Length; i++)
        {
            var source = ambience[i];
            if (!source || !source.clip) continue;
            source.volume = loopLevels[i] * ambienceLevel;
            source.time = UnityEngine.Random.value * source.clip.length;
            source.Play();
        }
    }

    void Update()
    {
        bool speech = (music != null && music.IsAssistantAudioActive) ||
                      (assistantSpeaker != null && assistantSpeaker.isPlaying);
        float target = speech ? .18f : music != null && music.IsPlaying ? .55f : 1f;
        duck = Mathf.MoveTowards(duck, target, Time.unscaledDeltaTime * (target < duck ? 5f : 1.6f));
        for (int i = 0; i < ambience.Length; i++)
            if (ambience[i]) ambience[i].volume = loopLevels[i] * ambienceLevel * duck;
        for (int i = 0; i < voices.Length; i++)
            if (voices[i].isPlaying) voices[i].volume = levels[i] * effectsLevel * duck;
    }

    public bool Emit(string id, Vector3 position, float strength)
    {
        if (voices == null || string.IsNullOrEmpty(id) || !lookup.TryGetValue(id, out var cue) ||
            cue.clips == null || cue.clips.Length == 0 || float.IsNaN(strength)) return false;
        // Reject accidental same-frame trigger fan-out without throttling walking cadence.
        float now = Time.unscaledTime;
        if (lastPlayed.TryGetValue(id, out var when) && now - when < .035f) return false;
        AudioClip clip = cue.clips[UnityEngine.Random.Range(0, cue.clips.Length)];
        if (!clip) return false;
        lastPlayed[id] = now;
        int slot = nextVoice;
        for (int i = 0; i < voices.Length; i++)
        {
            int candidate = (nextVoice + i) % voices.Length;
            if (!voices[candidate].isPlaying) { slot = candidate; break; }
        }
        nextVoice = (slot + 1) % voices.Length;
        var source = voices[slot]; source.Stop();
        source.transform.position = position;
        source.clip = clip; source.loop = false;
        source.spatialBlend = cue.spatial ? 1f : 0f;
        source.pitch = 1f + UnityEngine.Random.Range(-cue.pitchVariation, cue.pitchVariation);
        SetFalloff(source, cue.near, cue.far);
        levels[slot] = cue.volume * Mathf.Clamp(strength, 0f, 1.4f);
        source.volume = levels[slot] * effectsLevel * duck;
        source.Play(); return true;
    }

    public static void SetFalloff(AudioSource source, float near, float far)
    {
        source.minDistance = Mathf.Max(.1f, near);
        source.maxDistance = Mathf.Max(source.minDistance + 1f, far);
        float n = source.minDistance / source.maxDistance, span = 1f - n;
        source.SetCustomCurve(AudioSourceCurveType.CustomRolloff, new AnimationCurve(
            new Keyframe(0f, 1f), new Keyframe(n, 1f),
            new Keyframe(n + span * .32f, .62f, -1.4f / span, -1.4f / span),
            new Keyframe(n + span * .65f, .19f, -1f / span, -1f / span), new Keyframe(1f, 0f)));
        source.rolloffMode = AudioRolloffMode.Custom;
    }

    void OnDisable()
    {
        if (QuadAudio.Current == this) QuadAudio.Current = null;
        if (voices != null) foreach (var source in voices) if (source) source.Stop();
        foreach (var source in ambience) if (source) source.Stop();
    }
}
