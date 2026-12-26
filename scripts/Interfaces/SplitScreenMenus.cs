using System.Runtime.InteropServices;
using BmSDK;
using BmSDK.BmGame;
using Etkramer.SplitScreen.Native;

namespace Etkramer.SplitScreen;

/// <summary>
/// Lets every player control the menus. Each player's input already reaches the focused
/// Scaleform movie, but the game drops all keys that aren't from P1's controller.
/// </summary>
[Script]
public sealed class SplitScreenMenus : Script
{
    // FGFxEngine::InputKey, the private overload that sends a key to one movie
    private static readonly IntPtr InputKeyOffset = GameBuild.Offset(
        epic: 0x745600,
        steam: 0x7440B0
    );

    [UnmanagedFunctionPointer(CallingConvention.ThisCall)]
    private delegate int InputKeyDelegate(
        IntPtr self,
        int controllerId,
        IntPtr focusMovie,
        int keyIndex,
        int keyNumber,
        int inputEvent
    );

    private static InputKeyDelegate? s_inputKeyBase;

    public override void Main()
    {
        s_inputKeyBase = DetourUtil.NewDetour<InputKeyDelegate>(InputKeyOffset, InputKeyDetour);
        base.Main();
    }

    private static int InputKeyDetour(
        IntPtr self,
        int controllerId,
        IntPtr focusMovie,
        int keyIndex,
        int keyNumber,
        int inputEvent
    )
    {
        // Controllers without a player are left alone: "Press Start" can still bind them to P1
        var players = Game.GetEngine().GamePlayers;
        for (var i = 1; i < players.Count; i++)
        {
            if (players[i]?.ControllerId == controllerId)
            {
                controllerId = players[0].ControllerId;
                break;
            }
        }

        return s_inputKeyBase!(self, controllerId, focusMovie, keyIndex, keyNumber, inputEvent);
    }

    // Only P1's controller counts down DelayLiveChecking, which blocks pausing until it's 0
    [Redirect(typeof(RPlayerController), nameof(RPlayerController.ActualPause))]
    private static void ActualPauseRedirect(RPlayerController self)
    {
        (GetOtherPlayersP1(self) ?? self).ActualPause();
    }

    // The pause menu always closes through P1's controller, so it has to be opened there too.
    // Otherwise the game stays paused.
    [Redirect(typeof(RPlayerController), nameof(RPlayerController.OpenPauseMovie))]
    private static void OpenPauseMovieRedirect(
        RPlayerController self,
        FString Screen,
        bool bForcePause
    )
    {
        var p1 = GetOtherPlayersP1(self);
        if (p1 is null)
        {
            self.OpenPauseMovie(Screen, bForcePause);
        }
        else if (p1.PauseMenuMovie is null && !p1.bIsDying)
        {
            p1.OpenPauseMovie(Screen, bForcePause);
        }
    }

    // The map and the predator challenge status also close through P1. The game forwards other
    // players itself, but only if RGameRI.IsMultiplayer() is true, which SplitScreen disables.
    [Redirect(typeof(RPlayerController), nameof(RPlayerController.OpenLevelUpOrMap))]
    private static void OpenLevelUpOrMapRedirect(RPlayerController self) =>
        (GetOtherPlayersP1(self) ?? self).OpenLevelUpOrMap();

    /// <summary>P1's controller if <paramref name="self"/> is another player's, otherwise null.</summary>
    private static RPlayerController? GetOtherPlayersP1(RPlayerController self) =>
        GameState.IsMultiplayer()
        && Game.GetEngine().GamePlayers[0]?.Actor is RPlayerController p1
        && self != p1
            ? p1
            : null;
}
