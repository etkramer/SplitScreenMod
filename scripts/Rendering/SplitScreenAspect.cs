using BmSDK.BmGame;
using BmSDK.Engine;

namespace Etkramer.SplitScreen.Rendering;

/// <summary>
/// Keeps views from being stretched. Wide views keep the vertical FOV of solo play and tall ones
/// the horizontal FOV, so neither shows less.
/// </summary>
/// <remarks>
/// The native ULocalPlayer::CalcSceneView gives every view the shape of the whole window,
/// unless the player's camera has its own aspect ratio. It then treats the FOV as horizontal,
/// so wide views would show less above and below.
/// </remarks>
[Script]
public sealed class SplitScreenAspect : Script
{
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
    /// Widens the FOV of views that are wider than the window, which would otherwise show less above
    /// and below than solo. CalcSceneView gets the FOV from here.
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
            self.PlayerCamera is not R3rdPersonCamera
            || GetAspects(self) is not var (_, stretch)
            || stretch <= 1f
        )
        {
            return fov;
        }

        var halfFov = float.DegreesToRadians(fov) / 2f;
        var widened = 2f * MathF.Atan(MathF.Tan(halfFov) * stretch);

        // The range that the game's own SetFOV allows
        return Math.Clamp(float.RadiansToDegrees(widened), 1f, 170f);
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
