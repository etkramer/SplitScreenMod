using BmSDK;
using BmSDK.BmGame;
using BmSDK.BmScript;
using BmSDK.Engine;
using Etkramer.SplitScreen.Characters;

namespace Etkramer.SplitScreen.World;

/// <summary>
/// Saves the health and armor of every player separately. The save only has room for one player's
/// health and one armor per character, so the game loads everyone with the values of whoever got
/// hurt or healed last. <see cref="RPawnPlayerRobinStoryDLC"/> even keeps his armor in the side
/// mission progress of the main story.
/// </summary>
/// <remarks>
/// P1 uses the game's own fields. The others use story flags, because the game saves every flag in
/// the story slot, whatever its name is. A flag is only on or off, so each one holds a bit of the
/// points that the player has lost. Without any flags, the player has lost nothing.
/// </remarks>
[Script]
public sealed class SplitScreenSave : Script
{
    private const string Health = "Health";
    private const string MeleeArmor = "MeleeArmor";
    private const string BallisticArmor = "BallisticArmor";

    // The highest health and armor in the game. It lowers them to the maximum of the character.
    private const int Full = 100;

    // Enough for 101 lost points, because armor is -1 until the first upgrade
    private const int BitCount = 7;

    // A pawn loads its health before it knows its new controller
    private static Controller? s_newController;

    [Redirect(typeof(RPawnPlayer), nameof(RPawnPlayer.PossessedBy))]
    private static void PossessedByRedirect(
        RPawnPlayer self,
        Controller controller,
        bool bVehicleTransition
    )
    {
        var previous = s_newController;
        s_newController = controller;
        try
        {
            self.PossessedBy(controller, bVehicleTransition);
        }
        finally
        {
            s_newController = previous;
        }
    }

    [Redirect(typeof(RPawnPlayer), nameof(RPawnPlayer.LoadHealth))]
    private static void LoadHealthRedirect(RPawnPlayer self)
    {
        self.LoadHealth();

        // The game heals everyone in challenges and after a game over
        var owner = GetOwner(self);
        if (
            owner > 0
            && !Game.GetGameInfo().IsChallengeMode()
            && Game.GetGameRI().PersistentOptions.DDA_DeathsInRoom == 0
        )
        {
            self.Health = Math.Min(self.MaxHealth, Load(owner, Health));
        }
    }

    [Redirect(typeof(RPawnPlayer), nameof(RPawnPlayer.HealthUpdated))]
    private static void HealthUpdatedRedirect(RPawnPlayer self)
    {
        var owner = GetOwner(self);
        if (owner == 0)
        {
            self.HealthUpdated();
            return;
        }

        Save(owner, Health, self.Health);
    }

    [Redirect(typeof(RPawnPlayer), nameof(RPawnPlayer.GetPersistentMeleeArmour))]
    [Redirect(typeof(RPawnPlayerBm), nameof(RPawnPlayer.GetPersistentMeleeArmour))]
    [Redirect(typeof(RPawnPlayerCatwoman), nameof(RPawnPlayer.GetPersistentMeleeArmour))]
    [Redirect(typeof(RPawnPlayerRobinStoryDLC), nameof(RPawnPlayer.GetPersistentMeleeArmour))]
    private static int GetPersistentMeleeArmourRedirect(RPawnPlayer self)
    {
        var owner = GetOwner(self);
        return owner == 0 ? self.GetPersistentMeleeArmour() : Load(owner, MeleeArmor);
    }

    [Redirect(typeof(RPawnPlayer), nameof(RPawnPlayer.GetPersistentBallisticArmour))]
    [Redirect(typeof(RPawnPlayerBm), nameof(RPawnPlayer.GetPersistentBallisticArmour))]
    [Redirect(typeof(RPawnPlayerCatwoman), nameof(RPawnPlayer.GetPersistentBallisticArmour))]
    [Redirect(typeof(RPawnPlayerRobinStoryDLC), nameof(RPawnPlayer.GetPersistentBallisticArmour))]
    private static int GetPersistentBallisticArmourRedirect(RPawnPlayer self)
    {
        var owner = GetOwner(self);
        return owner == 0 ? self.GetPersistentBallisticArmour() : Load(owner, BallisticArmor);
    }

    [Redirect(typeof(RPawnPlayer), nameof(RPawnPlayer.SetPersistentMeleeArmour))]
    [Redirect(typeof(RPawnPlayerBm), nameof(RPawnPlayer.SetPersistentMeleeArmour))]
    [Redirect(typeof(RPawnPlayerCatwoman), nameof(RPawnPlayer.SetPersistentMeleeArmour))]
    [Redirect(typeof(RPawnPlayerRobinStoryDLC), nameof(RPawnPlayer.SetPersistentMeleeArmour))]
    private static void SetPersistentMeleeArmourRedirect(RPawnPlayer self, int armour)
    {
        var owner = GetOwner(self);
        if (owner == 0)
        {
            self.SetPersistentMeleeArmour(armour);
            return;
        }

        Save(owner, MeleeArmor, armour);
    }

    [Redirect(typeof(RPawnPlayer), nameof(RPawnPlayer.SetPersistentBallisticArmour))]
    [Redirect(typeof(RPawnPlayerBm), nameof(RPawnPlayer.SetPersistentBallisticArmour))]
    [Redirect(typeof(RPawnPlayerCatwoman), nameof(RPawnPlayer.SetPersistentBallisticArmour))]
    [Redirect(typeof(RPawnPlayerRobinStoryDLC), nameof(RPawnPlayer.SetPersistentBallisticArmour))]
    private static void SetPersistentBallisticArmourRedirect(RPawnPlayer self, int armour)
    {
        var owner = GetOwner(self);
        if (owner == 0)
        {
            self.SetPersistentBallisticArmour(armour);
            return;
        }

        Save(owner, BallisticArmor, armour);
    }

    /// <summary>
    /// Heals the player when the story switches characters. The game only does so in P1's fields.
    /// </summary>
    [Redirect(
        typeof(RSeqAct_SwitchPlayerCharacter),
        nameof(RSeqAct_SwitchPlayerCharacter.RestartPlayer)
    )]
    private static void RestartPlayerRedirect(
        RSeqAct_SwitchPlayerCharacter self,
        RPlayerController controller
    )
    {
        var index = GameState.GetPlayerIndex(controller);
        Save(index, Health, Full);
        Save(index, MeleeArmor, Full);
        Save(index, BallisticArmor, Full);

        self.RestartPlayer(controller);
    }

    /// <summary>
    /// Gets the index of the player that the pawn belongs to, also while it is still spawning.
    /// </summary>
    /// <returns>
    /// 0 for P1 and in solo, or -1 if no player owns the pawn. A dying pawn has already lost its
    /// player when the game saves its health.
    /// </returns>
    private static int GetOwner(RPawnPlayer pawn)
    {
        if (!GameState.IsMultiplayer())
        {
            return 0;
        }

        var index = GameState.GetPlayerIndex(pawn.Controller ?? s_newController);
        return index >= 0 ? index : SplitScreenSkin.SpawningIndex;
    }

    private static int Load(int player, string stat)
    {
        var flags = Game.GetGameRI().FlagManager;
        var lost = 0;
        for (var bit = 0; bit < BitCount; bit++)
        {
            if (flags.GetGlobalFlag(GetFlagName(player, stat, bit)))
            {
                lost |= 1 << bit;
            }
        }
        return Full - lost;
    }

    /// <summary>
    /// Saves a value of an extra player. Does nothing for P1, pawns without a player and in
    /// challenges, which don't belong to a story.
    /// </summary>
    private static void Save(int player, string stat, int value)
    {
        if (player <= 0 || Game.GetGameInfo().IsChallengeMode())
        {
            return;
        }

        var flags = Game.GetGameRI().FlagManager;
        var lost = Full - Math.Clamp(value, -1, Full);
        for (var bit = 0; bit < BitCount; bit++)
        {
            flags.SetGlobalFlag(GetFlagName(player, stat, bit), (lost & (1 << bit)) != 0);
        }
    }

    private static string GetFlagName(int player, string stat, int bit) =>
        $"SplitScreen_P{player + 1}_{stat}Lost_{1 << bit}";
}
