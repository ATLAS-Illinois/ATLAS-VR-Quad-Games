using UnityEngine;
using UnityEngine.AI;

/// <summary>Movement and game-state cues for the existing mammoth, independent of its AI.</summary>
[DisallowMultipleComponent]
[DefaultExecutionOrder(25000)]
public sealed class QuadMammothAudio : MonoBehaviour
{
    public NavMeshAgent agent;
    public NavMeshMovement movement;
    public Transform soundOrigin;
    [Min(0.2f)] public float metresPerStep = 1.8f;
    [Min(0.05f)] public float minimumMovingSpeed = 0.2f;
    [Min(0.1f)] public float minimumStepInterval = 0.25f;
    [Min(0.1f)] public float callCooldown = 5f;
    [Range(0f, 1f)] public float strength = 0.75f;

    private Vector3 previousPosition;
    private bool sampled;
    private bool wasEnraged;
    private bool wasReturning;
    private float stride;
    private float quietUntil;
    private float nextStepTime;
    private float nextCallTime;

    private void Awake()
    {
        if (agent == null) agent = GetComponent<NavMeshAgent>();
        if (movement == null) movement = GetComponent<NavMeshMovement>();
    }

    private void OnEnable()
    {
        sampled = false;
        stride = 0f;
        quietUntil = Time.time + 0.3f;
        nextStepTime = nextCallTime = quietUntil;
    }

    private void LateUpdate()
    {
        Transform mover = agent != null ? agent.transform : transform;
        Vector3 position = mover.position;
        bool enraged = movement != null && movement.enraged;
        bool returning = movement != null && movement.isReturningDonut;
        Vector3 delta = sampled ? position - previousPosition : Vector3.zero;
        float dt = Time.deltaTime;
        float limit = Mathf.Max(1.5f, (agent != null ? agent.speed : 6f) * dt * 3f);
        bool discontinuity = !sampled || dt <= 0f || dt > 0.25f || delta.sqrMagnitude > limit * limit;
        previousPosition = position;
        sampled = true;

        if (discontinuity || Time.time < quietUntil)
        {
            if (discontinuity) quietUntil = Time.time + 0.3f;
            wasEnraged = enraged;
            wasReturning = returning;
            stride = 0f;
            return;
        }

        Vector3 origin = soundOrigin != null ? soundOrigin.position : position;
        // GameOver sets returning=true and enraged=false. The return flag is not reset by every restart,
        // so the falling rage edge also identifies later captures without changing the existing game logic.
        if (returning && (!wasReturning || wasEnraged && !enraged))
            QuadAudio.Play("mammoth_capture", origin, strength);
        else if (enraged && !wasEnraged && Time.time >= nextCallTime)
        {
            QuadAudio.Play("mammoth_call", origin, strength);
            nextCallTime = Time.time + callCooldown;
        }
        wasEnraged = enraged;
        wasReturning = returning;

        Vector2 planarMotion = new Vector2(delta.x, delta.z);
        if (agent == null || !agent.isActiveAndEnabled || !agent.isOnNavMesh || agent.isOnOffMeshLink ||
            planarMotion.magnitude / dt < minimumMovingSpeed || agent.velocity.sqrMagnitude < 0.01f)
        {
            stride = 0f;
            return;
        }
        stride += planarMotion.magnitude;
        if (stride < Mathf.Max(0.2f, metresPerStep) || Time.time < nextStepTime) return;
        stride %= Mathf.Max(0.2f, metresPerStep);
        nextStepTime = Time.time + minimumStepInterval;
        QuadAudio.Play("mammoth_step", origin, strength * (enraged ? 1f : 0.8f));
    }
}
