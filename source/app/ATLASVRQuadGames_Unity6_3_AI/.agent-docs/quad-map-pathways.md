# Quad map and pathways

Updated 2026-10-25 for `Assets/Scenes/QuadProjectAlexanderLau.unity`.

Maps uses an overhead image of the authored virtual scene and an offline waypoint graph. The virtual scene is the coordinate authority; real campus geography and GPS are not used. This is visual guidance only: it does not move the player or change locomotion.

## Assets and presentation

- `Assets/Resources/Quad_WaypointMap.asset` contains the scene path, map bounds, conservative building footprints, 259 nodes, 263 undirected connections and 19 named destinations.
- `Assets/Art/RayBanDisplay/Maps/QuadOverhead.png` is the baked scene image. Its world bounds are X = -450 to 180 and Z = -340 to 250. Tree canopies, display UI and elevated parkour renderers were temporarily hidden for capture and restored afterward.
- `Assets/Resources/Map_Settings.asset` remains the existing landmark registry. Its 19 names and ordering are preserved; Alma Mater's position was subsequently corrected together with its route endpoint. Destination names match the waypoint map exactly.
- `QuadOverheadMapGraphic` renders a north-up view that automatically fits the route or selected destination with the player. The route is cyan, the player is blue and the destination is gold. The existing four Maps controls and Back gesture remain in the feature-screen navigation.

The view is a static image with live overlays, avoiding a continuously rendering map camera. Changes to scene geometry do not automatically update the baked image or waypoint connections.

## Path construction and runtime guidance

The authored graph follows primary walkway centerlines and checked grass/perimeter branches to landmark approaches. All connections use supported ground and body-clearance checks. Conservative building footprints also reject crossings through visible buildings whose proximity scripts may disable their colliders. Existing Mammoth NavMesh data was not changed. NavMesh-proposed detours were accepted only after separate scene-physics checks; runtime routing uses the saved graph.

`QuadWaypointMap` stores the data, `QuadWaypointRouter` computes and tracks guidance, and `RayBanMapBridge` adapts the existing `VRMapNavigator` selection and player references. Dijkstra search chooses a route on the authored graph. This does not guarantee the shortest possible walk through the continuous scene, and the network is not a randomly sampled PRM.

At route start, the router projects the player onto supporting ground and checks candidate connections within 24 meters of graph nodes. These connections require ground support, capsule clearance and building-footprint clearance. If none is usable, Maps asks the user to move closer to a walkway; it does not draw a direct line through obstacles. The active scene must match the map asset's scene path.

Progress advances sequentially along route segments. Maps shows remaining route distance and guides toward the next segment. Arrival requires being within 1.6 meters horizontally of the approach point, within 1.25 meters vertically and within the final 3 meters of route distance. Moving more than 4 meters off the current route, backtracking sufficiently, or jumping more than 12 meters triggers recalculation, throttled to once every 2 seconds. Selecting another destination, ending guidance or leaving Maps clears the route.

Some approach points intentionally differ from registry centers: the Lincoln statues use clear ground beside their bases, the respawn target is adjusted beside its platform, and Illini Union uses (-20, 0, 85.5) to avoid a tree root. Alma Mater's registry and route endpoint now share a clear ground approach beside its visible base. Building targets are exterior approaches, not verified entrances. Parkour ends at its ground-level entrance; it does not guide through the elevated course.

The map, routing and location tracking are entirely local to the Unity scene. They require no phone, room pairing, hotspot, external map service or AI request.

## Validation and limits

The initial implementation checks on 2026-10-25, before the Alma Mater correction below, are recorded under `Diagnostics/2026-10-25-RayBanUI/`:

- `waypoint-synthetic-checks.txt`: 19 passing checks for route progression and lifecycle behavior using injected route geometry.
- `waypoint-asset-checks.txt`: 25 passing checks for asset integrity and graph connectivity to all 19 destinations from the common respawn point.
- The initial spatial run had 57 passing checks covering live-scene player connectors, simulated walking to arrival and End cleanup for all 19 destinations, as recorded in the initial verification summary. `waypoint-spatial-checks.txt` now contains the later live-session retest described below.
- `waypoint-ui-geometry-checks.txt`: 12 passing checks for projection, texture registration, viewport stability, clipping, preview cloning and the uGUI mesh limit.
- `waypoint-play-checks.txt`: all 19 routes started from the live Editor player position; map and text populated without overflow. Existing directional navigation/activation handlers, selection wrap, End and close cleanup passed. This invokes the same handlers as gestures, without claiming a physical hand test.
- `android-script-check.txt`: 47 Android player script assemblies compiled successfully. Existing obsolete-API and empty-test-assembly warnings remain; no new map compilation errors. This is script compilation, not an APK build or installation.
- `quad-map-route-preview.png`: isolated rendering of the actual Maps Canvas during Play Mode, visually inspected for route/marker alignment and legible controls. Play Mode was stopped afterward.

At the end of that initial implementation, Editor state was idle, out of Play Mode, with a clean scene and zero Console errors. Existing telemetry-consent, duplicate-EventSystem, unsupported local-dimming and Unity-account warnings remained outside that change. `waypoint-verification-summary.json` records those checks and preservation hashes.

These checks do not establish physical Quest walking, optical gesture operation, standalone performance, or every possible starting position. The spatial check simulates positions without moving the actual player. The user subsequently reported that Maps worked, but identified Alma Mater's incorrect destination. During the initial implementation, scene, existing landmark registry and Mammoth NavMesh files were hash-checked unchanged; prefab differences were confined to the Maps branch and its feature-screen references. The subsequent coordinate correction intentionally changes the registry and waypoint assets.

## Alma Mater correction, 2026-10-25

Alma Mater's original parent pivot was displaced from the rendered statue. Both its registry entry and waypoint node 233 now use (-19.391598, 0.05, -68.97718), 1.5 meters south of the visible `polySurface17` base bounds. Its sole edge, index 237, was replaced with an approximately 8.05-meter connection to existing node 241, rather than retaining the old branch to node 148. Node/edge counts, the other destination bindings, scene geometry and gameplay interactions are preserved.

`Diagnostics/2026-10-25-RayBanUI/alma-correction-plan.json` records the measured base bounds, corrected endpoint and connector target. The new connector passed ground sampling at 0.4-meter intervals and body-clearance checks using a 0.3-meter capsule radius and sweeps. The diagnostic authoring generator no longer adds the old 3.5-meter X offset to Alma Mater's registry position.

Post-correction validation passed all 25 asset/graph checks and Alma's supported connector, monotonic simulated walking/arrival (65 samples), and route cleanup. The current navigator read the corrected registry and the active Alma route was recalculated and verified to terminate at that same point. `quad-map-alma-corrected.png` shows the actual updated Maps UI. All 18 other graph routes matched the original Alma-branch baseline. Saved scene, rig prefab, NavMesh, overhead image and both asset GUID files were unchanged; only Alma's registry position, node 233 and edge 237 changed in the two data assets.

The broad live spatial retest returned 56 passes and one Mammoth Tag distance-monotonicity failure, although arrival succeeded. An in-memory clone restoring the original Alma branch produced the identical full Mammoth simulation trace in the same physics frame. This separate existing behavior was not changed by the Alma correction. Evidence: `alma-correction-validation.txt`, `alma-correction-spatial-live-checks.txt` and `alma-baseline-comparison.txt`. The Console contained zero errors and the five existing warnings. The user's Play session remained running and the scene stayed clean. Physical headset arrival and a rebuilt standalone APK remain unverified for this correction.

The network assumes the checked static environment. Runtime connector checks do not provide continuous obstacle avoidance along every saved edge, and moving obstacles do not cause automatic route repair. There is no shortest-path guarantee beyond the authored graph. Routes are ground-level approaches; elevated gameplay courses and indoor room navigation are outside the map's scope.

## Maintenance

After moving buildings, landmarks, trees, pathways or obstacles, update the affected registry entry if necessary, its waypoint approach, graph connections and building footprints. Re-bake the overhead image using the same world bounds, or update the bounds alongside the image. Re-run asset, progression and spatial checks before testing the changed routes in Play Mode and on Quest.

Preserve the existing Mammoth NavMesh and gameplay components while authoring guidance. Do not interpret a scene-level NavMesh reference or a successful endpoint check as proof that an entire new route is traversable. Rebuild and install the APK to deliver saved map changes to standalone Quest.
