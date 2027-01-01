# Split-Screen Mod

<img width="910" height="512" alt="image2" src="https://github.com/user-attachments/assets/6c79721c-43c1-4f48-bd84-215023368ea3" />

## 📖 About
Adds support for split-screen with up to 4 players to Batman: Arkham City, allowing you to play through the main story and challenge maps together.

Based on [BmSDK](https://bmsdk.dev), a C# modding framework for the game built by the same creators as the split-screen mod. Leave a star on both repos if you have fun with this!

## ⚠️ Warning

This is an early in-development version of the split-screen mod. Several things can break during the campaign, especially if P2 triggers certain actions instead of P1. If this happens, restart from checkpoint or use the ghost/teleport keybinds to get past it.

## 🚀 Getting started
Follow these steps to set up the mod for the first time:
1. Install [BmSDK](https://github.com/Team-BmSDK/BmSDK-AC#-getting-started)
2. Download the latest .zip from [here](https://github.com/etkramer/SplitScreenMod/archive/refs/heads/main.zip) and extract it into `%GameDir%\BmGame\Mods`
3. If you've done everything right, your `Mods` folder should now have a `SplitScreenMod-main` folder inside it
4. Done! Start the game as usual, then press "G" from the menu to add a new player

## 🎮 Controls
Like normal the first controller plugged in is used for P1 (auto-swaps with keyboard/mouse), so P2 needs a second controller. To play with a keyboard and one controller, turn on `first_controller_plays_p2` (see Options). Every player can control the main menu and the pause menu.

At the main menu:
- G: Add a player
- O: Remove a player
- (DO BEFORE ADDING PLAYER) C / V / B: Cycle P2's / P3's / P4's character and suit (shows the pick on screen and saves it to `mod.toml`)

In game:
- T: Teleport all players to P1 (if you get stuck)
- Y: Teleport all players to P2 (if you get stuck)
- V: Toggle ghost (if you get stuck)
- `[` (left bracket): Swap who is P1 mid-game. Every controller moves up one screen (P2's to P1, P3's to P2... P1's to the last player), so the next person takes over P1's character and screen. With 2 players it simply swaps P1 and P2. With `first_controller_plays_p2` on, the keyboard and mouse move along like a controller

## ⚙️ Options
Edit `mod.toml` in the mod folder, under `[options]`, and restart the game afterwards:

- `first_controller_plays_p2`: `false` (default) shares P1 between the keyboard/mouse and the first controller. `true` gives the keyboard/mouse to P1 alone, so the first controller plays P2, the second P3 and so on. Solo play always shares them
- `horizontal_layout`: split the screen top/bottom (`true`) or side by side (`false`, default). With three players, P1 gets the whole top or left half, and P2 and P3 share the other one. Four players always get a quarter each
- `letterboxing`: `false` (default) fills each half of the screen with a larger view, with no stretching. `true` adds black bars instead. Only applies to two players
- `optimizations`: `true` draws detailed buildings less far in small views, fades out particles earlier and skips small distant objects in split-screen, for slower PCs. `false` (default) draws the same detail as in solo play
- `players`: character and suit for P2, P3 and P4, e.g. `["Playable_Batman", "Beyond"]`. Picking the same character as P1 with a different suit works too. You can also pick these from the main menu with C / V / B

## 🛠️ Troubleshooting

If you run into issues getting the mod to work (i.e. the game crashes on startup, "G" doesn't work), try these steps:
1. Make sure you followed the install instructions exactly (for this and BmSDK)
2. If you're on Steam, double-check that you installed the BmSDK compatability patch
3. If you're on Steam and still nothing happens when you press a key, try running BatmanAC.exe directly instead of starting through Steam
4. Try using DX11 or DX9 mode - depending on what works better for you. You can change this by enabling or disabling DX11 features in the Arkham City Launcher. If the launcher doesn't work for you, you can try the [Advanced Launcher](https://www.nexusmods.com/batmanarkhamcity/mods/406) instead

## 📋 Legal notice
SplitScreenMod is published under the [MIT licence](LICENSE.md).

SplitScreenMod is not associated with Warner Bros. Games or Rocksteady Studios. All product and company names are trademarks or registered trademarks of their respective holders. Use of these names does not imply any affiliation or endorsement by them.
