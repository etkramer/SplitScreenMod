using System.Numerics;
using BmSDK;
using BmSDK.BmGame;
using BmSDK.Engine;
using BmSDK.GFxUI;

namespace Etkramer.SplitScreen.Interfaces;

// Fixes a bug where P2 doesn't have any HUD
[Script]
public sealed class SplitScreenHUD : Script
{
    static bool s_hasEnteredGame = false;

    public override void OnEnterMenu()
    {
        s_hasEnteredGame = false;
    }

    public override void OnEnterGame()
    {
        s_hasEnteredGame = true;
    }

    public override void OnTick()
    {
        var engine = Game.GetEngine();
        if (engine.GamePlayers.Count < 2)
        {
            base.OnTick();
            return;
        }

        var gameViewport = Game.GetGameViewportClient();
        gameViewport.GetViewportSize(out var viewportSize);

        foreach (var player in engine.GamePlayers)
        {
            if (player.Actor is not RPlayerController controller)
            {
                continue;
            }

            var originPixels = player.Origin * viewportSize;
            var sizePixels = player.Size * viewportSize;

            var x = (int)Math.Round(originPixels.X);
            var y = (int)Math.Round(originPixels.Y);
            var w = (int)Math.Round(sizePixels.X);
            var h = (int)Math.Round(sizePixels.Y);

            controller.HudMovieNew?.SetViewport(x, y, w, h);

            if (controller.MinigameMovie != null)
            {
                controller.MinigameMovie.SetViewport(x, y, w, h);

                // Sequencer now renders flat over the player's viewport instead
                // of onto Batman's in-world hologram — keep that mesh hidden.
                var tuner = (controller.Pawn as RPawnPlayer)?.ResonatorTuner;
                tuner?.ScreenHologram?.SetHidden(true);
                tuner?.ScreenHologramMesh?.SetHidden(true);
            }
        }

        base.OnTick();
    }

    /// <summary>
    /// Hides every player's HUD behind menus, or it would stand out in color against the pause effect.
    /// The game does this here too, but only for P1.
    /// </summary>
    /// <remarks>
    /// <see cref="OnTick"/> wouldn't work, since it doesn't run while the game is paused.
    /// </remarks>
    [Redirect(typeof(RGFxGameViewportClient), nameof(RGFxGameViewportClient.DrawTransition))]
    private static void DrawTransitionRedirect(RGFxGameViewportClient self, Canvas canvas)
    {
        self.DrawTransition(canvas);

        var players = Game.GetEngine().GamePlayers;
        if (!GameState.IsMultiplayer() || players[0]?.Actor is not RPlayerController p1)
        {
            return;
        }

        // bGFxHideHUD is set while the goals of a predator challenge are open
        var isVisible = p1 is { PauseMenuMovie: null, BackScreenMovie: null, bGFxHideHUD: false };
        for (var i = 1; i < players.Count; i++)
        {
            (players[i]?.Actor as RPlayerController)?.HudMovieNew?.UpdateHudVisibility(isVisible);
        }
    }

    /// <summary>
    /// Shows the name of a new room to every player. The game only shows it to P1.
    /// </summary>
    [Redirect(typeof(RPlayerController), nameof(RPlayerController.ShowRoomName))]
    private static void ShowRoomNameRedirect(
        RPlayerController self,
        FString roomName,
        bool bForceInCinematicMode
    )
    {
        self.ShowRoomName(roomName, bForceInCinematicMode);

        // The calls below run this redirect again for each player, so only P1's may pass it on
        var players = Game.GetEngine().GamePlayers;
        if (players[0]?.Actor != self)
        {
            return;
        }

        for (var i = 1; i < players.Count; i++)
        {
            (players[i]?.Actor as RPlayerController)?.ShowRoomName(roomName, bForceInCinematicMode);
        }
    }

    // Force the cryptographic sequencer to render as a flat overlay instead of
    // onto the in-world hologram texture — sidesteps splitscreen stage-size
    // issues that broke the password cracker for P2. Solo keeps the hologram.
    [Redirect(typeof(RGFxMovieResonatorMinigame), nameof(RGFxMovieResonatorMinigame.Init))]
    private static void RGFxMovieResonatorMinigame_InitRedirect(
        RGFxMovieResonatorMinigame self,
        LocalPlayer locPlay
    )
    {
        if (GameState.IsMultiplayer())
        {
            self.bWorldRendered = false;
            self.RenderTexture = null!;
        }

        self.Init(locPlay);
    }

    [Redirect(typeof(RGFxMovie), nameof(RGFxMovie.Init))]
    private static void RGFxMovie_InitRedirect(RGFxMovie self, LocalPlayer locPlay)
    {
        // Run original first.
        self.Init(locPlay);

        if (!s_hasEnteredGame || self is not RGFxMovieHudExtendable)
        {
            return;
        }

        var rpc = locPlay?.Actor as RPlayerController ?? self.RPC;
        if (rpc == null)
        {
            return;
        }

        self.RPC = rpc;

        if (rpc.IsSplitscreenPlayer(out var splitIndex))
        {
            self.iSplitscreenIndex = splitIndex;
            self.SetViewportSplitscreenIndex(0);
        }
        else
        {
            self.iSplitscreenIndex = 0;
            self.SetViewportSplitscreenIndex(0);
        }
    }

    [Redirect(typeof(RHudExtensionHealth), nameof(RHudExtensionHealth.Init))]
    private static bool RHudExtensionHealth_InitRedirect(
        RHudExtensionHealth self,
        RPlayerController rpc,
        FString extensionName,
        FString extensionPath
    )
    {
        self.PlayerSideIndex = rpc.HudMovieSide;
        return self.Init(rpc, extensionName, extensionPath);
    }

    /// <summary>
    /// Stretches the zoom's black frame to the player's view. The game draws it for a 16:9 screen,
    /// which leaves black bars in wider or taller views.
    /// </summary>
    [Redirect(typeof(RHudExtensionGeneral), nameof(RHudExtensionGeneral.SetZoomMode))]
    private static void SetZoomModeRedirect(
        RHudExtensionGeneral self,
        bool bEnabled,
        float HeadAngle
    )
    {
        self.SetZoomMode(bEnabled, HeadAngle);

        if (self.RPC?.Player is not LocalPlayer player)
        {
            return;
        }

        Game.GetGameViewportClient().GetViewportSize(out var viewportSize);
        var viewSize = player.Size * viewportSize;
        if (viewSize.X <= 0f || viewSize.Y <= 0f)
        {
            return;
        }

        // The HUD's 4:3 stage is fitted inside the view, so a wide view shows more of it
        // sideways and a tall one more of it vertically
        const float stageAspect = 4f / 3f;
        const float frameAspect = 16f / 9f;
        var aspect = viewSize.X / viewSize.Y;
        var scaleX = Math.Max(aspect, stageAspect) / frameAspect;
        var scaleY = Math.Max(stageAspect / aspect, 1f);

        // Solo too, or P1 would keep the split-screen scale after the others leave
        var movie = self.HostMovie;
        var frame = $"{self.LocalRootString}.HUD.Contents.ZoomGizmo";
        movie.SetVariableNumber($"{frame}._xscale", 100f * scaleX);
        movie.SetVariableNumber($"{frame}._yscale", 100f * scaleY);

        // The clip's origin is 253.4 below the middle of the frame, so move it to keep that centred
        movie.SetVariableNumber($"{frame}._y", 253.4f * scaleY - 1.3f);
    }

    [Redirect(typeof(RPlayerController), nameof(RPlayerController.CreateBaseHud))]
    private static void CreateBaseHudRedirect(RPlayerController self)
    {
        // Let vanilla handle P1 and non-split cases.
        self.CreateBaseHud();

        if (
            !TryGetSplitHudContext(
                self,
                out _,
                out var multiplayerIndex,
                out var localPlayer,
                out var gri,
                out var ownAcronym
            )
            || self.HudMovieNew != null
        )
        {
            return;
        }

        var movieInfo = Game.FindObject<SwfMovie>("ModularHudBase.HUD");
        if (ownAcronym == null || movieInfo == null)
        {
            return;
        }

        var hud = new RGFxMovieHudExtendable(self) { MovieInfo = movieInfo };
        hud.Start(false);
        hud.Init(localPlayer);
        hud.Advance(0.0f);
        hud.SetFocus(false, false);
        hud.SetViewportSplitscreenIndex(multiplayerIndex);

        self.HudMovieNew = hud;
        self.HudMovieSide = 0;

        hud.CharacterAcronyms[0] = ownAcronym;
        if (gri!.IsMultiplayer())
        {
            var otherAcronym = GetCharacterAcronym(gri, multiplayerIndex == 0 ? 1 : 0);
            if (otherAcronym != null)
            {
                hud.CharacterAcronyms[1] = otherAcronym;
            }
        }
    }

    [Redirect(typeof(RPlayerController), nameof(RPlayerController.InitStandardHUD))]
    private static void InitStandardHUDRedirect(RPlayerController self)
    {
        if (!TryGetSplitHudContext(self, out _, out _, out _, out _, out var ownAcronym))
        {
            self.InitStandardHUD();
            return;
        }

        var hud = self.HudMovieNew;
        if (hud == null)
        {
            self.InitStandardHUD();
            return;
        }

        if (hud.bCommonElementsInitialised)
        {
            return;
        }

        var acronym = hud.CharacterAcronyms[self.HudMovieSide].ToString();
        if (string.IsNullOrWhiteSpace(acronym))
        {
            acronym = ownAcronym;
            if (string.IsNullOrWhiteSpace(acronym))
            {
                return;
            }
        }

        hud.bCommonElementsInitialised = true;

        var general = new RHudExtensionGeneral(self);
        general.Init(self, "General", "StoryModeHUD.HUD");

        var health = new RHudExtensionHealth(self) { PlayerSideIndex = self.HudMovieSide };
        health.Init(self, "HealthBar", "ModuleHealthBar");

        if (!string.Equals(acronym, "BW", StringComparison.OrdinalIgnoreCase))
        {
            var gadgets = new RHudExtensionGadgets(self) { PlayerSideIndex = self.HudMovieSide };
            gadgets.Init(self, "GadgetSelect", $"ModuleGadgetSelect{acronym}");
        }

        var targets = new RHudExtensionTargets(self) { PlayerSideIndex = self.HudMovieSide };
        targets.Init(self, "Targets", $"ModuleTargets{acronym}");
    }

    private static bool TryGetSplitHudContext(
        RPlayerController self,
        out int splitIndex,
        out int multiplayerIndex,
        out LocalPlayer? localPlayer,
        out RGameRI? gri,
        out string? characterAcronym
    )
    {
        splitIndex = 0;
        multiplayerIndex = 0;
        localPlayer = null;
        gri = null;
        characterAcronym = null;

        if (!s_hasEnteredGame || self == null || !self.IsLocalPlayerController())
        {
            return false;
        }

        localPlayer = self.Player as LocalPlayer;
        if (localPlayer == null || !self.IsSplitscreenPlayer(out splitIndex))
        {
            return false;
        }

        gri = self.GetGRI();
        if (gri == null)
        {
            return false;
        }

        multiplayerIndex = self.GetMultiplayerIndex();
        characterAcronym = GetCharacterAcronym(gri, multiplayerIndex);
        return characterAcronym != null;
    }

    private static string? GetCharacterAcronym(RGameRI gri, int multiplayerIndex)
    {
        if (gri == null)
        {
            return null;
        }

        return multiplayerIndex switch
        {
            0 => (gri.PlayerCharacters_0.CharacterData?.CharacterAcronym)?.ToString(),
            1 => (gri.PlayerCharacters_1.CharacterData?.CharacterAcronym)?.ToString(),
            2 => (gri.PlayerCharacters_2.CharacterData?.CharacterAcronym)?.ToString(),
            3 => (gri.PlayerCharacters_3.CharacterData?.CharacterAcronym)?.ToString(),
            4 => (gri.PlayerCharacters_4.CharacterData?.CharacterAcronym)?.ToString(),
            5 => (gri.PlayerCharacters_5.CharacterData?.CharacterAcronym)?.ToString(),
            6 => (gri.PlayerCharacters_6.CharacterData?.CharacterAcronym)?.ToString(),
            7 => (gri.PlayerCharacters_7.CharacterData?.CharacterAcronym)?.ToString(),
            _ => null,
        };
    }
}
