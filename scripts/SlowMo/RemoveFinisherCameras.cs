using System.Numerics;
using BmSDK;
using BmSDK.BmGame;
using BmSDK.Engine;

namespace Etkramer.SplitScreen.SlowMo;

/// <summary>
/// Keeps the normal camera during finishers in co-op. Their cameras are made for slow motion, which
/// <see cref="RemoveSlowMoComponent"/> blocks, so they would move and cut too fast. Solo is untouched.
/// </summary>
/// <remarks>
/// Only the cameras are skipped. The game's own checks for a final blow must still pass,
/// because they also decide the damage.
/// </remarks>
[Script]
public sealed class RemoveFinisherCameras : Script
{
    /// <summary>
    /// Skips the scripted cameras of the last strike, counter or takedown in a fight.
    /// </summary>
    [Redirect(typeof(RPlayerController), nameof(RPlayerController.StartDeathCutscene))]
    private static void StartDeathCutsceneRedirect(
        RPlayerController self,
        RPawn focusPawn,
        RPawn killerPawn,
        RPawnPlayerCombat.FStrikeInfo strikeInfo,
        Class cutsceneCam,
        float timeUntilImpact
    )
    {
        if (!GameState.IsMultiplayer())
        {
            self.StartDeathCutscene(
                focusPawn,
                killerPawn,
                strikeInfo,
                cutsceneCam,
                timeUntilImpact
            );
        }
    }

    /// <summary>
    /// Skips the cameras for the last thug falling to his death and for Robin's gadget finishers.
    /// </summary>
    [Redirect(typeof(RPlayerController), nameof(RPlayerController.StartBatmanCutscene))]
    private static void StartBatmanCutsceneRedirect(
        RPlayerController self,
        RPawn focusPawn,
        RBmBatmanCutscene.BatmanCutsceneType cutsceneType
    )
    {
        if (!GameState.IsMultiplayer())
        {
            self.StartBatmanCutscene(focusPawn, cutsceneType);
        }
    }

    /// <summary>
    /// Skips the camera that follows a batarang thrown as the final blow of a fight.
    /// </summary>
    /// <remarks>
    /// The only other caller is the follow camera a player can ask for on an aimed throw, which is
    /// never a combo batarang. The remote control batarang calls BatarangCamera directly.
    /// </remarks>
    [Redirect(typeof(RBatarang), nameof(RBatarang.NewBatarangCam))]
    private static void NewBatarangCamRedirect(RBatarang self)
    {
        if (!GameState.IsMultiplayer() || self.LastProjectile is not { bComboBatarang: true })
        {
            self.NewBatarangCam();
        }
    }

    /// <summary>
    /// Skips the camera for the last silent takedown in a room.
    /// </summary>
    /// <remarks>
    /// Blocking only StartBatmanCutscene would leave bPlayedFinaleCamera set, and the takedown
    /// would then never return its own camera to the player.
    /// </remarks>
    [Redirect(typeof(RStealthTakeDownStage), nameof(RStealthTakeDownStage.FinaleCamera))]
    private static void FinaleCameraRedirect(RStealthTakeDownStage self)
    {
        if (!GameState.IsMultiplayer())
        {
            self.FinaleCamera();
        }
    }

    /// <summary>
    /// Skips the animated cameras that some finishers use instead. Returning false is what the game
    /// does when a wall blocks the shot, so every move can handle it.
    /// </summary>
    [Redirect(typeof(RCombatMove_BatmanAttack), nameof(RCombatMove_BatmanAttack.PlayCameraAnim))]
    private static bool PlayCameraAnimRedirect(
        RCombatMove_BatmanAttack self,
        Vector3 camRootLocation,
        Rotator camRootRotation,
        FName animName,
        AnimSet animSet,
        bool camMirrored,
        float fov,
        bool hardCut,
        float blendInTime
    )
    {
        return !GameState.IsMultiplayer()
            && self.PlayCameraAnim(
                camRootLocation,
                camRootRotation,
                animName,
                animSet,
                camMirrored,
                fov,
                hardCut,
                blendInTime
            );
    }
}
