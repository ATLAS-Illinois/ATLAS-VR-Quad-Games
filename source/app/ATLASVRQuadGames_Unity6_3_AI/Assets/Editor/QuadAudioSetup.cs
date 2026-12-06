using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.SceneManagement;

/// <summary>Explicit, idempotent authoring for the main Quad scene only.</summary>
public static class QuadAudioSetup
{
    const string ClipPath = "Assets/QuadAudio/Clips/";
    const string ScenePath = "Assets/Scenes/QuadProjectAlexanderLau.unity";
    [MenuItem("ATLAS VR/Audio/Configure Quad soundscape")]
    public static void Apply()
    {
        var scene = SceneManager.GetActiveScene();
        if (Application.isPlaying || scene.path != ScenePath)
            throw new InvalidOperationException("Open the main Quad scene outside Play Mode.");
        var all = scene.GetRootGameObjects().SelectMany(r => r.GetComponentsInChildren<Transform>(true)).ToArray();
        var player = all.First(t => t.name == "OVRPlayerController").gameObject;
        var mammoth = all.First(t => t.name == "Mammoth Model").gameObject;
        var listeners = all.Select(t => t.GetComponent<AudioListener>()).Where(a => a && a.enabled && a.gameObject.activeInHierarchy).ToArray();
        if (listeners.Length != 1) throw new InvalidOperationException("Expected the existing single active rig listener.");

        foreach (string guid in AssetDatabase.FindAssets("t:AudioClip", new[]{"Assets/QuadAudio/Clips"}))
        {
            string path = AssetDatabase.GUIDToAssetPath(guid);
            var importer = (AudioImporter)AssetImporter.GetAtPath(path);
            var settings = importer.defaultSampleSettings;
            bool loop = path.Contains("Orchard") || path.Contains("Breathing");
            var load = loop ? AudioClipLoadType.CompressedInMemory : AudioClipLoadType.DecompressOnLoad;
            var format = loop ? AudioCompressionFormat.Vorbis : AudioCompressionFormat.PCM;
            if (settings.loadType == load && settings.compressionFormat == format &&
                Mathf.Approximately(settings.quality, .7f) && settings.preloadAudioData && importer.forceToMono) continue;
            settings.loadType = load;
            settings.compressionFormat = format;
            settings.quality = .7f;
            settings.preloadAudioData = true;
            importer.defaultSampleSettings = settings; importer.forceToMono = true;
            importer.SaveAndReimport();
        }

        GameObject root = scene.GetRootGameObjects().FirstOrDefault(g => g.name == "Quad Soundscape");
        if (!root) { root = new GameObject("Quad Soundscape"); Undo.RegisterCreatedObjectUndo(root, "Add Quad sounds"); }
        var manager = GetOrAdd<QuadSoundscape>(root);
        Undo.RecordObject(manager, "Configure Quad sounds");
        manager.music = all.Select(t => t.GetComponent<RayBanMusicBridge>()).FirstOrDefault(c => c);
        manager.assistantSpeaker = all.Where(t => t.name == "Voice").Select(t => t.GetComponent<AudioSource>()).FirstOrDefault(c => c);
        manager.effectsLevel = .65f; manager.ambienceLevel = .65f;
        var cues = new List<QuadSoundCue>();
        // Movement cues are half their original gain after user listening feedback.
        Cue("step_soft", .225f, 8f, false, "Soft Step 1", "Soft Step 2", "Soft Step 3");
        Cue("step_hard", .2f, 8f, false, "Hard Step 1", "Hard Step 2", "Hard Step 3");
        Cue("jump", .18f, 8f, false, "Jump Push");
        Cue("land_soft", .225f, 10f, false, "Soft Landing");
        Cue("land_hard", .2f, 10f, false, "Hard Landing");
        Cue("bow_draw", .35f, 7f, true, "Bow Draw"); Cue("bow_nock", .25f, 7f, true, "Bow Nock");
        Cue("bow_release", .42f, 18f, true, "Bow Release"); Cue("arrow_hit", .4f, 30f, true, "Arrow Impact");
        Cue("block_snap", .32f, 12f, true, "Block Snap"); Cue("ring_hit", .28f, 14f, true, "Ring Impact");
        Cue("paper", .24f, 5f, true, "Paper Rustle");
        Cue("mammoth_step", .48f, 30f, true, "Mammoth Step"); Cue("mammoth_call", .40f, 35f, true, "Mammoth Call");
        Cue("mammoth_capture", .32f, 15f, true, "Mammoth Capture");
        Cue("portal", .27f, 15f, true, "Portal"); Cue("respawn", .24f, 10f, false, "Respawn");
        Cue("score", .20f, 15f, false, "Score"); Cue("celebration", .23f, 15f, false, "Celebration");
        Cue("checkpoint", .21f, 15f, false, "Checkpoint"); Cue("discovery", .20f, 15f, false, "Discovery");
        Cue("timer_start", .20f, 15f, false, "Timer Start"); Cue("timer_fail", .18f, 15f, false, "Timer Fail");
        Cue("ui_select", .16f, 5f, false, "UI Select"); Cue("ui_back", .15f, 5f, false, "UI Back");
        Cue("navigation_start", .19f, 5f, false, "Navigation Start"); Cue("arrival", .22f, 5f, false, "Arrival");
        Cue("pickup", .18f, 6f, true, "Bow Nock"); Cue("prop_impact", .26f, 10f, true, "Block Snap");
        Cue("climb", .24f, 6f, false, "Hard Step 1", "Hard Step 2", "Hard Step 3");
        manager.cues = cues.ToArray();

        var loops = ConfigureCampusAmbience(root.transform, manager.ambience);
        Vector3 mammothCenter = VisibleCenter(mammoth); mammothCenter.y = Mathf.Clamp(mammothCenter.y, 1.8f, 4f);
        var breathing = Loop(mammoth.transform, "Mammoth Breathing", mammothCenter, "Mammoth Breathing", .24f, 3f, 24f);
        if (!loops.Contains(breathing)) loops.Add(breathing);
        manager.ambience = loops.ToArray();

        var footsteps = GetOrAdd<QuadPlayerMovementAudio>(player);
        Undo.RecordObject(footsteps, "Connect Quad footsteps");
        footsteps.character = player.GetComponent<CharacterController>();
        footsteps.secondsPerStep = .55f;
        footsteps.jump = player.GetComponent<SmoothJump>(); footsteps.climb = player.GetComponent<PlayerClimbController>();
        // Actual scene terrain collider is lawn; paved planes keep the hard default.
        footsteps.softSurfaces = all.Where(t => t.name == "Terrain Collider").Select(t => t.GetComponent<Collider>()).Where(c => c).ToArray();
        var mammothAudio = GetOrAdd<QuadMammothAudio>(mammoth);
        Undo.RecordObject(mammothAudio, "Connect mammoth sounds");
        mammothAudio.agent = mammoth.GetComponent<NavMeshAgent>(); mammothAudio.soundOrigin = breathing.transform;
        // Two legacy assemblies contain NavMeshMovement; bind the actual Scripts component, not the unused one.
        var mammothSO = new SerializedObject(mammothAudio);
        mammothSO.FindProperty("movement").objectReferenceValue = mammoth.GetComponents<MonoBehaviour>().First(c => c && c.GetType().Name == "NavMeshMovement" && c.GetType().Assembly.GetName().Name == "Scripts");
        mammothSO.ApplyModifiedProperties();
        foreach (var snap in all.Select(t => t.GetComponent<SnapBlock>()).Where(s => s && s.GetComponent<Rigidbody>()))
        {
            var prop = GetOrAdd<QuadPropAudio>(snap.gameObject);
            Undo.RecordObject(prop, "Connect block handling sounds");
            prop.body = snap.GetComponent<Rigidbody>();
            prop.grabbable = snap.GetComponent<Oculus.Interaction.Grabbable>();
            if (!prop.grabbable) prop.grabbable = snap.GetComponentInChildren<Oculus.Interaction.Grabbable>(true);
            prop.playPickup = prop.playImpact = true; prop.strength = .55f;
            EditorUtility.SetDirty(prop);
        }
        EditorUtility.SetDirty(manager); EditorUtility.SetDirty(footsteps); EditorUtility.SetDirty(mammothAudio);
        EditorSceneManager.MarkSceneDirty(scene);
        Debug.Log("[QuadAudio] Authored " + cues.Count + " cue types, " + loops.Count + " ambient sources; existing rig/listener retained.");

        void Cue(string id, float volume, float far, bool spatial, params string[] names)
        { cues.Add(new QuadSoundCue { id=id, volume=volume, near=1.5f, far=far, spatial=spatial, clips=names.Select(Clip).ToArray(), pitchVariation=spatial?.055f:.025f }); }
    }

    // Refresh only the requested nature ambience, retaining existing cue gains,
    // the mammoth source, custom loops, rig wiring and gameplay components.
    [MenuItem("ATLAS VR/Audio/Refresh campus wind and birds")]
    public static void RefreshCampusAmbience()
    {
        var scene = SceneManager.GetActiveScene();
        if (Application.isPlaying || scene.path != ScenePath)
            throw new InvalidOperationException("Open the main Quad scene outside Play Mode.");
        var root = scene.GetRootGameObjects().FirstOrDefault(g => g.name == "Quad Soundscape");
        var manager = root ? root.GetComponent<QuadSoundscape>() : null;
        if (!manager) throw new InvalidOperationException("The main scene needs its existing Quad Soundscape.");
        // Check the two assets before recording any changes.
        Clip("Orchard Wind"); Clip("Orchard Birds");
        Undo.RecordObject(manager, "Spread campus nature ambience");
        manager.ambience = ConfigureCampusAmbience(root.transform, manager.ambience).ToArray();
        EditorUtility.SetDirty(manager);
        EditorSceneManager.MarkSceneDirty(scene);
        Debug.Log("[QuadAudio] Refreshed campus wind and birds; preserved other soundscape settings and sources.");
    }

    static List<AudioSource> ConfigureCampusAmbience(Transform root, AudioSource[] existing)
    {
        var loops = new List<AudioSource>();
        if (existing != null)
            foreach (var source in existing)
                if (source && !(source.transform.parent == root && IsCampusNatureSource(source.name)) && !loops.Contains(source))
                    loops.Add(source);

        // Authored against the scene's walkway graph: the main north/south Quad,
        // Whac-a-Mole, Mammoth Tag, Green Street and the long western approach.
        // The former 25-26 m tree-centered zones left most of these routes silent.
        Vector2[] windPositions = {
            new Vector2(-30f, -225f), new Vector2(42f, -225f),
            new Vector2(7f, -160f), new Vector2(-25f, -85f),
            new Vector2(40f, -105f), new Vector2(8f, -15f),
            new Vector2(-15f, 65f), new Vector2(95f, 85f),
            new Vector2(5f, 207f), new Vector2(-95f, -180f),
            new Vector2(-215f, -190f), new Vector2(-325f, -190f),
            new Vector2(-80f, 145f)
        };
        Vector2[] birdPositions = {
            new Vector2(10f, -222f), new Vector2(-20f, -85f),
            new Vector2(15f, 15f), new Vector2(90f, 85f),
            new Vector2(5f, 205f), new Vector2(-170f, -185f),
            new Vector2(-320f, -190f), new Vector2(-80f, 145f)
        };
        // Lower individual gains compensate for smooth overlap between zones.
        // Wind's combined gain on the walkway network stays below half the old
        // single-zone peak (.17), instead of making broad coverage louder.
        for (int i = 0; i < windPositions.Length; i++)
        {
            var at = windPositions[i];
            loops.Add(Loop(root, "Tree wind " + (i + 1), new Vector3(at.x, 3.5f, at.y),
                "Orchard Wind", .045f, 8f, 100f));
        }
        for (int i = 0; i < birdPositions.Length; i++)
        {
            var at = birdPositions[i];
            loops.Add(Loop(root, "Birds " + (i + 1), new Vector3(at.x, 4.5f, at.y),
                "Orchard Birds", .07f, 8f, 140f));
        }
        return loops;
    }

    static bool IsCampusNatureSource(string name)
    {
        string suffix = name.StartsWith("Tree wind ", StringComparison.Ordinal) ? name.Substring(10) :
                        name.StartsWith("Birds ", StringComparison.Ordinal) ? name.Substring(6) : null;
        return suffix != null && int.TryParse(suffix, out int number) && number > 0;
    }

    static AudioSource Loop(Transform parent, string name, Vector3 world, string clip, float volume, float near, float far)
    {
        Transform node = parent.Find(name);
        if (!node) { var go = new GameObject(name); Undo.RegisterCreatedObjectUndo(go, "Add Quad ambience"); node = go.transform; node.SetParent(parent, false); }
        Undo.RecordObject(node, "Place Quad ambience"); node.position = world;
        var source = GetOrAdd<AudioSource>(node.gameObject); Undo.RecordObject(source, "Configure Quad ambience");
        source.clip = Clip(clip); source.volume = volume; source.loop = true; source.playOnAwake = false;
        source.spatialBlend = 1f; source.dopplerLevel = 0f; source.priority = 160;
        QuadSoundscape.SetFalloff(source, near, far);
        EditorUtility.SetDirty(source);
        return source;
    }
    static T GetOrAdd<T>(GameObject go) where T:Component
    { var existing = go.GetComponent<T>(); return existing ? existing : Undo.AddComponent<T>(go); }
    static AudioClip Clip(string name) => AssetDatabase.LoadAssetAtPath<AudioClip>(ClipPath+name+".wav") ?? throw new InvalidOperationException("Missing sound "+name);
    static Vector3 VisibleCenter(GameObject root)
    {
        var renderers=root.GetComponentsInChildren<Renderer>().Where(r=>r.enabled && !(r is ParticleSystemRenderer)).ToArray();
        if (renderers.Length==0) return root.transform.position;
        Bounds b=renderers[0].bounds; foreach(var r in renderers.Skip(1)) b.Encapsulate(r.bounds);
        return b.center;
    }
}
