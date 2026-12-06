# Whack-a-mole integration

Integrated December 6, 2026 from teammate commit `a595b86` (merged upstream by `011bdb2`). The main campus is still `Assets/Scenes/QuadProjectAlexanderLau.unity` in Unity 6000.3.15f1. The separate `WhacAMole` and `QuadProjectHansujaYalavarthi` scenes and their original assets are retained.

## Playing in the campus

- Find the whack-a-mole table at approximately **(36.5, 0, -114.4)**. `SnapToGround` adjusts its height at runtime.
- Stand within four metres of the table and press **A** to start. The game stays idle elsewhere in the campus.
- Use the controller grips to pick up the hammers from their stands. Hit normal nuts, avoid bombs, and collect power-up acorns as they become available.
- Missing nuts or hitting bombs costs lives. Levels expand the board and increase difficulty. After game over, wait a second and press A near the table to restart at the reached level with reset stats.
- The accepted start/restart press is consumed for jumping during that frame only. Normal A-button jumping is preserved elsewhere and while a run is active.

The game uses the existing OVR player and hand anchors. It does not introduce another player rig or AudioListener. Editor scene rebuilding is restricted to the standalone `WhacAMole` scene, not the integrated campus. The existing Assistant's six-game guide and 19-landmark map are unchanged; whack-a-mole is currently reached by walking to its table.

## Merge and preservation

The teammate's Mammoth Tag reset/collision changes were merged alongside the new game. The main scene retains the disabled decorative mammoth wireframe, Vulkan/Oculus settings with Optimize Buffer Discards off, the existing XR Assistant, map routes, and Directional Light shadow strength **0.4** (light intensity **1**).

The `Quad Soundscape` root and all existing gameplay cues are retained. Walking, jumping, and landing cue gains were halved in both the authored scene and `QuadAudioSetup`: soft step 0.225, hard step 0.20, jump 0.18, soft landing 0.225, hard landing 0.20. Other cue gains and global effects/ambience levels are unchanged.

## Validation entry points

- `QuadWhackIntegrationChecks.RunBatch`: main-scene wiring and simulated Editor Play Mode gameplay checks, with results in `Diagnostics/2026-12-06-QuadIntegration`.
- `QuadIntegrationBuild.BuildAndroid`: explicit Android build of the integrated main scene. Set `QUAD_VALIDATION_APK` to a private local output path. This does not modify the shared build scene list.

Tests that simulate trigger contacts or game events establish code/event flow, not physical controller reach, comfort, haptics, or headset audibility. Recheck those on Quest 3. Locally configured APKs may contain prototype service credentials and must remain private; Git publication excludes those credentials.

December 6 Editor run: **47/47 integration checks and 108/108 audio checks passed**. The actual board and instruction signs were captured in an Editor spectator-camera render. Play Mode was stopped afterward; the test-only service deactivation and simulated gameplay were not saved. No Quest was connected for this run.

The integrated campus also built successfully for Android/IL2CPP with **0 errors and 14 warnings**. The private local APK was not installed or run on a headset during this validation.
