using System.Numerics;
using BmSDK;
using BmSDK.BmGame;
using BmSDK.Engine;

namespace Etkramer.SplitScreen.SlowMo;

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
/// Slows down the batarang's camera in co-op to match <see cref="SplitScreenBatarangComponent"/>.
/// </summary>
public static class SplitScreenBatarangCamera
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
}
