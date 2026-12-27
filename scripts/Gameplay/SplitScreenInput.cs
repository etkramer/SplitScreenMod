using System.Runtime.InteropServices;
using BmSDK;
using BmSDK.Engine;
using BmSDK.GFxUI;
using Etkramer.SplitScreen.Native;

namespace Etkramer.SplitScreen.Gameplay;

/// <summary>
/// Lets one player use the keyboard while the others use controllers. The game shares the keyboard and
/// the first controller between them, and expects only one of the two to be in use at a time.
/// </summary>
/// <remarks>
/// It remembers which one in a single flag that every key from any player sets. With players on
/// different devices it kept changing, and each time the HUD swapped its button icons and stuttered.
/// The detours here therefore answer for each player separately.
/// </remarks>
[Script]
public sealed class SplitScreenInput : Script
{
    /// <summary>
    /// What the game knows about a controller. Only the ID of the player it belongs to matters here.
    /// </summary>
    [StructLayout(LayoutKind.Explicit, Size = 508)]
    struct FJoystickInfo
    {
        [FieldOffset(8)]
        public int ControllerId;
    }

    /// <summary>
    /// UGameViewportClient::GetForceFeedbackManager, which finds the rumble of the player with this ID.
    /// </summary>
    [UnmanagedFunctionPointer(CallingConvention.ThisCall)]
    delegate IntPtr GetForceFeedbackManagerDelegate(IntPtr self, int controllerId);

    static GetForceFeedbackManagerDelegate? s_getForceFeedbackManagerBase;

    /// <summary>
    /// The public overload of FGFxEngine::InputKey, which gets every key and sets the shared flag.
    /// </summary>
    [UnmanagedFunctionPointer(CallingConvention.ThisCall)]
    delegate int InputKeyDelegate(
        IntPtr self,
        int controllerId,
        FName key,
        int inputEvent,
        float amountDepressed,
        bool isGamepad
    );

    static InputKeyDelegate? s_inputKeyBase;

    /// <summary>
    /// Copies the shared flag to P1's PlayerInput every frame. The name isn't original.
    /// </summary>
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    delegate void CopyUsingGamepadDelegate(bool isUsingGamepad);

    /// <summary>
    /// UGFxMoviePlayer::UpdateGamePadStatus, which passes the shared flag to a movie every frame.
    /// </summary>
    [UnmanagedFunctionPointer(CallingConvention.ThisCall)]
    delegate void UpdateGamePadStatusDelegate(IntPtr self, bool isUsingGamepad);

    static UpdateGamePadStatusDelegate? s_updateGamePadStatusBase;

    /// <summary>
    /// Whether the player with controller ID 0 last used a controller instead of the keyboard.
    /// </summary>
    static bool s_isFirstIdOnGamepad;

    int _lastShift;

    /// <summary>
    /// How many IDs to move the controllers up by. The keyboard always has ID 0, so moving them by one
    /// leaves it a player of its own. Solo keeps sharing it with the first controller.
    /// </summary>
    static int ControllerIdShift =>
        GameState.IsMultiplayer() && SplitScreen.Config.FirstControllerPlaysP2 ? 1 : 0;

    /// <summary>
    /// Only the player with ID 0 can have the keyboard, so everyone else always uses a controller.
    /// </summary>
    static bool IsUsingGamepad(LocalPlayer player) =>
        player.ControllerId != 0 || s_isFirstIdOnGamepad;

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
        DetourUtil.NewDetour<CopyUsingGamepadDelegate>(
            GameBuild.Offset(epic: 0xA899F0, steam: 0xA98100),
            CopyUsingGamepadDetour
        );
        s_updateGamePadStatusBase = DetourUtil.NewDetour<UpdateGamePadStatusDelegate>(
            GameBuild.Offset(epic: 0x73F3C0, steam: 0x73DEE0),
            UpdateGamePadStatusDetour
        );
    }

    /// <summary>
    /// Moves the controllers when players join or leave. Runs every tick, since the game can reset the ID
    /// of a controller when it registers it.
    /// </summary>
    public override void OnTick()
    {
        var shift = ControllerIdShift;

        // UWindowsClient::Joysticks, which has an entry for each controller slot
        var address = MemUtil.GetIntPointer(GameBuild.Offset(epic: 0x12A3B10, steam: 0x12B90B0));
        var joysticks = MarshalUtil.ToManaged<TArray<FJoystickInfo>>(address).AsSpan();
        for (var slot = 0; slot < joysticks.Length; slot++)
        {
            joysticks[slot].ControllerId = slot + shift;
        }

        // P1 can have any ID after "Press Start" or a swap
        if (shift != _lastShift)
        {
            var players = Game.GetEngine().GamePlayers;
            for (var i = 0; i < players.Count; i++)
            {
                players[i].ControllerId = i;
            }
        }
        _lastShift = shift;
    }

    /// <summary>
    /// Sends rumble to the right controller. The game asks for it by slot instead of ID, so it would
    /// miss the shift.
    /// </summary>
    static IntPtr GetForceFeedbackManagerDetour(IntPtr self, int slot) =>
        s_getForceFeedbackManagerBase!(self, slot + ControllerIdShift);

    /// <summary>
    /// Remembers the device of the only player who can switch between two.
    /// </summary>
    static int InputKeyDetour(
        IntPtr self,
        int controllerId,
        FName key,
        int inputEvent,
        float amountDepressed,
        bool isGamepad
    )
    {
        if (controllerId == 0)
        {
            s_isFirstIdOnGamepad = isGamepad;
        }

        return s_inputKeyBase!(self, controllerId, key, inputEvent, amountDepressed, isGamepad);
    }

    /// <summary>
    /// Sets every player's own device, which also affects their camera and aiming.
    /// </summary>
    static void CopyUsingGamepadDetour(bool isUsingGamepad)
    {
        foreach (var player in Game.GetEngine().GamePlayers)
        {
            if (player?.Actor is PlayerController { PlayerInput: { } input })
            {
                input.bUsingGamepad = IsUsingGamepad(player);
            }
        }
    }

    /// <summary>
    /// Shows the button icons for the device of the player that the movie belongs to. Menus belong to P1
    /// but everyone can control them, so while one is open the icons follow the last key from any player.
    /// </summary>
    /// <remarks>
    /// This has to include movies without focus, because some menus show their buttons in
    /// <see cref="BmSDK.BmGame.RGFxMovieFrontMost"/>.
    /// </remarks>
    static unsafe void UpdateGamePadStatusDetour(IntPtr self, bool isUsingGamepad)
    {
        var movie = MarshalUtil.ToManaged<GFxMoviePlayer>(&self);
        if (
            movie.GetFocusMovie() is null
            && Game.GetEngine().GamePlayers.ElementAtOrDefault(movie.LocalPlayerOwnerIndex)
                is { } player
        )
        {
            isUsingGamepad = IsUsingGamepad(player);
        }

        s_updateGamePadStatusBase!(self, isUsingGamepad);
    }
}
