# Quad environmental and gameplay audio

Added November 29, 2026 to `Assets/Scenes/QuadProjectAlexanderLau.unity`.

## Authored soundscape

`Quad Soundscape` owns 30 cue definitions and ten continuous 3D loops: six tree-wind zones, three bird zones, and breathing anchored to the visible mammoth. The existing CenterEyeAnchor AudioListener remains the sole active listener. No renderer, XR provider, package, Player setting, manifest, locomotion input, or gameplay rule was changed.

`Assets/Scripts/QuadAudio/QuadSoundscape.cs` defines the optional static `QuadAudio.Play(id, position, strength)` entry point and the scene service. Other scenes without the service remain silent. Effects use a bounded pool of 18 sources, a short same-cue duplicate guard, varied clip/pitch, and custom continuous rolloff ending at silence. Nearby effects and ambience respect the existing app-volume control. The service observes `RayBanMusicBridge.IsAssistantAudioActive` and the existing speech source: soundscape gain falls smoothly to 0.18 during Assistant interaction and recovers afterward. Playing Music reduces it to 0.55. It never starts/stops Music or voice services itself.

`QuadPlayerMovementAudio` observes the existing CharacterController, SmoothJump, and climb state. It emits surface-dependent steps every 0.8 metres, jump/landing feedback, and quiet contacts every 0.5 metres of movement relative to a ladder, suppressing idle, ladder, startup, teleport, and airborne footsteps. Surface queries use cached material/submesh data; the actual terrain collider is explicitly soft while paved surfaces default hard. Platform-relative displacement prevents platform motion from counting as walking. Brief zero-motion frames preserve partial strides; a real pause clears them.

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
- Default effects/ambience levels are both 0.65 in the manager, applied on top of per-cue/source gains. Loops have modest 24–26 m outer radii and continuous fade, not an audible proximity switch.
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
