using System.Runtime.InteropServices;
using BmSDK.BmGame;
using BmSDK.Engine;
using Etkramer.SplitScreen.Native;

namespace Etkramer.SplitScreen.Rendering;

/// <summary>
/// Keeps views from being stretched. Wide views keep the vertical FOV of solo play and tall ones
/// the horizontal FOV, but at most that of a 4:3 window.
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
    internal const float MaxKeptAspect = 4f / 3f;

    /// <summary>
    /// The shape that the game gets to see instead of the window's. Only set while the game updates a
    /// camera or picks its position.
    /// </summary>
    static float? s_aspectOverride;

    /// <summary>
    /// FViewport::GetDesiredAspectRatio, which returns the shape of the window.
    /// </summary>
    [UnmanagedFunctionPointer(CallingConvention.ThisCall)]
    delegate float GetDesiredAspectRatioDelegate(IntPtr viewport);

    static GetDesiredAspectRatioDelegate? s_getDesiredAspectRatioBase;

    /// <summary>
    /// AR3rdPersonCamera::SetFreeCameraConfig, which cameras call when they change their state.
    /// </summary>
    [UnmanagedFunctionPointer(CallingConvention.ThisCall)]
    delegate void SetFreeCameraConfigDelegate(
        IntPtr self,
        R3rdPersonCamera.FFreeCameraConfig config
    );

    static SetFreeCameraConfigDelegate? s_setFreeCameraConfigBase;

    public override void Main()
    {
        s_getDesiredAspectRatioBase = DetourUtil.NewDetour<GetDesiredAspectRatioDelegate>(
            GameBuild.Offset(epic: 0x25A940, steam: 0x25A500),
            GetDesiredAspectRatioDetour
        );
        s_setFreeCameraConfigBase = DetourUtil.NewDetour<SetFreeCameraConfigDelegate>(
            GameBuild.Offset(epic: 0xA2DBE0, steam: 0xA3C4F0),
            SetFreeCameraConfigDetour
        );
    }

    /// <summary>
    /// Makes the game choose the FOV and position of a camera for the player's view instead of the
    /// whole window.
    /// </summary>
    /// <remarks>
    /// The gameplay camera and some camera actors widen their FOV by this shape. On wide
    /// windows, a tall view that keeps all of that width looks zoomed out. The other camera actors
    /// have a fixed FOV and never ask for the shape, so they aren't cropped.
    /// </remarks>
    static float GetDesiredAspectRatioDetour(IntPtr viewport) =>
        s_aspectOverride ?? s_getDesiredAspectRatioBase!(viewport);

    /// <summary>
    /// Makes the game pick the camera position that fits the shape of the player's view.
    /// </summary>
    /// <remarks>
    /// Some configs have a second position for 4:3, further behind the player and less far to the
    /// side. The game chooses by the shape of the window, so tall views would get the one for 16:9
    /// and show the player too close to the edge. Wide views in a 4:3 window would get the one for 4:3.
    /// </remarks>
    static unsafe void SetFreeCameraConfigDetour(
        IntPtr self,
        R3rdPersonCamera.FFreeCameraConfig config
    )
    {
        var camera = MarshalUtil.ToManaged<R3rdPersonCamera>(&self);

        // The state can also change during a camera update, which still needs its shape afterwards
        var previousOverride = s_aspectOverride;
        s_aspectOverride = GetAspects(camera.PCOwner)?.ViewAspect;

        s_setFreeCameraConfigBase!(self, config);

        s_aspectOverride = previousOverride;
    }

    /// <summary>
    /// Gives the camera the shape of its player's view and narrows its FOV in tall views. The game
    /// resets the shape on every update.
    /// </summary>
    /// <remarks>
    /// The FOV is limited during the update, so that camera blends and the temporary cameras that copy
    /// it from CameraCache, for example on death, use the narrowed one. The override must not stay
    /// active, because the engine also uses the shape of the window to place the views.
    /// <para/>
    /// Letterboxed views need the shape too: on ultrawide windows, menu, dialogue and cutscene cameras
    /// ask for 16:9, and the engine would black out the whole screen.
    /// </remarks>
    [Redirect(typeof(R3rdPersonCamera), nameof(R3rdPersonCamera.UpdateCamera))]
    static void UpdateCameraRedirect(R3rdPersonCamera self, float deltaTime)
    {
        if (GetAspects(self.PCOwner) is not var (windowAspect, _, viewAspect))
        {
            self.UpdateCamera(deltaTime);
            return;
        }

        // Never wider than the window, since GetFOVAngleRedirect already widens the FOV of wide views
        s_aspectOverride = MathF.Min(windowAspect, MathF.Max(MaxKeptAspect, viewAspect));

        self.UpdateCamera(deltaTime);

        s_aspectOverride = null;
        self.bConstrainAspectRatio = true;
        self.ConstrainedAspectRatio = viewAspect;
    }

    /// <summary>
    /// Widens the FOV of views that are wider than the window, which would otherwise show less above
    /// and below than solo. CalcSceneView gets the FOV from here.
    /// </summary>
    /// <remarks>
    /// CameraCache must not contain the widened FOV, because the game copies it into temporary
    /// cameras, which would then be widened again.
    /// </remarks>
    [Redirect(typeof(PlayerController), nameof(PlayerController.GetFOVAngle))]
    static float GetFOVAngleRedirect(PlayerController self)
    {
        var fov = self.GetFOVAngle();

        // Other cameras don't get the shape of the view from UpdateCameraRedirect
        if (
            self.PlayerCamera is not R3rdPersonCamera
            || GetAspects(self) is not var (_, stretch, _)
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
    /// Gets the window's aspect ratio, how many times wider the player's view is in comparison, and
    /// the view's own aspect ratio.
    /// </summary>
    /// <returns>Null in solo play, or if a size isn't known yet</returns>
    static (float WindowAspect, float Stretch, float ViewAspect)? GetAspects(
        PlayerController? controller
    )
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

        var windowAspect = window.X / window.Y;
        var stretch = size.X / size.Y;
        return (windowAspect, stretch, windowAspect * stretch);
    }
}
