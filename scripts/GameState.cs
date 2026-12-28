using System.Numerics;
using BmSDK;
using BmSDK.BmGame;
using BmSDK.Engine;

namespace Etkramer.SplitScreen;

public static class GameState
{
    public static bool IsMultiplayer() => Game.GetEngine().GamePlayers.Count > 1;

    // Game.GetPlayerPawn goes by controller, so it finds the wrong player after rotating them
    public static RPawn GetPlayerPawn(int index) =>
        (Game.GetEngine().GamePlayers[index]?.Actor as RPlayerController)?.CombatPawn!;

    public static RPlayerController? P1 =>
        Game.GetEngine().GamePlayers[0]?.Actor as RPlayerController;

    /// <summary>
    /// Gets every player but P1.
    /// </summary>
    public static IEnumerable<RPlayerController> GetOtherPlayers() =>
        Game.GetEngine()
            .GamePlayers.Skip(1)
            .Select(player => player?.Actor)
            .OfType<RPlayerController>();

    /// <summary>
    /// Gets the pawns of all players that are alive, including P1.
    /// </summary>
    public static List<RPawnPlayer> GetLivingPlayers() =>
        [
            .. Game.GetEngine()
                .GamePlayers.Select(player => player?.Actor?.Pawn)
                .OfType<RPawnPlayer>()
                .Where(pawn => pawn.Health > 0),
        ];

    /// <summary>
    /// Finds a player's index in GamePlayers, or -1 if the controller doesn't belong to one.
    /// </summary>
    public static int GetPlayerIndex(Controller? controller)
    {
        var players = Game.GetEngine().GamePlayers;
        for (var i = 0; i < players.Count; i++)
        {
            if (controller is not null && ReferenceEquals(players[i]?.Actor, controller))
            {
                return i;
            }
        }
        return -1;
    }

    /// <summary>
    /// Runs the action with the player in P1's slot, which is where the game looks up "the" player.
    /// Just runs it if the player is P1 or the index is -1.
    /// </summary>
    public static void RunAsP1(int index, Action action)
    {
        if (index <= 0)
        {
            action();
            return;
        }

        var players = Game.GetEngine().GamePlayers;
        (players[0], players[index]) = (players[index], players[0]);
        try
        {
            action();
        }
        finally
        {
            (players[0], players[index]) = (players[index], players[0]);
        }
    }

    public static bool IsInCutscene(RPlayerController player) =>
        player.bCinematicMode || player.bForceCinematicMode || player.IsMatineePlaing();

    /// <summary>
    /// Moves a pawn somewhere else and stops it.
    /// </summary>
    public static void Teleport(RPawn pawn, Vector3 location, Rotator rotation)
    {
        pawn.SetLocationIgnoringCollision(location);
        pawn.SetRotation(rotation);
        pawn.Velocity = default;
    }

    /// <summary>
    /// Teleports every player but the given one. Skips players without a pawn.
    /// </summary>
    public static void TeleportOthers(RPlayerController? leader, Vector3 location, Rotator rotation)
    {
        foreach (var player in Game.GetEngine().GamePlayers)
        {
            if (player?.Actor is RPlayerController pc && pc != leader && pc.CombatPawn is { } pawn)
            {
                Teleport(pawn, location, rotation);
            }
        }
    }
}
