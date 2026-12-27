using BmSDK;
using BmSDK.BmGame;
using BmSDK.Engine;

namespace Etkramer.SplitScreen.Rendering;

/// <summary>
/// Fixes stretched views that aren't letterboxed. The engine's CalcSceneView (Steam RVA 0x3CA020)
/// builds the projection from the whole window's aspect ratio, unless the player's camera has
/// bConstrainAspectRatio set. So each camera is constrained to the shape of its view. Wide views
/// keep the vertical FOV of solo play and tall ones the horizontal FOV, so neither shows less.
/// </summary>
[Script]
public sealed class SplitScreenAspect : Script
{
    // The original resets both properties on every update
    [Redirect(typeof(R3rdPersonCamera), nameof(R3rdPersonCamera.UpdateCamera))]
    private static void UpdateCameraRedirect(R3rdPersonCamera self, float DeltaTime)
    {
        self.UpdateCamera(DeltaTime);

        if (TryGetAspects(self.PCOwner, out var windowAspect, out var stretch))
        {
            self.bConstrainAspectRatio = true;
            self.ConstrainedAspectRatio = windowAspect * stretch;
        }
    }

    // Don't widen CameraCache instead: the game copies its FOV into temporary cameras,
    // which would then be widened again
    [Redirect(typeof(PlayerController), nameof(PlayerController.GetFOVAngle))]
    private static float GetFOVAngleRedirect(PlayerController self)
    {
        var fov = self.GetFOVAngle();
        if (
            self.PlayerCamera is not R3rdPersonCamera
            || !TryGetAspects(self, out _, out var stretch)
        )
        {
            return fov;
        }

        var halfFov = float.DegreesToRadians(fov) / 2f;
        var widened = 2f * MathF.Atan(MathF.Tan(halfFov) * MathF.Max(stretch, 1f));
        return Math.Clamp(float.RadiansToDegrees(widened), 1f, 170f);
    }

    /// <summary>
    /// Gets the window's aspect ratio and how much wider the player's view is in comparison.
    /// </summary>
    /// <returns>False, if the player's view needs no correction</returns>
    private static bool TryGetAspects(
        PlayerController? controller,
        out float windowAspect,
        out float stretch
    )
    {
        windowAspect = 0f;
        stretch = 0f;

        // Only two views can be letterboxed: the engine blacks out the whole screen if the views
        // don't form a rectangle together
        var playerCount = Game.GetEngine().GamePlayers.Count;
        if (playerCount < 2 || (playerCount == 2 && SplitScreen.Config.UseLetterboxing))
        {
            return false;
        }

        if (controller?.Player is not LocalPlayer { Size: { X: > 0f, Y: > 0f } size })
        {
            return false;
        }

        Game.GetGameViewportClient().GetViewportSize(out var windowSize);
        windowAspect = windowSize.X / windowSize.Y;
        stretch = size.X / size.Y;
        return float.IsFinite(windowAspect) && windowAspect > 0f;
    }
}
