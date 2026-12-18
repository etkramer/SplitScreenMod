using System.Numerics;
using BmSDK;
using BmSDK.BmGame;
using BmSDK.Engine;

namespace Etkramer.SplitScreen.World;

/// <summary>
/// Solo, the game slows the whole world while you fly the remote control batarang.
/// <see cref="RemoveSlowMoComponent"/> blocks that in co-op, so this slows down just the
/// batarang by the same amount.
/// </summary>
[ScriptComponent(AutoAttach = true)]
public sealed class SplitScreenBatarangComponent : ScriptComponent<RBatarangProjectile_Controllable>
{
    private const string HomingState = "Homing";

    private bool _stretchedTimer;
    private float _velocityScale = 1f;

    [ComponentRedirect(nameof(RBatarangProjectile_Controllable.Tick), State = HomingState)]
    private void HomingTick(float deltaTime)
    {
        RestoreVelocity();

        // Without a camera the game ends the flight in this tick
        if (!GameState.IsMultiplayer() || Owner.TrackingCam is null)
        {
            Owner.Tick(deltaTime);
            return;
        }

        var scale = Owner.TrackingCam.FlightGameSpeed;

        // Timers ignore the scaled delta time
        if (!_stretchedTimer)
        {
            _stretchedTimer = true;
            Owner.SetTimer(
                Owner.ControlledTime / scale,
                false,
                nameof(Owner.HomingFinished),
                Owner
            );
        }

        // The flip needs both triggers within 0.1 s of world time, which solo slows down too
        var lostTime = deltaTime * (1f - scale);
        Owner.LastBrakeTime += lostTime;
        Owner.LastBoostTime += lostTime;

        // The 180 flip already computes its Velocity from the real delta time
        var isFlipping = Owner.bFlipBatarang || Owner.FlipBatarangTimer > 0f;

        Owner.Tick(deltaTime * scale);

        // Tick sets Velocity to full speed every time and physics applies it with the real delta time
        if (!isFlipping && Owner.IsInState(HomingState))
        {
            Owner.Velocity *= scale;
            _velocityScale = scale;
        }
    }

    [ComponentRedirect(nameof(RBatarangProjectile_Controllable.Touch))]
    private void Touch(
        Actor other,
        PrimitiveComponent otherComp,
        Vector3 hitLocation,
        Vector3 hitNormal
    )
    {
        RestoreVelocity();
        Owner.Touch(other, otherComp, hitLocation, hitNormal);
    }

    [ComponentRedirect(nameof(RBatarangProjectile_Controllable.HitWall))]
    private void HitWall(Vector3 hitNormal, Actor other, PrimitiveComponent wallComp)
    {
        RestoreVelocity();
        Owner.HitWall(hitNormal, other, wallComp);
    }

    [ComponentRedirect(nameof(RBatarangProjectile_Controllable.EndState), State = HomingState)]
    private void HomingEndState(FName nextStateName)
    {
        RestoreVelocity();
        Owner.EndState(nextStateName);
    }

    /// <summary>
    /// Undoes the slowed velocity, since impacts and the flight after Homing use it.
    /// </summary>
    private void RestoreVelocity()
    {
        if (_velocityScale < 1f)
        {
            Owner.Velocity /= _velocityScale;
            _velocityScale = 1f;
        }
    }
}

/// <summary>
/// Solo, the game slows the whole world while you aim a second line from the line launcher.
/// <see cref="RemoveSlowMoComponent"/> blocks that in co-op, so this slows down just the
/// slide of the aiming player by the same amount. Their animations keep playing at normal speed.
/// </summary>
[ScriptComponent(AutoAttach = true)]
public sealed class SplitScreenLineLauncherComponent
    : ScriptComponent<RSpecialMoveInstance_LineLauncher>
{
    private const string ZipLineState = "ZipLine";

    // Literals in the game's StartAiming and StopAiming
    private const float SlowDownDuration = 0.25f;
    private const float SpeedUpDuration = 0.5f;

    private bool _wasAiming;
    private float _transitionTime;
    private Vector3 _fullVelocity;

    /// <summary>
    /// The game speed that solo would have now, applied only to the player's slide.
    /// </summary>
    public float SpeedScale { get; private set; } = 1f;

    // The other sliding states call this version too
    [ComponentRedirect(
        nameof(RSpecialMoveInstance_LineLauncher.UpdateSpecialMove),
        State = ZipLineState
    )]
    private bool ZipLineUpdateSpecialMove(float deltaTime)
    {
        RestoreVelocity();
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
    private void ZipLineBeginState(FName previousStateName)
    {
        RestoreVelocity();
        Owner.BeginState(previousStateName);
    }

    // The tightrope prompt checks for space where this velocity leads
    [ComponentRedirect(
        nameof(RSpecialMoveInstance_LineLauncher.GetHelpPrompt),
        State = ZipLineState
    )]
    private void ZipLineGetHelpPrompt(RHUDPrompt helpPrompt, bool kismetHelpOn)
    {
        RestoreVelocity();
        Owner.GetHelpPrompt(helpPrompt, kismetHelpOn);
    }

    // Dropping off or firing again carries the player's velocity over
    [ComponentRedirect(
        nameof(RSpecialMoveInstance_LineLauncher.HandleAction),
        State = ZipLineState
    )]
    private void ZipLineHandleAction(FName actionName)
    {
        RestoreVelocity();
        Owner.HandleAction(actionName);
    }

    /// <summary>
    /// Makes kicks wind up later, since their animation isn't slowed like in solo.
    /// Kicks land at a fixed range, so only the time until then is scaled.
    /// </summary>
    private float ScaleKickTime(float time)
    {
        var rangeTime = Owner.MyConfig.KickRange / Owner.CurrentSpeed;
        return Math.Min(time, time * SpeedScale + rangeTime * (1f - SpeedScale));
    }

    /// <summary>
    /// Undoes the slowed velocity, since kicks and drops use it.
    /// </summary>
    private void RestoreVelocity()
    {
        if (SpeedScale < 1f)
        {
            Owner.Player.Velocity = _fullVelocity;
        }
    }

    /// <summary>
    /// Fades like the game's ChangeGameSpeedOverTime.
    /// </summary>
    private void UpdateSpeedScale(float deltaTime)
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

            // Remembered for frames that don't move the player
            if (SpeedScale >= 1f)
            {
                _fullVelocity = Owner.Player.Velocity;
            }

            SpeedScale = progress < 1f ? SpeedScale + progress * (target - SpeedScale) : target;
            _transitionTime -= deltaTime;
        }
    }
}

/// <summary>
/// Slows down the cameras in co-op to match the slowed gadgets
/// (see <see cref="SplitScreenBatarangComponent"/> and <see cref="SplitScreenLineLauncherComponent"/>).
/// </summary>
public static class SplitScreenGadgetCameras
{
    [Redirect(typeof(RBatarangCamera), nameof(RBatarangCamera.Init))]
    private static void BatarangCameraInitRedirect(RBatarangCamera self, Actor projectile)
    {
        if (GameState.IsMultiplayer() && projectile is RBatarangProjectile_Controllable)
        {
            // Init starts the shake and sets FlightGameSpeed to this same value
            ref var shake = ref self.ScreenShakeSettings;
            shake.LocFrequency *= self.MinFlightGameSpeed;
            shake.RotFrequency *= self.MinFlightGameSpeed;
        }

        self.Init(projectile);
    }

    [Redirect(typeof(RBatarangCamera), nameof(RBatarangCamera.Tick), State = "Tracking")]
    private static void BatarangCameraTickRedirect(RBatarangCamera self, float deltaTime)
    {
        if (GameState.IsMultiplayer() && self.TrackingBatarang is RBatarangProjectile_Controllable)
        {
            deltaTime *= self.FlightGameSpeed;
        }

        self.Tick(deltaTime);
    }

    // Solo, the shot after a flight starts in slow motion, which makes it last this much longer
    [Redirect(typeof(RBatarangCamera), nameof(RBatarangCamera.BeginState), State = "Pausing")]
    private static void BatarangCameraPauseRedirect(RBatarangCamera self, FName previousStateName)
    {
        self.BeginState(previousStateName);

        // Boss hits cut away almost at once on purpose
        var duration = self
            .Timers.FirstOrDefault(timer => timer.FuncName == nameof(RBatarangCamera.FinishUp))
            .Rate;
        if (
            GameState.IsMultiplayer()
            && self.TrackingBatarang is RBatarangProjectile_Controllable
            && duration >= 1f
        )
        {
            self.SetTimer(duration + 0.4f, false, nameof(RBatarangCamera.FinishUp));
        }
    }

    // The camera trails by a distance that depends on speed, so it would catch up with the slowed player
    [Redirect(typeof(R3rdPersonCamera), nameof(R3rdPersonCamera.Tick))]
    private static void PlayerCameraTickRedirect(R3rdPersonCamera self, float deltaTime)
    {
        if (
            self.PCOwner?.Pawn is RPawnPlayer
            {
                CurrentSpecialMove: RSpecialMoveInstance_LineLauncher move
            }
        )
        {
            var slide = move
                .ScriptComponents.OfType<SplitScreenLineLauncherComponent>()
                .FirstOrDefault();
            deltaTime *= slide?.SpeedScale ?? 1f;
        }

        self.Tick(deltaTime);
    }
}
