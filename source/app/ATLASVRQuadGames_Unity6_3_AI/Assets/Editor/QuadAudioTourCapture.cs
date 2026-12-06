#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Unity.Collections;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
using Object = UnityEngine.Object;

/// <summary>
/// Editor-only, chaptered audio demonstration. No authored scene or project setting is saved.
/// Start after entering Play Mode. Movement uses the existing CharacterController;
/// game effects invoked for illustration are visibly identified as sound previews.
/// </summary>
public static class QuadAudioTourCapture
{
    static Recording recording;
    public static bool IsRecording => recording != null;
    public static string Status { get; private set; } = "Idle";

    public static void StartCapture(string outputDirectory, int maximumChapters = 0)
    {
        if (recording != null) throw new InvalidOperationException("A Quad audio tour is already recording.");
        if (!EditorApplication.isPlaying || EditorApplication.isCompiling)
            throw new InvalidOperationException("Enter Play Mode and finish compilation before recording.");
        if (SceneManager.GetActiveScene().path != "Assets/Scenes/QuadProjectAlexanderLau.unity")
            throw new InvalidOperationException("The integrated QuadProjectAlexanderLau scene must be open.");
        recording = new Recording(Path.GetFullPath(outputDirectory), maximumChapters);
        try
        {
            recording.Begin();
            Status = "Recording";
            EditorApplication.playModeStateChanged += OnPlayState;
        }
        catch (Exception ex) { Finish(ex); throw; }
    }

    public static void StopCapture()
    {
        if (recording != null) Finish(new OperationCanceledException("Recording stopped before completion."));
    }

    static void Tick()
    {
        if (recording == null || EditorApplication.isCompiling || EditorApplication.isPaused) return;
        try { if (recording.Frame()) Finish(null); }
        catch (Exception ex) { Finish(ex); Debug.LogException(ex); }
    }

    static void MoveTick()
    {
        if (recording == null || EditorApplication.isPaused) return;
        try { recording.MoveFrame(); }
        catch (Exception ex) { Finish(ex); Debug.LogException(ex); }
    }

    static void OnPlayState(PlayModeStateChange state)
    {
        if (state == PlayModeStateChange.ExitingPlayMode) StopCapture();
    }

    static void Finish(Exception error)
    {
        EditorApplication.playModeStateChanged -= OnPlayState;
        var take = recording;
        recording = null;
        if (take == null) return;
        bool success = false;
        try { success = take.Finish(error); }
        finally { take.Dispose(); Status = success ? "Complete" : "Failed: see tour.json"; }
    }

    [Serializable] sealed class ChapterMark
    {
        public string title, destination, note;
        public float startSeconds, endSeconds;
        public Vector3 nearPosition, farPosition;
        public float nearSourceDistance, farSourceDistance;
        public float walkedMetres;
    }
    [Serializable] sealed class CueMark
    {
        public string cue;
        public float seconds, strength;
        public Vector3 position;
        public bool preview;
    }
    [Serializable] sealed class CaptureReport
    {
        public string status, error, scene, recordingType;
        public int width = 1280, height = 720, fps = 24, frames, sampleRate, audioFrames;
        public float seconds, peak, rms, walkedMetres, listenerVolume;
        public List<ChapterMark> chapters = new List<ChapterMark>();
        public List<CueMark> cues = new List<CueMark>();
    }

    sealed class Chapter
    {
        public string Title, Destination;
        public Transform Focus;
        public Transform FadeAnchor;
        public Renderer[] Renderers;
        public Vector3[] Path;
        public string[] Previews;
        public bool Jump;
        public Chapter(string title, string destination, Transform focus, string[] previews, bool jump = false)
        { Title = title; Destination = destination; Focus = focus; Previews = previews; Jump = jump; }
    }

    sealed class Recording : IDisposable
    {
        const int FPS = 24, Width = 1280, Height = 720;
        const float Speed = 1.9f, HoldSeconds = 5.4f;
        readonly string directory;
        readonly int maximumChapters;
        readonly List<Chapter> chapters = new List<Chapter>();
        readonly List<KeyValuePair<Behaviour, bool>> behaviours = new List<KeyValuePair<Behaviour, bool>>();
        readonly List<KeyValuePair<GameObject, bool>> objects = new List<KeyValuePair<GameObject, bool>>();
        readonly CaptureReport report = new CaptureReport();
        readonly StringBuilder notes = new StringBuilder();
        CharacterController controller;
        Transform player;
        Camera camera;
        GameObject captureRoot;
        QuadWaypointMap map;
        RenderTexture target;
        Texture2D pixels;
        Text heading, detail;
        BinaryWriter wave;
        Vector3 originalPosition, originalScale;
        Quaternion originalRotation;
        Vector3 lastFeet;
        float captureDelta, verticalVelocity, stageTime, blockedTime, priorDistance;
        float totalSquares, footOffset, previewUntil;
        bool audioStarted, previewCall, settingsSaved, controllerWasEnabled;
        bool jumped, completed;
        int chapterIndex, pathIndex, stage, lastFrame = -1, settleFrames = 18, previewIndex;
        double deadline;
        ChapterMark currentMark;

        public Recording(string path, int limit) { directory = path; maximumChapters = limit; }
        string FileAt(string name) => Path.Combine(directory, name);
        void Check(bool condition, string message) { if (!condition) throw new InvalidOperationException(message); }
        void Note(string message)
        {
            notes.AppendLine(message);
            File.WriteAllText(FileAt("tour.progress"), notes.ToString());
        }

        public void Begin()
        {
            Directory.CreateDirectory(directory);
            Check(!File.Exists(FileAt("frames/frame00000.jpg")), "Choose an empty output folder for this take.");
            Check(QuadAudio.Current != null, "The live Quad Soundscape is not installed or active.");
            Check(AudioSettings.GetConfiguration().speakerMode == AudioSpeakerMode.Stereo,
                "The recorder needs existing stereo output; it does not change audio project settings.");
            Check(!AudioListener.pause && AudioListener.volume > .001f, "Game audio is muted.");
            controller = GameObject.Find("OVRPlayerController")?.GetComponent<CharacterController>();
            Check(controller != null && controller.enabled, "The existing OVR player capsule is unavailable.");
            player = controller.transform;
            Check(player.GetComponents<MonoBehaviour>().Any(b => b && b.GetType().Name == "QuadPlayerMovementAudio"),
                "The existing player must have QuadPlayerMovementAudio before recording.");
            originalPosition = player.position; originalRotation = player.rotation; originalScale = player.localScale;
            controllerWasEnabled = controller.enabled;
            footOffset = controller.center.y * player.lossyScale.y - controller.height * player.lossyScale.y * .5f;
            foreach (Camera c in Object.FindObjectsByType<Camera>(FindObjectsInactive.Include, FindObjectsSortMode.None)) Suspend(c);
            foreach (AudioListener listener in Object.FindObjectsByType<AudioListener>(FindObjectsInactive.Include, FindObjectsSortMode.None)) Suspend(listener);
            var suspendedTypes = new HashSet<string> { "OVRPlayerController", "SmoothJump", "PlayerClimbController", "LadderClimb", "OVRCameraRig" };
            foreach (var b in player.GetComponentsInChildren<MonoBehaviour>(true))
                if (b && suspendedTypes.Contains(b.GetType().Name)) Suspend(b);
            var display = GameObject.Find("XR Assistant Rig");
            if (display) { objects.Add(new KeyValuePair<GameObject, bool>(display, display.activeSelf)); display.SetActive(false); }
            var authoredMap = Resources.Load<QuadWaypointMap>("Quad_WaypointMap");
            Check(authoredMap != null, "The authored Quad waypoint map is missing.");
            map = Object.Instantiate(authoredMap); map.name = "Temporary audio-tour route map";
            BuildChapters();
            captureRoot = new GameObject("Temporary Quad audio-tour camera");
            captureRoot.hideFlags = HideFlags.DontSave;
            var tick = captureRoot.AddComponent<QuadAudioTourTick>();
            tick.Motion = MoveTick; tick.Capture = Tick;
            camera = captureRoot.AddComponent<Camera>();
            camera.enabled = false; camera.stereoTargetEye = StereoTargetEyeMask.None;
            camera.clearFlags = CameraClearFlags.Skybox; camera.backgroundColor = new Color(.12f, .25f, .35f);
            camera.nearClipPlane = .08f; camera.farClipPlane = 1800f; camera.fieldOfView = 66f;
            camera.aspect = Width / (float)Height; camera.allowHDR = false; camera.allowMSAA = false;
            captureRoot.AddComponent<AudioListener>();
            target = new RenderTexture(Width, Height, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            target.name = "Temporary Quad audio-tour render"; target.Create(); camera.targetTexture = target;
            pixels = new Texture2D(Width, Height, TextureFormat.RGB24, false, false);
            MakeOverlay();
            Directory.CreateDirectory(FileAt("frames"));
            captureDelta = Time.captureDeltaTime; settingsSaved = true; Time.captureFramerate = FPS;
            report.scene = SceneManager.GetActiveScene().path;
            report.recordingType = "Automated Editor tour with chapter cuts, physical capsule walking, live Unity audio, and labeled effect previews. Not a headset or complete gameplay test.";
            report.sampleRate = AudioSettings.outputSampleRate; report.listenerVolume = AudioListener.volume;
            wave = new BinaryWriter(File.Create(FileAt("QuadTour.wav"))); wave.Write(new byte[44]);
            Check(AudioRenderer.Start(), "Unity mixed-audio capture could not start."); audioStarted = true;
            QuadAudio.Played += OnCue;
            deadline = EditorApplication.timeSinceStartup + 2400;
            SetChapter(0);
            Note("Automated Editor tour: 1280x720, 24 fps, stereo " + report.sampleRate + " Hz; original game gain retained.");
            Note("Chapter transitions are cuts. Labeled sound previews do not claim a completed gameplay interaction.");
        }

        void Suspend(Behaviour b)
        {
            if (!b) return;
            behaviours.Add(new KeyValuePair<Behaviour, bool>(b, b.enabled)); b.enabled = false;
        }

        Transform Find(string path)
        {
            var found = GameObject.Find(path);
            Check(found != null, "Tour landmark is absent: " + path);
            return found.transform;
        }

        void BuildChapters()
        {
            var wind = QuadAudio.Current.ambience.FirstOrDefault(s => s && s.name == "Tree wind 4");
            Check(wind != null, "Accessible west-campus ambience 'Tree wind 4' is missing.");
            Transform tree = wind.transform;
            int treeNode = Enumerable.Range(0, map.nodes.Count)
                .OrderBy(i => Mathf.Abs(Horizontal(map.nodes[i].position, tree.position) - 4f)).First();
            Check(Horizontal(map.nodes[treeNode].position, tree.position) < wind.maxDistance * .65f,
                "No authored walkway passes within the useful radius of Tree wind 4.");
            map.destinations.Add(new QuadMapDestination { landmarkName = "Tour tree ambience", nodeIndex = treeNode });
            chapters.Add(new Chapter("Campus walking and tree ambience", "Tour tree ambience", tree, Array.Empty<string>(), true) { FadeAnchor = tree });
            var breathing = QuadAudio.Current.ambience.FirstOrDefault(s => s && s.name == "Mammoth Breathing");
            Check(breathing != null, "The visible-mammoth breathing anchor is missing.");
            var nearMammoth = Enumerable.Range(0, map.nodes.Count)
                .Where(i => Horizontal(map.nodes[i].position, breathing.transform.position) >= 5f &&
                    Horizontal(map.nodes[i].position, breathing.transform.position) <= 10f)
                .OrderBy(i => Mathf.Abs(Horizontal(map.nodes[i].position, breathing.transform.position) - 7f)).ToArray();
            Check(nearMammoth.Length > 0, "No authored walkway node is 5-10 metres from the visible mammoth.");
            map.destinations.Add(new QuadMapDestination { landmarkName = "Tour mammoth", nodeIndex = nearMammoth[0] });
            chapters.Add(new Chapter("Mammoth: approach and departure", "Tour mammoth", Find("Mammoth Model"),
                new[] { "mammoth_call", "mammoth_step", "mammoth_step" }) { FadeAnchor = breathing.transform });
            chapters.Add(new Chapter("Archery range", "Archery Range", Find("Archery Game/Target1"),
                new[] { "bow_nock", "bow_draw", "bow_release", "arrow_hit", "score" }));
            chapters.Add(new Chapter("Block Snap puzzle", "Block Snap Game", Find("Blocksnap Endstate"),
                new[] { "block_snap", "block_snap", "celebration" }));
            chapters.Add(new Chapter("Alma Mater ring toss", "Alma Mater", Find("alma_model"),
                new[] { "ring_hit", "score" }));
            chapters.Add(new Chapter("Parkour entrance", "Parkour Entrance", Find("Parkour Game/Starting Area/Ladder"),
                new[] { "checkpoint", "portal", "timer_start", "timer_fail" }, true));
            chapters.Add(new Chapter("Scavenger hunt", "Scavenger Hunt Start", Find("New Mystery Assets/Part 1/Secret Table"),
                new[] { "paper", "paper", "discovery" }));
            chapters.Add(new Chapter("Interface and navigation feedback", "Illini Union", Find("Quad Models/0023_IlliniUnion"),
                new[] { "ui_select", "ui_back", "navigation_start", "arrival" }));
            if (maximumChapters > 0 && chapters.Count > maximumChapters) chapters.RemoveRange(maximumChapters, chapters.Count - maximumChapters);
            foreach (var chapter in chapters)
            {
                chapter.Renderers = chapter.Focus.GetComponentsInChildren<Renderer>().Where(r => r.enabled && r.gameObject.activeInHierarchy).ToArray();
                Check(map.TryGetDestination(chapter.Destination, out var destination), "No authored destination: " + chapter.Destination);
                var candidates = map.nodes.Select(n => n.position)
                    .Where(p => Horizontal(p, destination) > 17f && Horizontal(p, destination) < 35f)
                    .OrderBy(p => Mathf.Abs(Horizontal(p, destination) - 22f)).ToArray();
                foreach (var start in candidates.Take(48))
                {
                    var router = new QuadWaypointRouter();
                    if (!router.Build(map, report.scene ?? SceneManager.GetActiveScene().path, start + Vector3.up * .4f, player, chapter.Destination)) continue;
                    var path = router.RoutePoints.ToArray();
                    float length = Length(path);
                    float clearance = 1.1f;
                    if (length < clearance + 10f) continue;
                    var trimmed = Slice(path, Mathf.Max(0, length - clearance - 14f), length - clearance);
                    // Choose a route that really approaches the audible source, rather than
                    // walking along an equal-distance arc or toward the distant donut pedestal.
                    if (chapter.FadeAnchor && (trimmed.Length < 2 ||
                        Horizontal(trimmed[0], chapter.FadeAnchor.position) <
                        Horizontal(trimmed[trimmed.Length - 1], chapter.FadeAnchor.position) + 7f)) continue;
                    if (chapter.FadeAnchor)
                    {
                        var ambience = chapter.FadeAnchor.GetComponent<AudioSource>();
                        if (ambience && Vector3.Distance(trimmed[trimmed.Length - 1] + Vector3.up * 1.65f,
                            chapter.FadeAnchor.position) > ambience.maxDistance * .7f) continue;
                    }
                    chapter.Path = trimmed;
                    break;
                }
                Check(chapter.Path != null && chapter.Path.Length >= 2, "No safe short walking route to " + chapter.Destination);
            }
        }

        static float Horizontal(Vector3 a, Vector3 b) => new Vector2(a.x - b.x, a.z - b.z).magnitude;
        static float Length(Vector3[] points)
        { float length = 0; for (int i = 1; i < points.Length; i++) length += Vector3.Distance(points[i - 1], points[i]); return length; }
        static Vector3[] Slice(Vector3[] points, float from, float to)
        {
            var result = new List<Vector3>(); float along = 0;
            for (int i = 1; i < points.Length; i++)
            {
                float length = Vector3.Distance(points[i - 1], points[i]);
                if (length < .0001f) continue;
                if (along + length >= from && along <= to)
                {
                    var a = Vector3.Lerp(points[i - 1], points[i], Mathf.Clamp01((from - along) / length));
                    var b = Vector3.Lerp(points[i - 1], points[i], Mathf.Clamp01((to - along) / length));
                    if (result.Count == 0 || Vector3.Distance(result[result.Count - 1], a) > .015f) result.Add(a);
                    if (result.Count == 0 || Vector3.Distance(result[result.Count - 1], b) > .015f) result.Add(b);
                }
                along += length; if (along > to) break;
            }
            return result.ToArray();
        }

        void SetChapter(int index)
        {
            chapterIndex = index; var c = chapters[index];
            controller.enabled = false;
            player.position = c.Path[0] - Vector3.up * footOffset + Vector3.up * .02f;
            controller.enabled = true; Physics.SyncTransforms();
            verticalVelocity = -1f; stage = 0; pathIndex = 1; stageTime = 0; blockedTime = 0;
            previewIndex = 0; previewUntil = 0; jumped = false; settleFrames = 18;
            lastFeet = Feet(); priorDistance = float.MaxValue;
            currentMark = new ChapterMark { title = c.Title, destination = c.Destination, startSeconds = report.frames / (float)FPS,
                nearPosition = c.Path[c.Path.Length - 1], farPosition = c.Path[0], note = "Cut to location; continuous approach, pause and departure within chapter." };
            if (c.FadeAnchor)
            {
                currentMark.nearSourceDistance = Vector3.Distance(currentMark.nearPosition + Vector3.up * 1.65f, c.FadeAnchor.position);
                currentMark.farSourceDistance = Vector3.Distance(currentMark.farPosition + Vector3.up * 1.65f, c.FadeAnchor.position);
            }
            report.chapters.Add(currentMark);
            heading.text = (index + 1) + "/" + chapters.Count + "  " + c.Title;
            detail.text = "Chapter cut · approaching on foot";
            UpdateCamera(true);
            Note(currentMark.startSeconds.ToString("F2") + "s chapter " + (index + 1) + ": " + c.Title);
        }

        Vector3 Feet() => player.position + Vector3.up * footOffset;
        Vector3 FocusPoint(Chapter chapter)
        {
            var renderers = chapter.Renderers;
            if (renderers.Length == 0) return chapter.Focus.position;
            Bounds b = renderers[0].bounds;
            foreach (var r in renderers.Skip(1)) b.Encapsulate(r.bounds);
            return new Vector3(b.center.x, Mathf.Clamp(b.center.y, .8f, Feet().y + 9f), b.center.z);
        }

        void UpdateCamera(bool immediate = false)
        {
            camera.transform.position = Feet() + Vector3.up * 1.65f;
            Vector3 targetLook = FocusPoint(chapters[chapterIndex]);
            Vector3 direction = targetLook - camera.transform.position;
            if (direction.sqrMagnitude < .01f) direction = Vector3.forward;
            var q = Quaternion.LookRotation(direction.normalized, Vector3.up);
            camera.transform.rotation = immediate ? q : Quaternion.Slerp(camera.transform.rotation, q, .14f);
        }

        public bool Frame()
        {
            if (lastFrame == Time.frameCount) return false;
            lastFrame = Time.frameCount;
            Check(EditorApplication.isPlaying, "Play Mode ended during recording.");
            Check(EditorApplication.timeSinceStartup < deadline, "Tour recording timed out.");
            Check(player && controller && camera, "A tour-owned or player object was destroyed.");
            UpdateCamera();
            Canvas.ForceUpdateCanvases();
            camera.Render();
            var old = RenderTexture.active;
            try { RenderTexture.active = target; pixels.ReadPixels(new Rect(0, 0, Width, Height), 0, 0, false); }
            finally { RenderTexture.active = old; }
            File.WriteAllBytes(FileAt("frames/frame" + report.frames.ToString("00000") + ".jpg"), pixels.EncodeToJPG(88));
            CaptureAudio();
            report.frames++;
            if (report.frames % 120 == 0)
                Note((report.frames / (float)FPS).ToString("F1") + "s, " + report.walkedMetres.ToString("F1") + " m walked, chapter " + (chapterIndex + 1) + ", " + report.cues.Count + " audio events.");
            return completed;
        }

        public void MoveFrame()
        {
            if (!completed) completed = AdvanceMovement();
        }

        bool AdvanceMovement()
        {
            float dt = 1f / FPS;
            var c = chapters[chapterIndex];
            Vector3 feet = Feet();
            float displacement = Horizontal(feet, lastFeet);
            Check(displacement < .7f, "Unexpected player movement during the recording: " + displacement.ToString("F2") + " m/frame.");
            report.walkedMetres += displacement; currentMark.walkedMetres += displacement; lastFeet = feet;
            Vector3 movement = Vector3.zero;
            if (settleFrames > 0) { settleFrames--; }
            else if (stage == 0 || stage == 2)
            {
                Vector3 next = c.Path[pathIndex]; var delta = next - feet; delta.y = 0;
                if (delta.magnitude < .12f)
                {
                    pathIndex += stage == 0 ? 1 : -1;
                    if (pathIndex >= c.Path.Length) { stage = 1; stageTime = 0; detail.text = c.Jump ? "Physical jump and landing · live game audio" : "Sound previews · isolated effect examples"; }
                    else if (pathIndex < 0) { stage = 3; stageTime = 0; detail.text = "Departure · sounds fade with distance"; }
                    priorDistance = float.MaxValue; blockedTime = 0;
                }
                else
                {
                    movement = delta.normalized * Mathf.Min(Speed * dt, delta.magnitude);
                    if (delta.magnitude > priorDistance - .006f) blockedTime += dt; else blockedTime = 0;
                    priorDistance = delta.magnitude;
                    Check(blockedTime < 3.5f, "Walking route blocked in " + c.Title + " near " + feet.ToString("F2"));
                    if (report.frames / (float)FPS >= previewUntil) detail.text = stage == 0 ? "Approaching · live footsteps and spatial ambience" : "Walking away · natural distance fading";
                }
            }
            else if (stage == 1)
            {
                stageTime += dt;
                if (c.Jump && !jumped && stageTime > .4f && controller.isGrounded)
                {
                    verticalVelocity = 5.2f; jumped = true;
                    detail.text = "Physical jump · takeoff preview; automatic landing sound";
                    // The automated capsule hop is not an OVR button press, so explicitly label its takeoff cue.
                    previewCall = true;
                    try { QuadAudio.Play("jump", Feet(), .52f); }
                    finally { previewCall = false; }
                }
                float first = c.Jump ? 1.8f : .65f;
                if (previewIndex < c.Previews.Length && stageTime >= first + previewIndex * .8f)
                {
                    string cue = c.Previews[previewIndex++];
                    Vector3 origin = PreviewPosition(c, cue);
                    detail.text = "Sound preview: " + cue.Replace('_', ' ') + " · not a gameplay completion";
                    previewUntil = report.frames / (float)FPS + 1.2f;
                    previewCall = true;
                    try { QuadAudio.Play(cue, origin); }
                    finally { previewCall = false; }
                }
                if (stageTime > HoldSeconds && controller.isGrounded)
                { stage = 2; stageTime = 0; pathIndex = c.Path.Length - 2; priorDistance = float.MaxValue; }
            }
            else
            {
                stageTime += dt;
                if (stageTime > .75f)
                {
                    currentMark.endSeconds = report.frames / (float)FPS;
                    if (chapterIndex + 1 >= chapters.Count) return true;
                    SetChapter(chapterIndex + 1); return false;
                }
            }
            if (controller.isGrounded && verticalVelocity < 0) verticalVelocity = -1f;
            else verticalVelocity -= 15f * dt;
            movement.y = verticalVelocity * dt;
            controller.Move(movement);
            Check(Feet().y > -5f, "Player left supported ground during tour.");
            return false;
        }

        Vector3 PreviewPosition(Chapter c, string cue)
        {
            // Some cues represent hand-held equipment, others the viewed target.
            if (cue.StartsWith("bow_", StringComparison.Ordinal) || cue == "paper" || cue == "ring_hit")
                return camera.transform.position + camera.transform.forward * .7f - Vector3.up * .45f;
            if (cue.StartsWith("mammoth_", StringComparison.Ordinal))
            {
                var breath = QuadAudio.Current.ambience.FirstOrDefault(s => s && s.name == "Mammoth Breathing");
                return breath ? breath.transform.position : FocusPoint(c);
            }
            if (cue == "arrow_hit" || cue == "block_snap") return FocusPoint(c);
            return camera.transform.position;
        }

        void OnCue(string cue, Vector3 at, float strength)
        {
            report.cues.Add(new CueMark { cue = cue, position = at, strength = strength,
                seconds = report.frames / (float)FPS, preview = previewCall });
        }

        void CaptureAudio()
        {
            int count = AudioRenderer.GetSampleCountForCaptureFrame();
            Check(count >= 0 && count < report.sampleRate, "Invalid Unity audio sample block.");
            using (var data = new NativeArray<float>(count * 2, Allocator.Temp, NativeArrayOptions.ClearMemory))
            {
                Check(AudioRenderer.Render(data), "Unity audio render failed.");
                for (int i = 0; i < data.Length; i++)
                {
                    float value = data[i]; report.peak = Mathf.Max(report.peak, Mathf.Abs(value));
                    totalSquares += value * value;
                    wave.Write((short)Mathf.RoundToInt(Mathf.Clamp(value, -1, 1) * 32767));
                }
                report.audioFrames += count;
            }
        }

        void MakeOverlay()
        {
            var canvasObject = new GameObject("Tour chapter overlay", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler));
            canvasObject.transform.SetParent(captureRoot.transform, false);
            var canvas = canvasObject.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceCamera; canvas.worldCamera = camera; canvas.planeDistance = .4f; canvas.sortingOrder = 32000;
            var scaler = canvasObject.GetComponent<CanvasScaler>(); scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(Width, Height); scaler.matchWidthOrHeight = .5f;
            var panelObject = new GameObject("Chapter label", typeof(RectTransform), typeof(Image)); panelObject.transform.SetParent(canvasObject.transform, false);
            var rect = panelObject.GetComponent<RectTransform>(); rect.anchorMin = new Vector2(0, 1); rect.anchorMax = new Vector2(0, 1);
            rect.pivot = new Vector2(0, 1); rect.anchoredPosition = new Vector2(22, -20); rect.sizeDelta = new Vector2(870, 102);
            panelObject.GetComponent<Image>().color = new Color(.035f, .055f, .075f, .84f);
            heading = Label(panelObject.transform, "Chapter", 25, new Vector2(16, -10), new Vector2(838, 34));
            detail = Label(panelObject.transform, "Audio description", 18, new Vector2(16, -44), new Vector2(838, 25));
            var method = Label(panelObject.transform, "Recording method", 16, new Vector2(16, -74), new Vector2(838, 22));
            method.text = "AUTOMATED EDITOR TOUR  |  Live Unity stereo audio  |  Cuts between locations";
            method.color = new Color(.68f, .79f, .86f, 1);
        }

        static Text Label(Transform parent, string name, int size, Vector2 position, Vector2 dimensions)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(Text)); go.transform.SetParent(parent, false);
            var r = go.GetComponent<RectTransform>(); r.anchorMin = r.anchorMax = new Vector2(0, 1); r.pivot = new Vector2(0, 1);
            r.anchoredPosition = position; r.sizeDelta = dimensions;
            var text = go.GetComponent<Text>(); text.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            text.fontSize = size; text.color = Color.white; text.alignment = TextAnchor.UpperLeft;
            text.horizontalOverflow = HorizontalWrapMode.Overflow; text.verticalOverflow = VerticalWrapMode.Overflow; text.raycastTarget = false;
            return text;
        }

        public bool Finish(Exception error)
        {
            report.seconds = report.frames / (float)FPS;
            report.rms = Mathf.Sqrt(totalSquares / Mathf.Max(1, report.audioFrames * 2));
            FlushWave();
            if (error == null && (report.peak < .0005f || report.peak >= 1f || report.cues.Count < 10 ||
                Mathf.Abs(report.audioFrames / (float)report.sampleRate - report.seconds) > .15f))
                error = new InvalidOperationException("Audio was silent/clipped, lacked events, or did not match the video length.");
            report.status = error == null ? "PASS" : "FAIL"; report.error = error?.ToString() ?? "";
            Note(report.status + ": " + report.frames + " frames, " + report.seconds.ToString("F2") + " seconds, " + report.walkedMetres.ToString("F1") + " m, " + report.cues.Count + " cues, peak=" + report.peak.ToString("F4") + ", rms=" + report.rms.ToString("F4"));
            File.WriteAllText(FileAt("tour.json"), JsonUtility.ToJson(report, true));
            File.WriteAllText(FileAt("tour.txt"), notes.ToString() + (error == null ? "" : "\n" + error));
            File.WriteAllText(FileAt("finished.json"), JsonUtility.ToJson(report, true));
            return error == null;
        }

        void FlushWave()
        {
            if (wave == null) return;
            long saved = wave.BaseStream.Position; int bytes = report.audioFrames * 4; wave.BaseStream.Position = 0;
            wave.Write(Encoding.ASCII.GetBytes("RIFF")); wave.Write(bytes + 36); wave.Write(Encoding.ASCII.GetBytes("WAVEfmt "));
            wave.Write(16); wave.Write((short)1); wave.Write((short)2); wave.Write(report.sampleRate); wave.Write(report.sampleRate * 4);
            wave.Write((short)4); wave.Write((short)16); wave.Write(Encoding.ASCII.GetBytes("data")); wave.Write(bytes);
            wave.Flush(); wave.BaseStream.Position = saved;
        }

        public void Dispose()
        {
            QuadAudio.Played -= OnCue;
            if (audioStarted) AudioRenderer.Stop();
            if (wave != null) { FlushWave(); wave.Dispose(); wave = null; }
            if (settingsSaved) Time.captureDeltaTime = captureDelta;
            if (captureRoot) Object.DestroyImmediate(captureRoot);
            foreach (var pair in behaviours) if (pair.Key) pair.Key.enabled = pair.Value;
            foreach (var pair in objects) if (pair.Key) pair.Key.SetActive(pair.Value);
            if (controller && player)
            {
                controller.enabled = false; player.position = originalPosition; player.rotation = originalRotation; player.localScale = originalScale;
                controller.enabled = controllerWasEnabled;
            }
            if (target) { target.Release(); Object.DestroyImmediate(target); }
            if (pixels) Object.DestroyImmediate(pixels);
            if (map) Object.DestroyImmediate(map);
        }
    }
}

#endif
