using System.Collections.Generic;
using Oculus.Interaction;
using UnityEngine;

/// <summary>Optional sound observer for grabbable props; never changes grab state or physics.</summary>
[DisallowMultipleComponent]
public sealed class QuadPropAudio : MonoBehaviour
{
    public Grabbable grabbable;
    public Rigidbody body;
    public bool playPickup = true;
    public bool playImpact = true;
    [Range(0f, 1f)] public float strength = .55f;
    [Min(.1f)] public float minimumImpactSpeed = .4f;
    [Min(.05f)] public float impactCooldown = .2f;
    [Min(0f)] public float startupQuietSeconds = .5f;

    private readonly HashSet<int> selectingPointers = new HashSet<int>();
    private Grabbable subscribed;
    private float impactQuietUntil;
    private float nextPickupTime;

    private void Awake()
    {
        if (body == null) body = GetComponent<Rigidbody>();
        if (body == null) body = GetComponentInParent<Rigidbody>();
        if (grabbable == null) grabbable = GetComponent<Grabbable>();
        if (grabbable == null) grabbable = GetComponentInChildren<Grabbable>(true);
    }

    private void OnEnable()
    {
        selectingPointers.Clear();
        impactQuietUntil = Time.time + startupQuietSeconds;
        nextPickupTime = 0f;
        subscribed = grabbable;
        if (subscribed != null) subscribed.WhenPointerEventRaised += HandlePointerEvent;
    }

    private void OnDisable()
    {
        if (subscribed != null) subscribed.WhenPointerEventRaised -= HandlePointerEvent;
        subscribed = null;
        selectingPointers.Clear();
    }

    private void HandlePointerEvent(PointerEvent evt)
    {
        if (evt.Type == PointerEventType.Select)
        {
            bool wasHeld = selectingPointers.Count > 0;
            if (!selectingPointers.Add(evt.Identifier)) return;
            if (playPickup && !wasHeld && Time.time >= nextPickupTime)
            {
                global::QuadAudio.Play("pickup", body != null ? body.worldCenterOfMass : transform.position, strength);
                nextPickupTime = Time.time + .15f;
            }
        }
        else if (evt.Type == PointerEventType.Unselect || evt.Type == PointerEventType.Cancel)
        {
            selectingPointers.Remove(evt.Identifier);
        }
    }

    private void OnCollisionEnter(Collision collision)
    {
        // Ignore startup settling, held-object jitter, and rigidbodies already locked into place.
        if (!playImpact || body == null || body.isKinematic || selectingPointers.Count > 0 ||
            Time.time < impactQuietUntil || collision.rigidbody == body) return;
        float speed = collision.relativeVelocity.magnitude;
        if (speed <= minimumImpactSpeed) return;
        impactQuietUntil = Time.time + impactCooldown;
        Vector3 point = collision.contactCount > 0 ? collision.GetContact(0).point : body.worldCenterOfMass;
        float impactStrength = strength * Mathf.Lerp(.35f, 1f, Mathf.InverseLerp(minimumImpactSpeed, 4f, speed));
        global::QuadAudio.Play("prop_impact", point, impactStrength);
    }
}
