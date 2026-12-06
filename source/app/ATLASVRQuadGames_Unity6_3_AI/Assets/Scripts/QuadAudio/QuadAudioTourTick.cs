#if UNITY_EDITOR
using System;
using UnityEngine;

/// <summary>
/// Temporary Play Mode capture callbacks. This component is never installed in
/// a saved scene and is excluded from player builds. The Editor assembly owns
/// its actions; keeping the component here lets Unity attach it at runtime.
/// </summary>
[DefaultExecutionOrder(30000)]
[DisallowMultipleComponent]
public sealed class QuadAudioTourTick : MonoBehaviour
{
    [NonSerialized] public Action Motion;
    [NonSerialized] public Action Capture;
    void Update() { Motion?.Invoke(); }
    void LateUpdate() { Capture?.Invoke(); }
    void OnDestroy() { Motion = null; Capture = null; }
}
#endif
