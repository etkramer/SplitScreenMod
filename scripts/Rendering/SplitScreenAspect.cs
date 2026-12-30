using BmSDK.BmGame;
using BmSDK.Engine;

namespace Etkramer.SplitScreen.Rendering;

/// <summary>
/// Keeps views from being stretched. Wide views keep the vertical FOV of solo play and tall ones
/// the horizontal FOV, but at most that of a 16:9 window.
/// </summary>
/// <remarks>
/// The native ULocalPlayer::CalcSceneView gives every view the shape of the whole window,
/// unless the player's camera has its own aspect ratio. It then treats the FOV as horizontal,
/// so wide views would show less above and below.
/// </remarks>
[Script]
public sealed class SplitScreenAspect : Script
{
    /// <summary>The widest window whose full horizontal FOV is kept in tall views.</summary>
    internal const float MaxKeptAspect = 16f / 9f;

    /// <summary>
    /// Gives the camera the shape of its player's view. The game resets both properties on every update.
    /// </summary>
    /// <remarks>
    /// Letterboxed views need this too: on ultrawide windows, menu, dialogue and cutscene cameras ask
    /// for 16:9, and the engine would black out the whole screen.
    /// </remarks>
    [Redirect(typeof(R3rdPersonCamera), nameof(R3rdPersonCamera.UpdateCamera))]
    static void UpdateCameraRedirect(R3rdPersonCamera self, float deltaTime)
    {
        self.UpdateCamera(deltaTime);

        if (GetAspects(self.PCOwner) is var (windowAspect, stretch))
        {
            self.bConstrainAspectRatio = true;
            self.ConstrainedAspectRatio = windowAspect * stretch;
        }
    }

    /// <summary>
    /// Fits the FOV to the shape of the player's view. CalcSceneView gets the FOV from here.
    /// </summary>
    /// <remarks>
    /// CameraCache must keep the original FOV, because the game copies it into temporary cameras.
    /// That's why we can't set the FOV in <see cref="UpdateCameraRedirect"/>.
    /// </remarks>
    [Redirect(typeof(PlayerController), nameof(PlayerController.GetFOVAngle))]
    static float GetFOVAngleRedirect(PlayerController self)
    {
        var fov = self.GetFOVAngle();

        // Other cameras don't get the shape of the view from UpdateCameraRedirect
        if (
            self.PlayerCamera is not R3rdPersonCamera camera
            || GetAspects(self) is not var (windowAspect, stretch)
        )
        {
            return fov;
        }

        var scale = GetWidthScale(camera.ViewTarget.Target, windowAspect, stretch);
        if (camera.PendingViewTarget.Target is { } nextTarget && camera.BlendTimeToGo > 0f)
        {
            // Follows the camera blend, so that the zoom doesn't jump when it ends
            var nextScale = GetWidthScale(nextTarget, windowAspect, stretch);
            var remaining = camera.BlendTimeToGo / camera.BlendParams.BlendTime;
            scale = float.Lerp(nextScale, scale, remaining);
        }

        var halfFov = float.DegreesToRadians(fov) / 2f;
        var scaled = 2f * MathF.Atan(MathF.Tan(halfFov) * scale);

        // The range that the game's own SetFOV allows
        return Math.Clamp(float.RadiansToDegrees(scaled), 1f, 170f);
    }

    /// <summary>
    /// Gets how many times wider the picture has to be than the camera's horizontal FOV makes it.
    /// </summary>
    /// <remarks>
    /// The gameplay camera and some camera actors widen their FOV with the window. On ultrawide
    /// windows, a tall view that keeps all of that width looks zoomed out, so it only keeps the
    /// width of 16:9. The other camera actors have a fixed FOV, which must not be narrowed.
    /// </remarks>
    static float GetWidthScale(Actor? viewTarget, float windowAspect, float stretch)
    {
        var widensWithWindow =
            viewTarget is not CameraActor
            || viewTarget is RCameraActor { bUseAspectRatioCorretion: true };
        var keptWidth = widensWithWindow ? MathF.Min(1f, MaxKeptAspect / windowAspect) : 1f;

        return MathF.Max(stretch, keptWidth);
    }

    /// <summary>
    /// Gets the window's aspect ratio and how many times wider the player's view is in comparison.
    /// </summary>
    /// <returns>Null in solo play, or if a size isn't known yet</returns>
    static (float WindowAspect, float Stretch)? GetAspects(PlayerController? controller)
    {
        if (!GameState.IsMultiplayer())
        {
            return null;
        }

        Game.GetGameViewportClient().GetViewportSize(out var window);
        if (
            window is not { X: > 0f, Y: > 0f }
            || controller?.Player is not LocalPlayer { Size: { X: > 0f, Y: > 0f } size }
        )
        {
            return null;
        }

        return (window.X / window.Y, size.X / size.Y);
    }
}
