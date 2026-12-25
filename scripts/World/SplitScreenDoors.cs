using BmSDK;
using BmSDK.BmGame;
using BmSDK.Engine;

namespace Etkramer.SplitScreen.World;

// Door interactions assume there is only one player. Without these redirects,
// when P2 uses a door the engine plays the open-door animation on P1 (because
// the door's internals call WorldInfo.Game.GetPC() which always returns P1). The door
// also picks which way to send the player from P1's side of it, so with P1 already
// through, P2 was sent back into the room they were in. RLevelTransitionDoor (e.g.
// building entrances) takes every player through together based on P1, so an extra
// player opening one just makes P1 open it.
[Script]
public class SplitScreenDoors : Script
{
    private static readonly Dictionary<
        RLevelTransitionDoorBase,
        RPlayerController
    > InteractingByDoor = [];

    [Redirect(
        typeof(RLevelTransitionDoorBase),
        nameof(RLevelTransitionDoorBase.Interact),
        AllowSubtypes = true
    )]
    private static void InteractRedirect(RLevelTransitionDoorBase self, RPlayerController PC)
    {
        var engine = Game.GetEngine();
        if (self is BmSDK.BmScript.RLevelTransitionDoor && engine.GamePlayers[0]?.Actor is RPlayerController { Pawn: not null } p1)
        {
            PC = p1;
        }

        InteractingByDoor[self] = PC;

        var pcIndex = FindPlayerIndex(engine, PC);
        var saved = engine.GamePlayers[0];
        if (pcIndex > 0)
        {
            engine.GamePlayers[0] = engine.GamePlayers[pcIndex];
            engine.GamePlayers[pcIndex] = saved;
        }

        try
        {
            self.Interact(PC);
        }
        finally
        {
            if (pcIndex > 0)
            {
                engine.GamePlayers[pcIndex] = engine.GamePlayers[0];
                engine.GamePlayers[0] = saved;
            }

            InteractingByDoor.Remove(self);
        }
    }

    [Redirect(
        typeof(RLevelTransitionDoorBase),
        nameof(RLevelTransitionDoorBase.TriggerPlayerAnim),
        AllowSubtypes = true
    )]
    private static void TriggerPlayerAnimRedirect(
        RLevelTransitionDoorBase self,
        RSpecialMoveConfig SpecialMove,
        RPawnPlayer.EnvironmentAnimationDirection AnimDir,
        SkeletalMeshComponent SyncSkelMeshComp,
        FName SyncSkelMeshAnim
    )
    {
        if (!InteractingByDoor.TryGetValue(self, out var pc) || pc == null)
        {
            self.TriggerPlayerAnim(SpecialMove, AnimDir, SyncSkelMeshComp, SyncSkelMeshAnim);
            return;
        }

        var engine = Game.GetEngine();
        var pcIndex = FindPlayerIndex(engine, pc);
        if (pcIndex <= 0)
        {
            self.TriggerPlayerAnim(SpecialMove, AnimDir, SyncSkelMeshComp, SyncSkelMeshAnim);
            return;
        }

        var saved = engine.GamePlayers[0];
        engine.GamePlayers[0] = engine.GamePlayers[pcIndex];
        engine.GamePlayers[pcIndex] = saved;
        try
        {
            self.TriggerPlayerAnim(SpecialMove, AnimDir, SyncSkelMeshComp, SyncSkelMeshAnim);
        }
        finally
        {
            engine.GamePlayers[pcIndex] = engine.GamePlayers[0];
            engine.GamePlayers[0] = saved;
        }
    }

    /// <summary>
    /// Clears the flags that opening a door sets on the player. The game clears them on P1 only,
    /// and while bOpeningDoor is set, no enemy can attack the player.
    /// </summary>
    [Redirect(
        typeof(RLevelTransitionDoorBase),
        nameof(RLevelTransitionDoorBase.EndState),
        State = "Entering"
    )]
    private static void EnteringEndStateRedirect(RLevelTransitionDoorBase self, FName nextStateName)
    {
        self.EndState(nextStateName);

        var players = Game.GetEngine().GamePlayers;
        for (var i = 1; i < players.Count; i++)
        {
            if (players[i]?.Actor is RPlayerController { bOpeningDoor: true } pc)
            {
                pc.bOpeningDoor = false;
                pc.SetInvisibleToHelicopters(false);
            }
        }
    }

    private static int FindPlayerIndex(GameEngine engine, RPlayerController pc)
    {
        for (var i = 0; i < engine.GamePlayers.Count; i++)
        {
            if (ReferenceEquals(engine.GamePlayers[i]?.Actor, pc))
            {
                return i;
            }
        }
        return -1;
    }
}
