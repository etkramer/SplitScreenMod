using System.Runtime.InteropServices;
using Etkramer.SplitScreen.Native;

namespace Etkramer.SplitScreen.Gameplay;

/// <summary>
/// Gives the keyboard and mouse a player of their own if <c>keyboard_player</c> is on in mod.toml.
/// </summary>
/// <remarks>
/// The game sends the keyboard, the mouse and the first controller to the player with controller ID 0.
/// Moving every controller up one ID leaves that player with only the keyboard and mouse.
/// </remarks>
[Script]
public sealed unsafe class SplitScreenInput : Script
{
    /// <summary>
    /// The size of FJoystickInfo, and where its ControllerId is.
    /// </summary>
    const int JoystickSize = 508;
    const int ControllerIdOffset = 8;

    /// <summary>
    /// UWindowsClient::Joysticks, a TArray with an entry for each controller slot.
    /// </summary>
    static readonly IntPtr s_joysticksOffset = GameBuild.Offset(epic: 0x12A3B10, steam: 0x12B90B0);

    /// <summary>
    /// UGameViewportClient::GetForceFeedbackManager, which finds the rumble of the player with this ID.
    /// </summary>
    [UnmanagedFunctionPointer(CallingConvention.ThisCall)]
    delegate IntPtr GetForceFeedbackManagerDelegate(IntPtr self, int controllerId);

    static GetForceFeedbackManagerDelegate? s_getForceFeedbackManagerBase;

    int _lastShift;

    /// <summary>
    /// How many IDs the controllers are moved up. Always 0 in solo, where the game swaps between the
    /// keyboard and the controller.
    /// </summary>
    static int ControllerIdShift =>
        GameState.IsMultiplayer()
        && SplitScreen.Instance.Options.TryGetValue("keyboard_player", out var isOn)
        && Convert.ToBoolean(isOn)
            ? 1
            : 0;

    public override void Main()
    {
        s_getForceFeedbackManagerBase = DetourUtil.NewDetour<GetForceFeedbackManagerDelegate>(
            GameBuild.Offset(epic: 0x3BECA0, steam: 0x3BE0B0),
            GetForceFeedbackManagerDetour
        );
    }

    public override void OnTick()
    {
        var shift = ControllerIdShift;
        SetControllerIds(shift);

        // After a swap, P1 can go back to solo with an ID that neither the keyboard nor their controller has
        if (_lastShift > shift)
        {
            Game.GetEngine().GamePlayers[0].ControllerId = 0;
        }
        _lastShift = shift;
    }

    public override void OnUnload() => SetControllerIds(0);

    static void SetControllerIds(int shift)
    {
        var joysticks = MemUtil.GetPointer<IntPtr>(s_joysticksOffset);
        var count = (int)joysticks[1];
        for (var slot = 0; slot < count; slot++)
        {
            *(int*)(joysticks[0] + slot * JoystickSize + ControllerIdOffset) = slot + shift;
        }
    }

    /// <summary>
    /// Sends rumble to the controller of the player it's for. The game passes the controller's slot here
    /// instead of its ID.
    /// </summary>
    static IntPtr GetForceFeedbackManagerDetour(IntPtr self, int slot) =>
        s_getForceFeedbackManagerBase!(self, slot + ControllerIdShift);
}
