using BmSDK.BmGame;

namespace Etkramer.SplitScreen.SlowMo;

[ScriptComponent(AutoAttach = true)]
public sealed class RemoveSlowMoComponent : ScriptComponent<RGameInfo>
{
    /// <summary>
    /// Overrides the game's internal mechanism for time dilation. This redirect makes sure game
    /// speed is unchanged during multiplayer gameplay.
    /// </summary>
    [ComponentRedirect(nameof(RGameInfo.SetGameSpeed))]
    public void SetGameSpeed(float dt)
    {
        if (!GameState.IsMultiplayer())
        {
            Owner.SetGameSpeed(dt);
        }
    }

    /// <summary>
    /// Sometimes the developers set time dilation directly without going through the detour.
    /// Normal game speed is forced here each tick to prevent inconsistencies.
    /// </summary>
    public override void OnTick()
    {
        if (GameState.IsMultiplayer())
        {
            Owner.GameSpeed = 1.0f;
            Owner.WorldInfo.TimeDilation = 1.0f;
        }
    }
}
