using System.Numerics;
using BmSDK;
using BmSDK.BmGame;

namespace Etkramer.SplitScreen.SlowMo;

/// <summary>
/// Solo, the game slows the whole world while you aim a second line from the line launcher.
/// <see cref="RemoveSlowMoComponent"/> blocks that in co-op, so this slows down just the slide
/// and camera of the aiming player by the same amount. Their animations keep playing at normal speed.
/// </summary>
[ScriptComponent(AutoAttach = true)]
public sealed class SplitScreenLineLauncherComponent
    : ScriptComponent<RSpecialMoveInstance_LineLauncher>
{
    const string ZipLine = "ZipLine";

    /// <summary>
    /// How long the game's StartAiming takes to fade into slow motion, in seconds.
    /// </summary>
    const float SlowDownDuration = 0.25f;

    /// <summary>
    /// How long the game's StopAiming takes to fade back to normal speed, in seconds.
    /// </summary>
    const float SpeedUpDuration = 0.5f;

    /// <summary>
    /// Size of the box that the game's GetKickTarget sweeps ahead, relative to the player's radius.
    /// </summary>
    const float KickSweepScale = 2.5f;

    /// <summary>
    /// Collision radius of a thug.
    /// </summary>
    const float ThugRadius = 10f;

    /// <summary>
    /// The game speed that solo would have now, applied only to the player's slide and camera.
    /// </summary>
    float _speedScale = 1f;

    /// <summary>
    /// The velocity that the player would have without the slow motion.
    /// </summary>
    Vector3 _fullVelocity;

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
        var playerRadius = Owner.Player.CylinderComponent.CollisionRadius;
        var touchDistance = playerRadius * KickSweepScale + ThugRadius;
        var rangeTime = (Owner.MyConfig.KickRange - touchDistance) / Owner.CurrentSpeed;
        return Math.Clamp(float.Lerp(rangeTime, time, _speedScale), 0f, time);
    }

    /// <summary>
    /// Undoes the slowed velocity, since kicks and drops use it.
    /// </summary>
    void RestoreVelocity()
    {
        if (_speedScale < 1f)
        {
            Owner.Player.Velocity = _fullVelocity;
        }
    }

    /// <summary>
    /// Runs one tick of the slide in slowed time. The other sliding states call this version too.
    /// </summary>
    [ComponentRedirect(nameof(Owner.UpdateSpecialMove), State = ZipLine)]
    bool UpdateSpecialMove(float deltaTime)
    {
        var player = Owner.Player;
        var config = Owner.MyConfig;

        RestoreVelocity();
        // Remembered for frames that don't move the player
        _fullVelocity = player.Velocity;

        // Negative to slow down
        var isAiming = GameState.IsMultiplayer() && Owner.bAiming;
        var fadeDuration = isAiming ? -SlowDownDuration : SpeedUpDuration;
        var fadeStep = (1f - Owner.SlowMoFactor) * deltaTime / fadeDuration;
        _speedScale = Math.Clamp(_speedScale + fadeStep, Owner.SlowMoFactor, 1f);
        if (_speedScale >= 1f)
        {
            return Owner.UpdateSpecialMove(deltaTime);
        }

        var (kick, left, right) = (config.KickTime, config.LeftKickTime, config.RightKickTime);
        config.KickTime = ScaleKickTime(kick);
        config.LeftKickTime = ScaleKickTime(left);
        config.RightKickTime = ScaleKickTime(right);

        var result = Owner.UpdateSpecialMove(deltaTime * _speedScale);

        (config.KickTime, config.LeftKickTime, config.RightKickTime) = (kick, left, right);

        // The game moves the player by this velocity with the real delta time
        if (
            player.CurrentSpecialMove == Owner
            && player.Anim.MovementOutput.ProceduralMovement.OverrideTranslationVelocityEnabled
        )
        {
            _fullVelocity = player.Velocity;
            player.Velocity *= _speedScale;
            player.OverrideTranslationVelocity(player.Velocity);
        }

        return result;
    }

    /// <summary>
    /// Restores the full velocity, since the slide starts at it. Kicking returns to this state before
    /// it calls <see cref="UpdateSpecialMove"/>.
    /// </summary>
    [ComponentRedirect(nameof(Owner.BeginState), State = ZipLine)]
    void BeginState(FName previousStateName)
    {
        RestoreVelocity();
        Owner.BeginState(previousStateName);
    }

    /// <summary>
    /// Restores the full velocity, since the tightrope prompt checks for space where it leads.
    /// </summary>
    [ComponentRedirect(nameof(Owner.GetHelpPrompt), State = ZipLine)]
    void GetHelpPrompt(RHUDPrompt helpPrompt, bool kismetHelpOn)
    {
        RestoreVelocity();
        Owner.GetHelpPrompt(helpPrompt, kismetHelpOn);
    }

    /// <summary>
    /// Restores the full velocity, since dropping off or firing again carries it over.
    /// </summary>
    [ComponentRedirect(nameof(Owner.HandleAction), State = ZipLine)]
    void HandleAction(FName actionName)
    {
        RestoreVelocity();
        Owner.HandleAction(actionName);
    }

    /// <summary>
    /// Slows the camera along with the player. It trails by a distance that depends on speed, so it
    /// would catch up otherwise.
    /// </summary>
    [Redirect(typeof(R3rdPersonCamera), nameof(R3rdPersonCamera.Tick))]
    static void CameraTickRedirect(R3rdPersonCamera self, float deltaTime)
    {
        var player = self.PCOwner?.Pawn as RPawnPlayer;
        var move = player?.CurrentSpecialMove as RSpecialMoveInstance_LineLauncher;
        var component = move?.GetScriptComponent<SplitScreenLineLauncherComponent>();
        self.Tick(deltaTime * (component?._speedScale ?? 1f));
    }
}
