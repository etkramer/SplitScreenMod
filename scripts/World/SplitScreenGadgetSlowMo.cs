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
/// <remarks>
/// The native AActor::TickAuthoritative runs the script Tick, then the timers, LifeSpan and physics,
/// all with the real delta time. Scaling it for the script Tick therefore only slows steering, boosting
/// and the flip's progress. Everything else needs its own correction in <see cref="HomingTick"/>.
/// </remarks>
[ScriptComponent(AutoAttach = true)]
public sealed class SplitScreenBatarangComponent : ScriptComponent<RBatarangProjectile_Controllable>
{
    const string HomingState = "Homing";

    float _velocityScale = 1f;

    /// <summary>
    /// Slows an actor's running timers, since they get the real delta time.
    /// Call this after every Tick, which can start new ones.
    /// </summary>
    /// <remarks>
    /// Writes the field directly, because ModifyTimerTimeDilation is stripped from the PC builds.
    /// </remarks>
    public static void SlowTimers(Actor actor, float scale)
    {
        foreach (ref var timer in actor.Timers.AsSpan())
        {
            timer.TimerTimeDilation = scale;
        }
    }

    /// <summary>
    /// Slows the velocity, unless it already is, since physics moves the batarang by it
    /// with the real delta time. <see cref="RestoreVelocity"/> undoes this.
    /// </summary>
    void SlowVelocity(float scale)
    {
        if (_velocityScale == 1f)
        {
            Owner.Velocity *= scale;
            _velocityScale = scale;
        }
    }

    /// <summary>
    /// Undoes the slowed velocity, since impacts and the flight after Homing use it.
    /// Must run before any game code that reads it.
    /// </summary>
    void RestoreVelocity()
    {
        if (_velocityScale < 1f)
        {
            Owner.Velocity /= _velocityScale;
            _velocityScale = 1f;
        }
    }

    /// <summary>
    /// Runs one tick of the steered flight in slowed time. Homing is the state in which the player
    /// has control; it lasts 10 s of game time, about 33 s of real time.
    /// </summary>
    [ComponentRedirect(nameof(RBatarangProjectile_Controllable.Tick), State = HomingState)]
    void HomingTick(float deltaTime)
    {
        RestoreVelocity();

        // Without a camera the game ends the flight in this tick
        if (!GameState.IsMultiplayer() || Owner.TrackingCam is null)
        {
            Owner.Tick(deltaTime);
            return;
        }

        var scale = Owner.TrackingCam.FlightGameSpeed;

        // The flip needs both triggers within 0.1 s of world time, which solo slows down too
        var lostTime = deltaTime * (1f - scale);
        Owner.LastBrakeTime += lostTime;
        Owner.LastBoostTime += lostTime;

        // The 180 flip computes its Velocity from the real delta time, so Tick leaves it already slowed
        if (Owner.bFlipBatarang || Owner.FlipBatarangTimer > 0f)
        {
            SlowVelocity(scale);
        }

        Owner.Tick(deltaTime * scale);

        // The engine subtracts the real delta time after Tick
        Owner.LifeSpan += lostTime;

        SlowTimers(Owner, scale);

        // Otherwise Tick sets Velocity to full speed and physics applies it with the real delta time
        if (Owner.IsInState(HomingState))
        {
            SlowVelocity(scale);
        }
    }

    /// <summary>
    /// Touch pushes and ricochets with the batarang's velocity. Physics calls it after Tick,
    /// but the game's extra hit check also calls it during Tick.
    /// </summary>
    [ComponentRedirect(nameof(RBatarangProjectile_Controllable.Touch))]
    void Touch(Actor other, PrimitiveComponent otherComp, Vector3 hitLocation, Vector3 hitNormal)
    {
        RestoreVelocity();
        Owner.Touch(other, otherComp, hitLocation, hitNormal);
    }

    /// <summary>
    /// Like <see cref="Touch"/>, but for walls and other blocking actors.
    /// </summary>
    [ComponentRedirect(nameof(RBatarangProjectile_Controllable.HitWall))]
    void HitWall(Vector3 hitNormal, Actor other, PrimitiveComponent wallComp)
    {
        RestoreVelocity();
        Owner.HitWall(hitNormal, other, wallComp);
    }

    /// <summary>
    /// The batarang flies on at its last velocity once the player loses control. The game only resets
    /// velocities below 500, so a slowed boost would stay slow.
    /// </summary>
    [ComponentRedirect(nameof(RBatarangProjectile_Controllable.EndState), State = HomingState)]
    void HomingEndState(FName nextStateName)
    {
        RestoreVelocity();
        Owner.EndState(nextStateName);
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
    const string ZipLineState = "ZipLine";

    // Literals in the game's StartAiming and StopAiming
    const float SlowDownDuration = 0.25f;
    const float SpeedUpDuration = 0.5f;

    // Default of the game's SlowMoFactor
    const float AimingSpeed = 0.2f;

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
    /// Hands the slow motion over to <see cref="FadeOut"/> when the player leaves the line.
    /// Not for takedowns, since the victim isn't slowed.
    /// </summary>
    [ComponentRedirect(nameof(RSpecialMoveInstance_LineLauncher.TurnOffRopes))]
    void TurnOffRopes()
    {
        if (SpeedScale < 1f && !Owner.bTakedownMode)
        {
            RestoreVelocity();
            Owner.Player.Anim.GlobalTimeScale = SpeedScale;
        }

        Owner.TurnOffRopes();
    }

    /// <summary>
    /// Fades out the slow motion after the player left the line while aiming. Unlike during the slide,
    /// this also slows their animations, since falling and firing the line are moved by them.
    /// </summary>
    public static void FadeOut(RPawnPlayer player, float deltaTime)
    {
        if (player.Anim.GlobalTimeScale < 1f)
        {
            // Literal in the game's StopSloMoFromFlip, after firing a second line
            var duration =
                player.CurrentSpecialMove is RSpecialMoveInstance_LineLauncher
                    ? 1.3f
                    : SpeedUpDuration;
            var step = (1f - AimingSpeed) * deltaTime / duration;
            player.Anim.GlobalTimeScale = Math.Min(player.Anim.GlobalTimeScale + step, 1f);
        }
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
/// Slows down the cameras in co-op to match the slowed gadgets
/// (see <see cref="SplitScreenBatarangComponent"/> and <see cref="SplitScreenLineLauncherComponent"/>).
/// </summary>
public static class SplitScreenGadgetCameras
{
    /// <summary>
    /// Slows what the batarang camera hands to the player's camera, which ticks in real time:
    /// the screen shake and the 0.2 s blend from the player.
    /// </summary>
    [Redirect(typeof(RBatarangCamera), nameof(RBatarangCamera.Init))]
    static void BatarangCameraInitRedirect(RBatarangCamera self, Actor projectile)
    {
        if (!GameState.IsMultiplayer() || projectile is not RBatarangProjectile_Controllable)
        {
            self.Init(projectile);
            return;
        }

        // Init starts the shake and sets FlightGameSpeed to this same value
        var speed = self.MinFlightGameSpeed;
        ref var shake = ref self.ScreenShakeSettings;
        shake.LocFrequency *= speed;
        shake.RotFrequency *= speed;
        shake.TimeDuration /= speed;

        self.Init(projectile);

        // Init also starts the blend from the player and overwrites CameraBlendSpeed
        if (self.Owner is RPlayerController { PlayerCamera: { } playerCamera })
        {
            playerCamera.BlendTimeToGo /= speed;
            playerCamera.BlendParams.BlendTime /= speed;
        }
    }

    /// <summary>
    /// Runs the batarang camera at the game speed it asks for. Tracking is the flight, Pausing the shot
    /// after it, in which the game fades <see cref="RBatarangCamera.CurrentGameSpeed"/> back to 1.
    /// </summary>
    /// <remarks>
    /// The camera keeps updating that value even though co-op blocks its calls to SetGameSpeed.
    /// </remarks>
    [Redirect(typeof(RBatarangCamera), nameof(RBatarangCamera.Tick), State = "Tracking")]
    [Redirect(typeof(RBatarangCamera), nameof(RBatarangCamera.Tick), State = "Pausing")]
    static void BatarangCameraTickRedirect(RBatarangCamera self, float deltaTime)
    {
        // Init removes SlowDownDuration only for the remote batarang, which can be gone by now
        if (!GameState.IsMultiplayer() || self.SlowDownDuration > 0f || self.bFinished)
        {
            self.Tick(deltaTime);
            return;
        }

        var speed = self.CurrentGameSpeed;
        self.Tick(deltaTime * speed);

        // FinishUp ends the slow motion
        if (!self.bFinished)
        {
            SplitScreenBatarangComponent.SlowTimers(self, speed);
        }
    }

    // The camera trails by a distance that depends on speed, so it would catch up with the slowed player
    [Redirect(typeof(R3rdPersonCamera), nameof(R3rdPersonCamera.Tick))]
    static void PlayerCameraTickRedirect(R3rdPersonCamera self, float deltaTime)
    {
        if (self.PCOwner?.Pawn is RPawnPlayer { Anim: { } anim } player)
        {
            // OnTick can run twice per frame, so the fade runs here
            SplitScreenLineLauncherComponent.FadeOut(player, deltaTime);
            deltaTime *= anim.GlobalTimeScale;

            if (player.CurrentSpecialMove is RSpecialMoveInstance_LineLauncher move)
            {
                deltaTime *=
                    move.GetScriptComponent<SplitScreenLineLauncherComponent>()?.SpeedScale ?? 1f;
            }
        }

        self.Tick(deltaTime);
    }

    // Firing a second line plays a camera animation that has to stay in sync with the player's
    [Redirect(typeof(RInGameCinematicCam), nameof(RInGameCinematicCam.Tick), State = "Playing")]
    static void CinematicCameraTickRedirect(RInGameCinematicCam self, float deltaTime) =>
        self.Tick(deltaTime * GetFadeSpeed(self.Owner as RPlayerController));

    // Blends between cameras
    [Redirect(typeof(R3rdPersonCamera), nameof(R3rdPersonCamera.UpdateCamera))]
    static void PlayerCameraUpdateRedirect(R3rdPersonCamera self, float deltaTime) =>
        self.UpdateCamera(deltaTime * GetFadeSpeed(self.PCOwner));

    // The game resets the time scale here, which would end the fade on the way into a fall or on landing
    [Redirect(
        typeof(RPlayerController),
        nameof(RPlayerController.EndState),
        State = "BatmanWalkingBase"
    )]
    static void WalkingEndStateRedirect(RPlayerController self, FName nextStateName)
    {
        var anim = (self.Pawn as RPawnPlayer)?.Anim;
        var speed = GetFadeSpeed(self);
        self.EndState(nextStateName);

        if (anim != null)
        {
            anim.GlobalTimeScale = speed;
        }
    }

    /// <summary>
    /// Gets the player's speed during <see cref="SplitScreenLineLauncherComponent.FadeOut"/>, otherwise 1.
    /// </summary>
    static float GetFadeSpeed(Controller? controller) =>
        (controller?.Pawn as RPawnPlayer)?.Anim?.GlobalTimeScale ?? 1f;
}
