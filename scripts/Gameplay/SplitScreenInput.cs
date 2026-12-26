using System.Runtime.InteropServices;
using BmSDK;
using BmSDK.Engine;
using Etkramer.SplitScreen.Native;

namespace Etkramer.SplitScreen.Gameplay;

/// <summary>
/// Gives the keyboard and mouse a player of their own if <c>keyboard_player</c> is on in mod.toml, and
/// tracks for each player whether they use a controller.
/// </summary>
/// <remarks>
/// The game sends the keyboard, the mouse and the first controller to the player with controller ID 0.
/// Moving every controller up one ID leaves that player with only the keyboard and mouse.
/// <para>
/// The game also has a single flag for whether a controller is in use, which every key from any player
/// sets. With one player on the keyboard and another on a controller it kept changing, and every change
/// made the HUD swap its button icons, which caused stutters.
/// </para>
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

    /// <summary>
    /// The public overload of FGFxEngine::InputKey, which gets every key first and sets the shared flag.
    /// </summary>
    [UnmanagedFunctionPointer(CallingConvention.ThisCall)]
    delegate int InputKeyDelegate(
        IntPtr self,
        int controllerId,
        FName key,
        int inputEvent,
        int amountDepressed,
        int isGamepad
    );

    static InputKeyDelegate? s_inputKeyBase;

    /// <summary>
    /// Copies the shared flag to P1's PlayerInput. Called every frame. The name is ours.
    /// </summary>
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    delegate int CopyUsingGamepadDelegate(int isUsingGamepad);

    static CopyUsingGamepadDelegate? s_copyUsingGamepadBase;

    /// <summary>
    /// UGFxMoviePlayer::UpdateGamePadStatus, which picks a movie's button icons. Called every frame.
    /// </summary>
    [UnmanagedFunctionPointer(CallingConvention.ThisCall)]
    delegate int UpdateGamePadStatusDelegate(IntPtr self, int isUsingGamepad);

    static UpdateGamePadStatusDelegate? s_updateGamePadStatusBase;

    /// <summary>
    /// GFxMoviePlayer.LocalPlayerOwnerIndex
    /// </summary>
    const int MovieOwnerOffset = 192;

    /// <summary>
    /// Whether the last key with controller ID 0 came from a controller.
    /// </summary>
    static bool s_isFirstIdOnGamepad;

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
        s_inputKeyBase = DetourUtil.NewDetour<InputKeyDelegate>(
            GameBuild.Offset(epic: 0x745B60, steam: 0x744610),
            InputKeyDetour
        );
        s_copyUsingGamepadBase = DetourUtil.NewDetour<CopyUsingGamepadDelegate>(
            GameBuild.Offset(epic: 0xA899F0, steam: 0xA98100),
            CopyUsingGamepadDetour
        );
        s_updateGamePadStatusBase = DetourUtil.NewDetour<UpdateGamePadStatusDelegate>(
            GameBuild.Offset(epic: 0x73F3C0, steam: 0x73DEE0),
            UpdateGamePadStatusDetour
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

    /// <summary>
    /// Only the player with ID 0 can have the keyboard, so everyone else always uses a controller.
    /// </summary>
    static bool IsUsingGamepad(LocalPlayer player) =>
        player.ControllerId != 0 || s_isFirstIdOnGamepad;

    static int InputKeyDetour(
        IntPtr self,
        int controllerId,
        FName key,
        int inputEvent,
        int amountDepressed,
        int isGamepad
    )
    {
        if (controllerId == 0)
        {
            s_isFirstIdOnGamepad = isGamepad != 0;
        }

        return s_inputKeyBase!(self, controllerId, key, inputEvent, amountDepressed, isGamepad);
    }

    static int CopyUsingGamepadDetour(int isUsingGamepad)
    {
        if (!GameState.IsMultiplayer())
        {
            return s_copyUsingGamepadBase!(isUsingGamepad);
        }

        foreach (var player in Game.GetEngine().GamePlayers)
        {
            if (player?.Actor is PlayerController { PlayerInput: { } input })
            {
                input.bUsingGamepad = IsUsingGamepad(player);
            }
        }

        // The game ignores the result
        return 0;
    }

    static int UpdateGamePadStatusDetour(IntPtr self, int isUsingGamepad)
    {
        var players = Game.GetEngine().GamePlayers;
        var owner = *(int*)(self + MovieOwnerOffset);
        if (
            players.Count > 1
            && owner >= 0
            && owner < players.Count
            && players[owner] is { } player
        )
        {
            isUsingGamepad = IsUsingGamepad(player) ? 1 : 0;
        }

        return s_updateGamePadStatusBase!(self, isUsingGamepad);
    }
}
