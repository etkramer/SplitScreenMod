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
/// Slows down the remote control batarang's camera in co-op to match the batarang itself
/// (see <see cref="SplitScreenBatarangComponent"/>).
/// </summary>
[Script]
public sealed class SplitScreenBatarangCamera : Script
{
    [Redirect(typeof(RBatarangCamera), nameof(RBatarangCamera.Init))]
    private static void InitRedirect(RBatarangCamera self, Actor projectile)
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
    private static void TrackingTickRedirect(RBatarangCamera self, float deltaTime)
    {
        if (GameState.IsMultiplayer() && self.TrackingBatarang is RBatarangProjectile_Controllable)
        {
            deltaTime *= self.FlightGameSpeed;
        }

        self.Tick(deltaTime);
    }
}
