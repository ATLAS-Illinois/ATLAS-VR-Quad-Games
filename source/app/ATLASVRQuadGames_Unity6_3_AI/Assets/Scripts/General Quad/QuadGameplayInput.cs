using UnityEngine;

/// <summary>
/// Coordinates the shared A button between game start controls and player jumping.
/// A consumer must run before SmoothJump and suppress only the press it accepts.
/// </summary>
public static class QuadGameplayInput
{
    private static int jumpSuppressedFrame = -1;

    public static bool JumpSuppressedThisFrame => jumpSuppressedFrame == Time.frameCount;

    /// <summary>Prevents jumping for this rendered frame only; no later input is retained.</summary>
    public static void SuppressJumpForCurrentFrame()
    {
        jumpSuppressedFrame = Time.frameCount;
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void Reset()
    {
        jumpSuppressedFrame = -1;
    }
}
