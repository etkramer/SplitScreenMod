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

    [ComponentRedirect(nameof(RBatarangProjectile_Controllable.Tick), State = HomingState)]
    private void HomingTick(float deltaTime)
    {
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

        // The 180 flip already computes its Velocity from the real delta time
        var isFlipping = Owner.bFlipBatarang || Owner.FlipBatarangTimer > 0f;

        Owner.Tick(deltaTime * scale);

        // Tick sets Velocity to full speed every time and physics applies it with the real delta time
        if (!isFlipping && Owner.IsInState(HomingState))
        {
            Owner.Velocity *= scale;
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
        ScaleKickTimes(SpeedScale);
        bool result;
        try
        {
            result = Owner.UpdateSpecialMove(deltaTime * SpeedScale);
        }
        finally
        {
            ScaleKickTimes(1f / SpeedScale);
        }

        // The game moves the player by this velocity with the real delta time
        if (player.Anim.MovementOutput.ProceduralMovement.OverrideTranslationVelocityEnabled)
        {
            _fullVelocity = player.Velocity;
            player.Velocity = _fullVelocity * SpeedScale;
            player.OverrideTranslationVelocity(player.Velocity);
        }

        return result;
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
    /// Makes kicks start later, since their animation isn't slowed like in solo.
    /// </summary>
    private void ScaleKickTimes(float scale)
    {
        var config = Owner.MyConfig;
        config.KickTime *= scale;
        config.LeftKickTime *= scale;
        config.RightKickTime *= scale;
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
            // Init starts the shake and only then sets FlightGameSpeed, to this same value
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
