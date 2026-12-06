using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>Observes the existing controller without owning or changing locomotion.</summary>
[DisallowMultipleComponent]
[DefaultExecutionOrder(25000)]
public sealed class QuadPlayerMovementAudio : MonoBehaviour
{
    [Header("Existing player components")]
    public CharacterController character;
    public SmoothJump jump;
    public PlayerClimbController climb;

    [Header("Gait")]
    [Tooltip("Seconds between walking footsteps, independent of controller travel speed.")]
    [Min(0.2f)] public float secondsPerStep = 0.55f;
    // Retain the old serialized field for existing scenes/tools; distance no longer triggers steps.
    [HideInInspector] public float metresPerStep = 0.8f;
    [Min(0.01f)] public float minimumWalkingSpeed = 0.12f;
    [Min(1f)] public float maximumContinuousSpeed = 12f;
    [Min(0.05f)] public float minimumAirTime = 0.15f;
    [Range(0f, 1f)] public float strength = 0.65f;

    [Header("Climbing contacts")]
    [Min(0.1f)] public float metresPerClimbContact = 0.5f;
    [Tooltip("Optional fallback. Normally discovered from the existing LadderClimb trigger.")]
    public Transform ladderMotionReference;

    [Header("Surface detection")]
    public LayerMask groundLayers = ~0;
    public Collider[] softSurfaces = new Collider[0];
    public Collider[] hardSurfaces = new Collider[0];
    public string[] softSurfaceKeywords = { "grass", "lawn", "soil", "dirt", "forestground" };

    private readonly RaycastHit[] groundHits = new RaycastHit[12];
    private readonly Dictionary<Collider, SurfaceInfo> surfaces = new Dictionary<Collider, SurfaceInfo>();
    private Vector3 previousPosition;
    private Vector3 previousGroundLocalPosition;
    private Transform previousGround;
    private bool sampled;
    private bool groundedLastFrame;
    private bool hasGrounded;
    private float stride;
    private float nextStepTime;
    private float airborneTime;
    private float downwardSpeed;
    private float quietUntil;
    private float jumpIntentUntil;
    private float idleTime;
    private Collider activeLadderCollider;
    private Transform activeLadder;
    private Transform sampledLadder;
    private Vector3 previousLadderLocalPosition;
    private bool wasClimbing;
    private float climbStride;
    private float climbIdleTime;
    private float climbQuietUntil;

    // Read-only inspection for automated tours and controller checks; never drives locomotion.
    // Diagnostic distance since the last timed step, not a cadence threshold.
    public float AccumulatedStepDistance => stride;
    public bool LastFrameGrounded { get; private set; }
    public bool LastFrameHadGroundSurface { get; private set; }
    public float LastFramePlanarDistance { get; private set; }
    public float LastFrameVerticalSpeed { get; private set; }
    public string MotionStatus { get; private set; } = "Not sampled";
    public float AccumulatedClimbDistance => climbStride;

    private sealed class SurfaceInfo
    {
        public bool soft;
        public int[] triangleEnds;
        public bool[] softSubmeshes;
    }

    private void Awake()
    {
        if (character == null) character = GetComponent<CharacterController>();
        if (character == null) return;
        if (jump == null) jump = character.GetComponent<SmoothJump>();
        if (climb == null) climb = character.GetComponent<PlayerClimbController>();
    }

    private void OnEnable() { ResetMotion(); }
    private void OnDisable() { sampled = false; }

    /// <summary>May also be called by a future teleport hook; large discontinuities reset automatically.</summary>
    public void ResetMotion()
    {
        sampled = false;
        hasGrounded = false;
        ResetWalkingCadence();
        airborneTime = downwardSpeed = 0f;
        idleTime = 0f;
        jumpIntentUntil = 0f;
        previousGround = null;
        quietUntil = Time.time + 0.25f;
        wasClimbing = false;
        sampledLadder = null;
        climbStride = climbIdleTime = 0f;
        climbQuietUntil = quietUntil;
    }

    private void Update()
    {
        // Observe the same button as SmoothJump; a button press alone never emits a sound.
        if (character != null && character.enabled && jump != null && jump.isActiveAndEnabled &&
            !jump.isAtWaystone && !(climb != null && climb.isOnLadder) &&
            (character.isGrounded || groundedLastFrame) && OVRInput.GetDown(OVRInput.Button.One))
            jumpIntentUntil = Time.time + 0.2f;
    }

    private void LateUpdate()
    {
        if (character == null || !character.enabled || !character.gameObject.activeInHierarchy || Time.deltaTime <= 0f)
        {
            ResetMotion();
            MotionStatus = "Controller disabled or paused";
            return;
        }

        Vector3 position = character.transform.position;
        Vector3 feet = character.bounds.center;
        feet.y = character.bounds.min.y;
        float dt = Time.deltaTime;
        Vector3 displacement = sampled ? position - previousPosition : Vector3.zero;
        float teleportDistance = Mathf.Max(0.55f, maximumContinuousSpeed * dt);
        if (!sampled || dt > 0.25f || displacement.sqrMagnitude > teleportDistance * teleportDistance)
        {
            ResetMotion();
            MotionStatus = "Initial sample or motion discontinuity";
            previousPosition = position;
            sampled = true;
            return;
        }

        if (climb != null && climb.isOnLadder)
        {
            ObserveClimbing(position, feet, dt);
            return;
        }
        if (wasClimbing)
        {
            // Preserve the existing quiet transition out of climbing: no false jump or landing.
            ResetMotion();
            previousPosition = position;
            sampled = true;
            MotionStatus = "Leaving ladder";
            return;
        }

        bool hasSurface = TryGround(feet, out RaycastHit hit);
        Vector3 relativeMotion = displacement;
        if (hasSurface && previousGround == hit.transform)
            relativeMotion = position - previousGround.TransformPoint(previousGroundLocalPosition);
        // A platform carrying the player upward is not a jump or a fresh landing.
        float verticalSpeed = relativeMotion.y / dt;
        bool takingOff = jumpIntentUntil > Time.time && verticalSpeed > 0.5f;
        bool grounded = !takingOff && (character.isGrounded ||
            (hasSurface && feet.y - hit.point.y <= character.skinWidth + 0.035f && verticalSpeed < 0.3f));
        LastFrameGrounded = grounded;
        LastFrameHadGroundSurface = hasSurface;
        LastFramePlanarDistance = new Vector2(relativeMotion.x, relativeMotion.z).magnitude;
        LastFrameVerticalSpeed = verticalSpeed;

        previousPosition = position;
        previousGround = hasSurface ? hit.transform : null;
        if (previousGround != null) previousGroundLocalPosition = previousGround.InverseTransformPoint(position);

        if (Time.time < quietUntil)
        {
            MotionStatus = "Settling after reset";
            groundedLastFrame = grounded;
            hasGrounded = grounded;
            return;
        }

        if (!grounded)
        {
            MotionStatus = "Airborne";
            if (groundedLastFrame && takingOff && hasGrounded)
            {
                QuadAudio.Play("jump", feet, strength * 0.8f);
                jumpIntentUntil = 0f;
            }
            airborneTime += dt;
            downwardSpeed = Mathf.Max(downwardSpeed, -verticalSpeed);
            ResetWalkingCadence();
            groundedLastFrame = false;
            return;
        }

        bool landed = !groundedLastFrame;
        if (landed && hasGrounded && airborneTime >= minimumAirTime)
        {
            float impact = Mathf.Lerp(0.45f, 1f, Mathf.InverseLerp(1.5f, 7f, downwardSpeed));
            QuadAudio.Play(hasSurface && IsSoft(hit) ? "land_soft" : "land_hard", feet, strength * impact);
        }
        groundedLastFrame = hasGrounded = true;
        airborneTime = downwardSpeed = 0f;

        float walked = new Vector2(relativeMotion.x, relativeMotion.z).magnitude;
        if (landed)
        {
            MotionStatus = "Ground contact";
            ResetWalkingCadence();
            return;
        }
        if (walked / dt < minimumWalkingSpeed)
        {
            MotionStatus = "Below walking speed";
            // Controller updates can be less frequent than rendered frames. Keep the timer
            // over a brief zero-motion frame, but restart it after a genuine stop.
            idleTime += dt;
            if (idleTime > .4f) ResetWalkingCadence();
            return;
        }
        idleTime = 0f;
        stride += walked;
        MotionStatus = "Waiting for walking cadence";
        if (Time.time < nextStepTime) return;
        // Schedule from the actual emission, never replay overdue steps after a stall or
        // a start/stop transition. Faster controller movement cannot accelerate this cadence.
        nextStepTime = Time.time + Mathf.Max(0.2f, secondsPerStep);
        stride = 0f;
        QuadAudio.Play(hasSurface && IsSoft(hit) ? "step_soft" : "step_hard", feet, strength);
        MotionStatus = "Step emitted";
    }

    private void ResetWalkingCadence()
    {
        stride = 0f;
        // Resetting motion must not shorten an existing cooldown (for example on rapid
        // disable/enable or landing transitions).
        nextStepTime = Mathf.Max(nextStepTime, Time.time + Mathf.Max(0.2f, secondsPerStep));
    }

    private void OnTriggerEnter(Collider other) { RememberLadder(other); }

    private void OnTriggerStay(Collider other)
    {
        // Covers enabling the observer while already inside a ladder zone without per-frame searches.
        if (activeLadderCollider == null) RememberLadder(other);
    }

    private void OnTriggerExit(Collider other)
    {
        if (other != activeLadderCollider) return;
        activeLadderCollider = null;
        activeLadder = null;
    }

    private void RememberLadder(Collider other)
    {
        if (other == null || !other.isTrigger) return;
        LadderClimb ladder = other.GetComponentInParent<LadderClimb>();
        if (ladder == null || !ladder.isActiveAndEnabled) return;
        activeLadderCollider = other;
        activeLadder = ladder.transform;
    }

    private void ObserveClimbing(Vector3 position, Vector3 feet, float dt)
    {
        Transform ladder = activeLadder != null ? activeLadder : ladderMotionReference;
        previousPosition = position;
        previousGround = null;
        ResetWalkingCadence();
        airborneTime = downwardSpeed = idleTime = 0f;
        jumpIntentUntil = 0f;
        groundedLastFrame = hasGrounded = false;
        LastFrameGrounded = LastFrameHadGroundSurface = false;
        LastFramePlanarDistance = LastFrameVerticalSpeed = 0f;

        if (!wasClimbing || ladder == null || sampledLadder != ladder)
        {
            wasClimbing = true;
            sampledLadder = ladder;
            climbStride = climbIdleTime = 0f;
            climbQuietUntil = Time.time + 0.15f;
            if (ladder != null) previousLadderLocalPosition = ladder.InverseTransformPoint(position);
            MotionStatus = ladder == null ? "Climbing without ladder reference" : "Entering ladder";
            return;
        }

        Vector3 relativeMotion = position - ladder.TransformPoint(previousLadderLocalPosition);
        previousLadderLocalPosition = ladder.InverseTransformPoint(position);
        float moved = relativeMotion.magnitude;
        LastFramePlanarDistance = new Vector2(relativeMotion.x, relativeMotion.z).magnitude;
        LastFrameVerticalSpeed = relativeMotion.y / dt;
        if (moved > Mathf.Max(0.55f, maximumContinuousSpeed * dt))
        {
            climbStride = climbIdleTime = 0f;
            climbQuietUntil = Time.time + 0.25f;
            MotionStatus = "Climbing motion discontinuity";
            return;
        }
        if (Time.time < climbQuietUntil)
        {
            MotionStatus = "Settling on ladder";
            return;
        }
        if (moved / dt < minimumWalkingSpeed)
        {
            climbIdleTime += dt;
            if (climbIdleTime > 0.4f) climbStride = 0f;
            MotionStatus = "Idle on ladder";
            return;
        }
        climbIdleTime = 0f;
        climbStride += moved;
        MotionStatus = "Accumulating climbing contact";
        float spacing = Mathf.Max(0.1f, metresPerClimbContact);
        if (climbStride < spacing) return;
        climbStride %= spacing;
        QuadAudio.Play("climb", feet + Vector3.up * 0.8f, strength * 0.65f);
        MotionStatus = "Climbing contact emitted";
    }

    private bool TryGround(Vector3 feet, out RaycastHit closest)
    {
        closest = default;
        int count = Physics.RaycastNonAlloc(feet + Vector3.up * 0.2f, Vector3.down, groundHits,
            0.5f, groundLayers, QueryTriggerInteraction.Ignore);
        float distance = float.PositiveInfinity;
        for (int i = 0; i < count; i++)
        {
            RaycastHit hit = groundHits[i];
            if (hit.collider == character || hit.transform.IsChildOf(character.transform) ||
                hit.normal.y < 0.5f || hit.distance >= distance) continue;
            closest = hit;
            distance = hit.distance;
        }
        return !float.IsPositiveInfinity(distance);
    }

    private bool IsSoft(RaycastHit hit)
    {
        Collider collider = hit.collider;
        if (hardSurfaces != null && Array.IndexOf(hardSurfaces, collider) >= 0) return false;
        if (softSurfaces != null && Array.IndexOf(softSurfaces, collider) >= 0) return true;
        if (!surfaces.TryGetValue(collider, out SurfaceInfo surface))
        {
            surface = InspectSurface(collider);
            surfaces.Add(collider, surface);
        }
        if (hit.triangleIndex >= 0 && surface.triangleEnds != null)
        {
            for (int i = 0; i < surface.triangleEnds.Length; i++)
                if (hit.triangleIndex < surface.triangleEnds[i]) return surface.softSubmeshes[i];
        }
        return surface.soft;
    }

    private SurfaceInfo InspectSurface(Collider collider)
    {
        var result = new SurfaceInfo { soft = collider is TerrainCollider || SoftName(collider.name) };
        if (collider.sharedMaterial != null && SoftName(collider.sharedMaterial.name)) result.soft = true;
        Renderer renderer = collider.GetComponent<Renderer>();
        if (renderer == null) renderer = collider.GetComponentInParent<Renderer>();
        if (renderer == null) return result;
        Material[] materials = renderer.sharedMaterials;
        if (materials.Length == 1 && materials[0] != null)
            result.soft |= SoftName(materials[0].name);

        MeshCollider meshCollider = collider as MeshCollider;
        MeshFilter filter = renderer.GetComponent<MeshFilter>();
        if (meshCollider == null || meshCollider.convex || meshCollider.sharedMesh == null ||
            filter == null || filter.sharedMesh != meshCollider.sharedMesh) return result;

        // Cache only index counts and material categories, never allocate/read the full vertex or triangle arrays.
        Mesh mesh = meshCollider.sharedMesh;
        result.triangleEnds = new int[mesh.subMeshCount];
        result.softSubmeshes = new bool[mesh.subMeshCount];
        int triangleEnd = 0;
        for (int i = 0; i < mesh.subMeshCount; i++)
        {
            triangleEnd += (int)(mesh.GetIndexCount(i) / 3);
            result.triangleEnds[i] = triangleEnd;
            result.softSubmeshes[i] = i < materials.Length && materials[i] != null
                ? SoftName(materials[i].name) : result.soft;
        }
        return result;
    }

    private bool SoftName(string name)
    {
        if (string.IsNullOrEmpty(name) || softSurfaceKeywords == null) return false;
        foreach (string keyword in softSurfaceKeywords)
            if (!string.IsNullOrEmpty(keyword) && name.IndexOf(keyword, StringComparison.OrdinalIgnoreCase) >= 0)
                return true;
        return false;
    }
}
