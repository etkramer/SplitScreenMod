using System.Numerics;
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
        if (GameState.IsMultiplayer() && TryGetView(self, out _, out var stageScale))
        {
            x /= stageScale;
            y /= stageScale;
        }

        self.SetReticleScreenLocation(x, y);
    }

    /// <summary>
    /// Keeps the compass at the top of tall views.
    /// </summary>
    /// <remarks>
    /// The HUD never moves the compass, level-up banner, room name, countdown timer or info text
    /// itself.
    /// </remarks>
    [Redirect(typeof(RHudExtensionTargets), nameof(RHudExtensionTargets.SetCompassAnglePrivate))]
    static void SetCompassAnglePrivateRedirect(RHudExtensionTargets self, float compassAngle)
    {
        MoveToTop(self, "Contents.Compass", -363f);
        self.SetCompassAnglePrivate(compassAngle);
    }

    /// <summary>
    /// Keeps the level-up banner at the top of tall views.
    /// </summary>
    [Redirect(typeof(RHudExtensionHealth), nameof(RHudExtensionHealth.ShowLevelUpTrigger))]
    static void ShowLevelUpTriggerRedirect(RHudExtensionHealth self, bool show)
    {
        MoveToTop(self, "levelup", 73f);
        self.ShowLevelUpTrigger(show);
    }

    /// <summary>
    /// Keeps the room name and its riddle at the top of tall views.
    /// </summary>
    [Redirect(typeof(RHudExtensionRoomName), nameof(RHudExtensionRoomName.TriggerRoomName))]
    static void TriggerRoomNameRedirect(RHudExtensionRoomName self, FString roomName)
    {
        MoveToTop(self, "RoomName", 375f);
        self.TriggerRoomName(roomName);
    }

    /// <summary>
    /// Keeps the countdown timer at the top of tall views.
    /// </summary>
    [Redirect(typeof(RHudExtensionGeneral), nameof(RHudExtensionGeneral.SetClockTimer))]
    static void SetClockTimerRedirect(
        RHudExtensionGeneral self,
        FString text,
        bool visible,
        bool warning
    )
    {
        MoveToTop(self, "HUD.Contents.ClockTimer", -245.7f);
        self.SetClockTimer(text, visible, warning);
    }

    /// <summary>
    /// Keeps the info text at the top of tall views.
    /// </summary>
    [Redirect(typeof(RHudExtensionGeneral), nameof(RHudExtensionGeneral.SetInfoText))]
    static void SetInfoTextRedirect(
        RHudExtensionGeneral self,
        FString label,
        int justification,
        int textColor
    )
    {
        MoveToTop(self, "HUD.Contents.InfoText", -246.2f);
        self.SetInfoText(label, justification, textColor);
    }

    /// <summary>
    /// Keeps the button prompt in the middle at the same relative height in tall views.
    /// </summary>
    /// <remarks>
    /// The HUD always places it 160 stage units below the center of the view. It isn't an edge
    /// element, so moving it like the others would put it too low.
    /// </remarks>
    [Redirect(typeof(RHudExtensionGeneral), nameof(RHudExtensionGeneral.SetMainPrompt))]
    static void SetMainPromptRedirect(
        RHudExtensionGeneral self,
        int id,
        FString label,
        float alpha,
        float textAlpha
    )
    {
        if (TryGetView(self, out var size, out var stageScale))
        {
            // The clip's parent is 10 units below the center
            var visibleHeight = size.Y / stageScale;
            self.HostMovie.SetVariableNumber(
                $"{self.LocalRootString}.HUD.Contents.MainPrompt._y",
                160f * visibleHeight / 768f - 10f
            );
        }

        self.SetMainPrompt(id, label, alpha, textAlpha);
    }

    /// <summary>
    /// Moves a clip up by the height that a tall view shows above the HUD's stage.
    /// </summary>
    /// <param name="originalY">The clip's position in the movie</param>
    static void MoveToTop(RHudExtension module, string clip, float originalY)
    {
        if (TryGetView(module, out var size, out var stageScale))
        {
            var heightAbove = (size.Y / stageScale - 768f) / 2f;
            module.HostMovie.SetVariableNumber(
                $"{module.LocalRootString}.{clip}._y",
                originalY - heightAbove
            );
        }
    }

    /// <summary>
    /// Gets the size of the player's view in pixels, and how many pixels a unit of the HUD's
    /// 1024x768 stage takes up. The stage is fitted into the view as a whole.
    /// </summary>
    static bool TryGetView(RHudExtension module, out Vector2 size, out float stageScale)
    {
        size = default;
        if (module.RPC?.Player is LocalPlayer player)
        {
            Game.GetGameViewportClient().GetViewportSize(out var window);
            size = player.Size * window;
        }

        stageScale = Math.Min(size.X / 1024f, size.Y / 768f);
        return stageScale > 0f;
    }
}
