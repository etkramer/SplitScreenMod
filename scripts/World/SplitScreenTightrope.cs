using BmSDK.BmGame;
using BmSDK.BmScript;

namespace Etkramer.SplitScreen.World;

// The line launcher tightrope wire assumes there is only one player: each tick it
// checks whether P1 is on it and removes itself if not. So when P2 flips up onto
// their own wire it vanishes under them. While a wire made by an extra player ticks,
// we briefly put that player in P1's slot (same approach as the doors).
// Solo is untouched.
[Script]
public class SplitScreenTightrope : Script
{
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

    // Each line launcher keeps a reference to the one wire it made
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
