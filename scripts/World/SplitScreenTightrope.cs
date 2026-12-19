using BmSDK.BmGame;
using BmSDK.BmScript;

namespace Etkramer.SplitScreen.World;

/// <summary>
/// Keeps the line launcher's tightrope in place when an extra player spawns it or walks on it.
/// </summary>
/// <remarks>
/// The wire's Tick only looks at P1 and removes the wire once P1 stands on something else,
/// so it would vanish under anyone else.
/// </remarks>
[Script]
public class SplitScreenTightrope : Script
{
    /// <summary>
    /// Puts the wire's owner in P1's slot while it ticks, like <see cref="SplitScreenDoors"/> does.
    /// </summary>
    [Redirect(typeof(RHidePoint_LineLauncherWire), nameof(RHidePoint_LineLauncherWire.Tick))]
    private static void TickRedirect(RHidePoint_LineLauncherWire self, float DeltaTime)
    {
        var players = Game.GetEngine().GamePlayers;
        var index = FindOwnerIndex(self);
        if (index <= 0)
        {
            self.Tick(DeltaTime);
            return;
        }

        var saved = players[0];
        players[0] = players[index];
        players[index] = saved;
        try
        {
            self.Tick(DeltaTime);
        }
        finally
        {
            players[index] = players[0];
            players[0] = saved;
        }
    }

    /// <summary>
    /// Finds the player whose line launcher made the wire. A launcher only has one wire at a time.
    /// </summary>
    /// <returns>The index in GamePlayers, or -1 if no current player owns the wire.</returns>
    private static int FindOwnerIndex(RHidePoint_LineLauncherWire wire)
    {
        var players = Game.GetEngine().GamePlayers;
        for (var i = 0; i < players.Count; i++)
        {
            if (
                players[i]?.Actor?.Pawn is RPawnPlayer player
                && player.LineLauncher?.LineLauncherWire == wire
            )
            {
                return i;
            }
        }
        return -1;
    }
}
