using BmSDK;
using BmSDK.BmGame;
using BmSDK.Engine;
using Etkramer.SplitScreen.Native;

namespace Etkramer.SplitScreen.Interfaces;

/// <summary>
/// Places the elements of every HUD at the edges of its player's view.
/// </summary>
/// <remarks>
/// The HUD's ActionScript (rs.misc.Utils.AdjustLayout) can do this for any shape, but asks for the
/// screen resolution and gets the size of the whole window. In views with another shape, elements
/// ended up outside the view or too close to its middle.
/// </remarks>
[Script]
public sealed class SplitScreenHUDLayout : Script
{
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
            PInvoke.VirtualProtect((IntPtr)x, 1, 0x40, out _)
            && PInvoke.VirtualProtect((IntPtr)y, 1, 0x40, out _)
        )
        {
            *x = 0x3C; // Width
            *y = 0x40; // Height
        }
    }

    /// <summary>
    /// Keeps the gadget bar at the bottom of tall views. Only the gadget bar calls this function.
    /// </summary>
    /// <remarks>
    /// The HUD moves an element up or down depending on where its origin is, and the origin of the
    /// gadget bar is at the top.
    /// </remarks>
    [Redirect(typeof(RGFxMovieHudExtendable), nameof(RGFxMovieHudExtendable.AutoAdjustExtension))]
    static void AutoAdjustExtensionRedirect(RGFxMovieHudExtendable self, FString extensionName)
    {
        self.SetModuleFlagInt(extensionName, "y_shift", 1);
        self.AutoAdjustExtension(extensionName);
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
            Game.GetGameViewportClient().GetViewportSize(out var viewportSize);
            var viewSize = player.Size * viewportSize;
            var stageScale = Math.Min(viewSize.X / 1024f, viewSize.Y / 768f);
            if (stageScale > 0f)
            {
                x /= stageScale;
                y /= stageScale;
            }
        }

        self.SetReticleScreenLocation(x, y);
    }
}
