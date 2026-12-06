# Quad environmental and gameplay audio

Added November 29, 2026 to `Assets/Scenes/QuadProjectAlexanderLau.unity`.

## Authored soundscape

`Quad Soundscape` owns 30 cue definitions and 22 continuous 3D loops: 13 wind zones along the campus routes, eight bird zones, and breathing anchored to the visible mammoth. The existing CenterEyeAnchor AudioListener remains the sole active listener. No renderer, XR provider, package, Player setting, manifest, locomotion input, or gameplay rule was changed.

`Assets/Scripts/QuadAudio/QuadSoundscape.cs` defines the optional static `QuadAudio.Play(id, position, strength)` entry point and the scene service. Other scenes without the service remain silent. Effects use a bounded pool of 18 sources, a short same-cue duplicate guard, varied clip/pitch, and custom continuous rolloff ending at silence. Nearby effects and ambience respect the existing app-volume control. The service observes `RayBanMusicBridge.IsAssistantAudioActive` and the existing speech source: soundscape gain falls smoothly to 0.18 during Assistant interaction and recovers afterward. Playing Music reduces it to 0.55. It never starts/stops Music or voice services itself.

`QuadPlayerMovementAudio` observes the existing CharacterController, SmoothJump, and climb state. It emits surface-dependent walking steps on a steady 0.55-second cadence (`secondsPerStep`), independent of controller travel speed. It retains jump/landing feedback and quiet contacts every 0.5 metres of movement relative to a ladder, suppressing idle, ladder, startup, teleport, and airborne footsteps. Surface queries use cached material/submesh data; the actual terrain collider is explicitly soft while paved surfaces default hard. Platform-relative displacement prevents platform motion from counting as walking. Brief zero-motion frames preserve the cadence; a real pause restarts it. Each emitted step sets a new deadline, so there is no catch-up burst after a stalled frame or rapid stop/start. The hidden `metresPerStep` field remains for serialized compatibility but no longer controls walking sounds; `AccumulatedStepDistance` is diagnostic only.

`QuadMammothAudio` observes the existing NavMesh movement and state transitions. Its footfalls follow actual travelled distance; pursuit/capture cues are guarded against repeated state frames. Breathing follows the visible mesh anchor, not the golden-donut map destination.

## Gameplay connections

| System | Cues and hooks |
| --- | --- |
| Archery | MetaStringInteraction draw/release, Arrow pickup/nock/impact, TargetRing score/bullseye |
| Block Snap | QuadPropAudio pickup/contact, SnapBlock accepted connection, EndSnap wall placement and completion |
| Parkour | PlayerParkourRespawn checkpoint/respawn, PortalTrigger teleport, ParkourTimerManager start/success/fail |
| Scavenger | DetectIfGrabbed paper pickup, PageNo page turns, SecretProgression discovery/chapter/completion |
| Alma Ring Toss | QuadPropAudio pickup on each spawned hoop, DetectScore score, RespawnHoop accepted first collision |
| Assistant interface | RayBanDisplayShell selection/back; RayBanMapBridge successful route and one-time arrival |

These are feedback additions only. Existing physics, puzzle conditions, references, and scene links remain intact. The six game interactions still use their established controller/hand controls.

## Assets and maintenance

- `Assets/QuadAudio/Clips/`: 34 mono WAVs. `Audio-Provenance.txt` documents original synthesis and reuse of the same user's farm sound sources. No third-party samples were downloaded.
- `Tools/QuadAudio/generate_sounds.py`: reproducible original game effects plus copying farm movement/nature WAVs; its farm source path is local to this workstation.
- `Assets/Editor/QuadAudioSetup.cs`: explicit, idempotent authoring command **ATLAS VR > Audio > Configure Quad soundscape**. Only use outside Play Mode in the main scene. It does not change project settings. Do not rerun after hand-tuning levels unless you intend to restore the authored defaults.
- Default effects/ambience levels are both 0.65 in the manager, applied on top of per-cue/source gains. Wind uses 0.045 source gain with an 8–100 m fade range; birds use 0.07 with an 8–140 m range. These quieter overlapping zones cover the main Quad, Whac-a-Mole, Mammoth Tag, Green Street, and western approach. Wind was previously 0.17 per source in isolated 26 m zones. Mammoth breathing remains 0.24 with its existing 3–24 m range.
- **ATLAS VR > Audio > Refresh campus wind and birds** updates only the nature source layout and references. It reuses existing named sources and preserves other loops, manager gains, effect cues, and gameplay wiring. Save the main scene after using it. The full Configure command shares these defaults but also configures the rest of the soundscape.
- December 6 movement-volume adjustment: soft/hard steps use 0.225/0.20 cue gain, jump uses 0.18, and soft/hard landings use 0.225/0.20. These are half the original gains (about -6 dB), preserving their relative balance and impact variation. Climbing, other game effects, ambience, and Assistant/Music ducking retain their previous levels. The authoring defaults and main scene should remain synchronized; do not halve the movement component's strength again.
- Avoid adding additional AudioListeners or changing shared Assistant volume behavior.

## Validation and recording

`Assets/Editor/QuadAudioChecks.cs` performs isolated muted playback, clip/reference, listener, rolloff, pool-bound, and simulated Assistant-priority checks. It writes `Diagnostics/2026-11-29-QuadAudio/checks.json`. It does not initiate microphone/cloud requests or complete physical gameplay.

`Assets/Editor/QuadAudioTourCapture.cs` and the Editor-only `QuadAudioTourTick` produce a chaptered 1280x720, 24 fps tour with actual mixed Unity audio. Movement runs in game Update; capture runs after the movement observer in LateUpdate. The recorder temporarily uses a monoscopic camera/listener and suspends the existing camera/input/display presentation only during Play Mode. It restores them at completion and never saves those temporary changes. Every manually demonstrated effect is labeled **Sound preview**. This is an automated Editor tour, not a headset recording or proof that all six games have been completed.

Capture output: `D:/Unity/Builds/QuadAudioTour-20261129/`. The final report records distances, emitted cues, audio sample count and peaks. Standalone Quest 3 listening and physical gameplay checks remain pending; do not treat Editor audio checks as device acceptance.

### Completed November 29 validation

- 108/108 automated assertions passed, including muted playback, monotonic distance falloff, Assistant duck/recovery, bounded effect sources, prop setup, and pickup repeat suppression.
- Isolated climbing check passed: two contact cues during ladder movement, none after stopping or teleporting, and no ordinary walking cues on the ladder. Evidence: `Diagnostics/2026-11-29-QuadAudio/climbing-check.json`.
- Final video: `D:/Unity/Builds/QuadAudioTour-20261129/final/Quad-Audio-Tour.mp4`. Eight chapters, 4,379 frames, 182.46 seconds, 221.74 metres of capsule walking, and 300 emitted cue events. Stereo 48 kHz audio retains captured gain without normalization; peak 0.14481 and no clipping. Full video/audio decode and synchronization checks passed in `final/verification.json`.
- Play Mode stopped; main scene saved and clean, one active AudioListener, no temporary capture/test roots, and no Console errors or exceptions at final inspection. Scoped whitespace checks passed.
- No connected headset was returned by the current device query. Physical controller/hand gameplay and standalone Quest listening remain unverified.

### December 6 listening feedback and follow-up

- The user reported that reopening HelloWorldVR restored all sound. The original transient silence was not reproduced or attributed to a confirmed cause; no global volume reset or speculative listener/rig change was made.
- Replaced distance-based walking steps with a fixed cadence and expanded nature coverage at lower gains, retaining the earlier quieter movement cues and existing Assistant/Music ducking.
- `Assets/Editor/QuadAudioRefinementChecks.cs` supplies focused simulated movement and ambience checks. These automated results are separate from the user-confirmed Quest 3 listening result below.
- December 6 follow-up Editor validation passed 31/31 assertions. Slow (0.75 m/s) and fast (6 m/s) simulated walking each produced six steps in the same interval, spaced 0.550–0.567 seconds apart. Idle, airborne movement, teleports, and passive platform travel emitted no walking steps; both surface cue selections and loop re-enable passed.
- Actual Unity falloff curves gave nonzero wind and bird coverage at all 259 waypoint nodes. Sampling those nodes and a 5 m campus grid found a summed wind gain peak of 0.07718307 before the unchanged manager gain, below half the former 0.17 single-source peak. This is a gain/coverage check, not an acoustic loudness measurement.
- The saved scene delta retains all existing objects and changes only the movement cadence, nature-source positions/gains/falloff, and soundscape child/source references; 12 new nature-source objects were added. Unrelated serialization of existing gameplay defaults was restored to its prior text.
- Android build `Quad-SteadySteps-QuieterAmbience-Private.apk` succeeded with 0 errors and 13 warnings in 4m15s. Installed over HelloWorldVR on the connected Quest 3, preserving app data, and launched on December 6. Installed APK SHA-256 matched the local artifact; the captured launch log contained no matched fatal, native-crash, or FMOD startup failure. The user subsequently accepted the revised footsteps and ambience on Quest 3 as good enough for publication. This acceptance covers the requested audio changes, not exhaustive gameplay testing. Private build/log/check evidence is under `D:/Unity/Builds/QuadAudioRefinement-20261206/`; do not publish raw device logs or the private APK.
