using BmSDK;
using BmSDK.BmGame;
using BmSDK.Engine;
using Etkramer.SplitScreen.Native;

namespace Etkramer.SplitScreen.Interfaces;

/// <summary>
/// Places the elements of every HUD at the edges of its player's view.
/// </summary>
/// <remarks>
/// The HUD's ActionScript has a layout system for this (rs.misc.Utils.AdjustLayout). It moves every
/// registered clip towards the edge it is closest to, and does so again when the resolution changes.
/// In split screen it used the wrong resolution, and it doesn't know about some of the clips.
/// </remarks>
[Script]
public sealed class SplitScreenHUDLayout : Script
{
    /// <summary>
    /// Where the HUD keeps its modules. Prepended to the paths in <see cref="s_clips"/>.
    /// </summary>
    const string ModuleRoot = "_root.GrandMaster.ModuleMaster";

    /// <summary>
    /// The clips that the layout system doesn't know about or moves in the wrong direction.
    /// </summary>
    /// <remarks>
    /// VerticalShift is the direction in tall views: -1 is up to the edge, 1 is down to it. Without
    /// it, the layout system decides by whether the clip is in the top, middle or bottom third.
    /// </remarks>
    static readonly (string Path, float? VerticalShift)[] s_clips =
    [
        ("Targets.Load.Contents.Compass", null),
        ("HealthBar.Load.levelup", null),
        ("General.Load.HUD.Contents.ClockTimer", null),
        ("General.Load.HUD.Contents.InfoText", null),
        // The origins of these two are far away from what they show
        ("RoomName.Load.RoomName", -1f),
        ("GadgetSelect", 1f),
        // The button prompt is 160 of 384 units below the center, so this keeps its relative height
        ("General.Load.HUD.Contents.MainPrompt", 160f / 384f),
    ];

    /// <summary>
    /// Makes the ActionScript properties screenResolutionX and screenResolutionY return the size of
    /// the movie's viewport, which <see cref="SplitScreenHUD"/> sets to the player's view.
    /// </summary>
    /// <remarks>
    /// GASCapabilitiesCtorFunction::GetMember copies the movie's GViewport to the stack and returns
    /// BufferWidth or BufferHeight. The patch changes which fields it reads.
    /// </remarks>
    public override unsafe void Main()
    {
        // The stack offsets in "mov eax, [esp+...]"
        var x = MemUtil.GetPointer<byte>(GameBuild.Offset(epic: 0xB95B8B, steam: 0xBA48EB));
        var y = MemUtil.GetPointer<byte>(GameBuild.Offset(epic: 0xB95C3C, steam: 0xBA499C));
        if (
            PInvoke.VirtualProtect((nint)x, 1, 0x40, out _)
            && PInvoke.VirtualProtect((nint)y, 1, 0x40, out _)
        )
        {
            *x = 0x3C; // Width
            *y = 0x40; // Height
        }
    }

    /// <summary>
    /// Registers a module's clips with the layout system once the module is loaded.
    /// The HUD removes them again along with the module.
    /// </summary>
    [Redirect(typeof(RHudExtension), nameof(RHudExtension.Init))]
    static bool InitRedirect(
        RHudExtension self,
        RPlayerController rpc,
        FString extensionName,
        FString extensionPath
    )
    {
        var result = self.Init(rpc, extensionName, extensionPath);
        if (self.HostMovie is not { } movie)
        {
            return result;
        }

        var module = self.ExtensionName.ToString();
        foreach (var (path, verticalShift) in s_clips.Where(c => c.Path.Split('.')[0] == module))
        {
            if (verticalShift is { } shift)
            {
                movie.SetVariableNumber($"{ModuleRoot}.{path}.y_shift", shift);
            }

            // AutoAdjustExtension only takes the name of a module, so make the clip look like one
            var clip = movie.GetVariableObject($"{ModuleRoot}.{path}");
            movie.SetVariableObject($"{ModuleRoot}.SplitScreenClip", clip);
            movie.AutoAdjustExtension("SplitScreenClip");
        }

        // The gadget bar was already registered, so this makes the new direction take effect
        movie.SetVariableBool("_root.bAnyNewMovies", true);
        return result;
    }

    /// <summary>
    /// Keeps the reticle of a tracked ninja on its target.
    /// </summary>
    /// <remarks>
    /// The ActionScript multiplies the position by the resolution, but should use the units of the
    /// HUD's 1024x768 stage. The smaller the view, the further off the reticle would be.
    /// </remarks>
    [Redirect(typeof(RHudExtensionExtra), nameof(RHudExtensionExtra.SetReticleScreenLocation))]
    static void SetReticleScreenLocationRedirect(RHudExtensionExtra self, float x, float y)
    {
        if (GameState.IsMultiplayer() && self.RPC?.Player is LocalPlayer player)
        {
            // The whole stage is fitted into the view
            Game.GetGameViewportClient().GetViewportSize(out var window);
            var viewSize = player.Size * window;
            var stageScale = Math.Min(viewSize.X / 1024f, viewSize.Y / 768f);
            x /= stageScale;
            y /= stageScale;
        }

        self.SetReticleScreenLocation(x, y);
    }
}
