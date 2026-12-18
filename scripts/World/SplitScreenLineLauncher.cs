using BmSDK.BmGame;

namespace Etkramer.SplitScreen.World;

/// <summary>
/// Solo, the game slows the whole world while you aim a second line from the line launcher.
/// <see cref="RemoveSlowMoComponent"/> blocks that in co-op, so this slows down just the
/// slide of the aiming player by the same amount. Their animations keep playing at normal speed.
/// </summary>
[ScriptComponent(AutoAttach = true)]
public sealed class SplitScreenLineLauncherComponent
    : ScriptComponent<RSpecialMoveInstance_LineLauncher>
{
    private const float SlowDownDuration = 0.25f;
    private const float SpeedUpDuration = 0.5f;

    // The game drops players off the line if they barely move
    private const float MinSpeed = 100f;

    private float _fullSpeed;

    /// <summary>
    /// The fraction of their full speed that the player currently slides at.
    /// </summary>
    public float SpeedScale { get; private set; } = 1f;

    // The other sliding states call this version too
    [ComponentRedirect(
        nameof(RSpecialMoveInstance_LineLauncher.UpdateSpecialMove),
        State = "ZipLine"
    )]
    private bool ZipLineUpdateSpecialMove(float deltaTime)
    {
        var isAiming = GameState.IsMultiplayer() && Owner.bAiming;
        if (isAiming || SpeedScale < 1f)
        {
            if (SpeedScale >= 1f)
            {
                _fullSpeed = Owner.CurrentSpeed;
            }

            var duration = isAiming ? -SlowDownDuration : SpeedUpDuration;
            var step = deltaTime * (1f - Owner.SlowMoFactor) / duration;
            SpeedScale = Math.Clamp(SpeedScale + step, Owner.SlowMoFactor, 1f);

            Owner.CurrentSpeed = Math.Max(_fullSpeed * SpeedScale, MinSpeed);
        }

        return Owner.UpdateSpecialMove(deltaTime);
    }
}

/// <summary>
/// Slows down the aiming player's camera in co-op to match their slide
/// (see <see cref="SplitScreenLineLauncherComponent"/>).
/// </summary>
[Script]
public sealed class SplitScreenLineLauncherCamera : Script
{
    // The camera trails by a distance that depends on speed, so it would catch up with the slowed player
    [Redirect(typeof(R3rdPersonCamera), nameof(R3rdPersonCamera.Tick))]
    private static void TickRedirect(R3rdPersonCamera self, float deltaTime)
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
