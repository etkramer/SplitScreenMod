using System.Runtime.InteropServices;
using BmSDK;
using BmSDK.BmGame;
using Etkramer.SplitScreen.Native;

namespace Etkramer.SplitScreen.Interfaces;

/// <summary>
/// Lets every player open and control the menus, and shows the pause effect on every screen.
/// The game only expects P1 to do so.
/// </summary>
/// <remarks>
/// A menu always closes through P1's controller, even if another one opened it. The game would then
/// stay paused, so the redirects here open every menu through P1.
/// </remarks>
[Script]
public sealed class SplitScreenMenus : Script
{
    static RPlayerController? P1 => Game.GetEngine().GamePlayers[0]?.Actor as RPlayerController;

    /// <summary>
    /// The players to copy P1's pause effect to. Empty for anyone but P1, because copying it calls the
    /// same redirect again for each of them.
    /// </summary>
    static IEnumerable<RPlayerController> GetOthersIfP1(RPlayerController self) =>
        self == P1
            ? Game.GetEngine()
                .GamePlayers.Skip(1)
                .Select(player => player?.Actor)
                .OfType<RPlayerController>()
            : [];

    /// <summary>
    /// The private overload of FGFxEngine::InputKey, which sends a key to one Scaleform movie.
    /// </summary>
    [UnmanagedFunctionPointer(CallingConvention.ThisCall)]
    delegate int InputKeyDelegate(
        IntPtr self,
        int controllerId,
        IntPtr focusMovie,
        FName key,
        int inputEvent
    );

    static InputKeyDelegate? s_inputKeyBase;

    public override void Main()
    {
        s_inputKeyBase = DetourUtil.NewDetour<InputKeyDelegate>(
            GameBuild.Offset(epic: 0x745600, steam: 0x7440B0),
            InputKeyDetour
        );
    }

    /// <summary>
    /// Passes every player's keys off as P1's. They already reach the open menu, but Rocksteady
    /// added a check that drops all keys from other controllers.
    /// </summary>
    static int InputKeyDetour(
        IntPtr self,
        int controllerId,
        IntPtr focusMovie,
        FName key,
        int inputEvent
    )
    {
        // Controllers without a player keep their ID, so that "Press Start" can still bind them to P1
        var players = Game.GetEngine().GamePlayers;
        var hasPlayer = players.Any(player => player?.ControllerId == controllerId);

        return s_inputKeyBase!(
            self,
            hasPlayer ? players[0].ControllerId : controllerId,
            focusMovie,
            key,
            inputEvent
        );
    }

    /// <summary>
    /// Lets P1 pause for everyone. The game blocks pausing until DelayLiveChecking reaches 0, but only
    /// counts it down for P1.
    /// </summary>
    [Redirect(typeof(RPlayerController), nameof(RPlayerController.ActualPause))]
    static void ActualPauseRedirect(RPlayerController self) => (P1 ?? self).ActualPause();

    /// <summary>
    /// Opens the pause menu through P1 when the game skips <see cref="RPlayerController.ActualPause"/>,
    /// for example because its window lost focus.
    /// </summary>
    [Redirect(typeof(RPlayerController), nameof(RPlayerController.OpenPauseMovie))]
    static void OpenPauseMovieRedirect(RPlayerController self, FString screen, bool forcePause)
    {
        if (P1 is not { } p1 || self == p1)
        {
            self.OpenPauseMovie(screen, forcePause);
        }
        // The caller only checked its own controller, which never has a menu open
        else if (p1 is { PauseMenuMovie: null, bIsDying: false })
        {
            p1.OpenPauseMovie(screen, forcePause);
        }
    }

    /// <summary>
    /// Opens the map, or the goals of a predator challenge, through P1.
    /// </summary>
    /// <remarks>
    /// The game does this itself if RGameRI.IsMultiplayer() is true, but <see cref="SplitScreen"/>
    /// forces that to false.
    /// </remarks>
    [Redirect(typeof(RPlayerController), nameof(RPlayerController.OpenLevelUpOrMap))]
    static void OpenLevelUpOrMapRedirect(RPlayerController self) => (P1 ?? self).OpenLevelUpOrMap();

    /// <summary>
    /// Turns the black-and-white pause effect on for everyone. Every player has their own, and the
    /// game only turns on P1's.
    /// </summary>
    [Redirect(typeof(RPlayerController), nameof(RPlayerController.StartPausePP))]
    static void StartPausePPRedirect(RPlayerController self)
    {
        self.StartPausePP();
        foreach (var other in GetOthersIfP1(self))
        {
            other.StartPausePP();
        }
    }

    /// <summary>
    /// Fades the effect from <see cref="StartPausePPRedirect"/> out again for everyone.
    /// </summary>
    [Redirect(typeof(RPlayerController), nameof(RPlayerController.StopPausePP))]
    static void StopPausePPRedirect(RPlayerController self, bool keepHudEffect)
    {
        self.StopPausePP(keepHudEffect);
        foreach (var other in GetOthersIfP1(self))
        {
            other.StopPausePP(keepHudEffect);
        }
    }

    /// <summary>
    /// Hides the pause effect on every screen while the brightness option is selected, so that players
    /// can judge the real picture.
    /// </summary>
    /// <remarks>
    /// The menu changes the strength of P1's effect directly, which can't be redirected. It always
    /// calls this function right after.
    /// </remarks>
    [Redirect(typeof(RPlayerController), nameof(RPlayerController.SetCalibrationState))]
    static void SetCalibrationStateRedirect(RPlayerController self, bool state)
    {
        self.SetCalibrationState(state);
        foreach (var other in GetOthersIfP1(self))
        {
            other.CartoonPP.SetValForScalarOne(self.CartoonPP.ScalarOneVal);
            other.CartoonPP.Update(0f);
        }
    }
}
