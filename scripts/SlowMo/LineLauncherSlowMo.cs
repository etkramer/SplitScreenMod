using System.Numerics;
using BmSDK;
using BmSDK.BmGame;
using BmSDK.Engine;

namespace Etkramer.SplitScreen.SlowMo;

/// <summary>
/// Solo, the game slows the whole world while you aim a second line from the line launcher.
/// <see cref="RemoveSlowMoComponent"/> blocks that in co-op, so this slows down just the
/// slide of the aiming player by the same amount. Their animations keep playing at normal speed.
/// </summary>
[ScriptComponent(AutoAttach = true)]
public sealed class SplitScreenLineLauncherComponent
    : ScriptComponent<RSpecialMoveInstance_LineLauncher>
{
    const string ZipLineState = "ZipLine";

    // Literals in the game's StartAiming and StopAiming
    const float SlowDownDuration = 0.25f;
    const float SpeedUpDuration = 0.5f;

    bool _wasAiming;
    float _transitionTime;
    Vector3 _fullVelocity;

    /// <summary>
    /// The game speed that solo would have now, applied only to the player's slide.
    /// </summary>
    public float SpeedScale { get; private set; } = 1f;

    // The other sliding states call this version too
    [ComponentRedirect(
        nameof(RSpecialMoveInstance_LineLauncher.UpdateSpecialMove),
        State = ZipLineState
    )]
    bool ZipLineUpdateSpecialMove(float deltaTime)
    {
        RestoreVelocity();
        // Remembered for frames that don't move the player
        _fullVelocity = Owner.Player.Velocity;
        UpdateSpeedScale(deltaTime);
        if (SpeedScale >= 1f)
        {
            return Owner.UpdateSpecialMove(deltaTime);
        }

        var player = Owner.Player;
        var config = Owner.MyConfig;
        var (kickTime, leftKickTime, rightKickTime) = (
            config.KickTime,
            config.LeftKickTime,
            config.RightKickTime
        );
        config.KickTime = ScaleKickTime(kickTime);
        config.LeftKickTime = ScaleKickTime(leftKickTime);
        config.RightKickTime = ScaleKickTime(rightKickTime);

        var result = Owner.UpdateSpecialMove(deltaTime * SpeedScale);

        config.KickTime = kickTime;
        config.LeftKickTime = leftKickTime;
        config.RightKickTime = rightKickTime;

        // The game moves the player by this velocity with the real delta time
        if (
            player.CurrentSpecialMove == Owner
            && player.Anim.MovementOutput.ProceduralMovement.OverrideTranslationVelocityEnabled
        )
        {
            _fullVelocity = player.Velocity;
            player.Velocity = _fullVelocity * SpeedScale;
            player.OverrideTranslationVelocity(player.Velocity);
        }

        return result;
    }

    // Kicking returns to ZipLine before it calls the update above, and the slide starts at this velocity
    [ComponentRedirect(nameof(RSpecialMoveInstance_LineLauncher.BeginState), State = ZipLineState)]
    void ZipLineBeginState(FName previousStateName)
    {
        RestoreVelocity();
        Owner.BeginState(previousStateName);
    }

    // The tightrope prompt checks for space where this velocity leads
    [ComponentRedirect(
        nameof(RSpecialMoveInstance_LineLauncher.GetHelpPrompt),
        State = ZipLineState
    )]
    void ZipLineGetHelpPrompt(RHUDPrompt helpPrompt, bool kismetHelpOn)
    {
        RestoreVelocity();
        Owner.GetHelpPrompt(helpPrompt, kismetHelpOn);
    }

    // Dropping off or firing again carries the player's velocity over
    [ComponentRedirect(
        nameof(RSpecialMoveInstance_LineLauncher.HandleAction),
        State = ZipLineState
    )]
    void ZipLineHandleAction(FName actionName)
    {
        RestoreVelocity();
        Owner.HandleAction(actionName);
    }

    /// <summary>
    /// Makes kicks wind up later, since their animation isn't slowed like in solo.
    /// Kicks land at a fixed range, so only the time until then is scaled.
    /// </summary>
    /// <remarks>
    /// The game measures the kick time until a box around the player touches the thug, so the
    /// range has to be measured from there too.
    /// </remarks>
    float ScaleKickTime(float time)
    {
        // GetKickTarget's box is 2.5 times as wide as the player, and thugs have a radius of 10
        var touchDistance = Owner.Player.CylinderComponent.CollisionRadius * 2.5f + 10f;
        var rangeTime = (Owner.MyConfig.KickRange - touchDistance) / Owner.CurrentSpeed;
        return Math.Clamp(time * SpeedScale + rangeTime * (1f - SpeedScale), 0f, time);
    }

    /// <summary>
    /// Undoes the slowed velocity, since kicks and drops use it.
    /// </summary>
    void RestoreVelocity()
    {
        if (SpeedScale < 1f)
        {
            Owner.Player.Velocity = _fullVelocity;
        }
    }

    /// <summary>
    /// Fades like the game's ChangeGameSpeedOverTime.
    /// </summary>
    void UpdateSpeedScale(float deltaTime)
    {
        var isAiming = GameState.IsMultiplayer() && Owner.bAiming;
        if (isAiming != _wasAiming)
        {
            _wasAiming = isAiming;
            _transitionTime = isAiming ? SlowDownDuration : SpeedUpDuration;
        }

        if (_transitionTime > 0f)
        {
            var target = isAiming ? Owner.SlowMoFactor : 1f;
            var progress = Math.Min(deltaTime / _transitionTime, 1f);

            SpeedScale = progress < 1f ? SpeedScale + progress * (target - SpeedScale) : target;
            _transitionTime -= deltaTime;
        }
    }
}

/// <summary>
/// Slows down the cameras in co-op to match <see cref="SplitScreenLineLauncherComponent"/>.
/// </summary>
public static class SplitScreenLineLauncherCamera
{
    // The camera trails by a distance that depends on speed, so it would catch up with the slowed player
    [Redirect(typeof(R3rdPersonCamera), nameof(R3rdPersonCamera.Tick))]
    static void PlayerCameraTickRedirect(R3rdPersonCamera self, float deltaTime)
    {
        if (
            self.PCOwner?.Pawn is RPawnPlayer
            {
                CurrentSpecialMove: RSpecialMoveInstance_LineLauncher move
            }
        )
        {
            deltaTime *=
                move.GetScriptComponent<SplitScreenLineLauncherComponent>()?.SpeedScale ?? 1f;
        }

        self.Tick(deltaTime);
    }
}
