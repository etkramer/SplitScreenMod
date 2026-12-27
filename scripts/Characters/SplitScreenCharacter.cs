using BmSDK.BmGame;
using BmSDK.Engine;

namespace Etkramer.SplitScreen.Characters;

// Adds support for swapping characters based on mods.toml
[Script]
public class SplitScreenCharacter : Script
{
    [ScriptComponent(AutoAttach = true)]
    class GameRIComponent : ScriptComponent<RGameRI>
    {
        [ComponentRedirect(nameof(RGameRI.PreBeginPlay))]
        public void PreBeginPlay()
        {
            Owner.PreBeginPlay();

            var players = SplitScreen.Config.Players;

            // Assign player slots from config
            for (var i = 0; i < players.Count; i++)
            {
                Owner.PlayerCharacters[i + 1] = new RGameRI.FLoadedPlayerCharacter()
                {
                    CharacterName = players[i].Character,
                    MeshName = players[i].MeshName,
                };
            }
        }
    }

    [ScriptComponent(AutoAttach = true)]
    class GameInfoComponent : ScriptComponent<RGameInfo>
    {
        [ComponentRedirect(nameof(RGameInfo.GetPlayerCharacterIndex))]
        public int GetPlayerCharacterIndex(Controller C)
        {
            if (C is RPlayerController rpc && rpc.IsSplitscreenPlayer(out _))
            {
                return rpc.GetMultiplayerIndex();
            }

            return Owner.GetPlayerCharacterIndex(C);
        }
    }
}
