# Contributing

First off, thanks for taking the time to contribute! ❤️

All types of contributions are welcome, and you don't need to write code to help. Many of our fixes started with a bug report from someone playing through the story with a friend. Of course, we accept PRs too!

- [Bug reports and feature requests](#bug-reports-and-feature-requests)
- [Development setup](#development-setup)
- [Coding conventions](#coding-conventions)
- [Testing](#testing)
- [Git conventions](#git-conventions)

## Bug reports and feature requests

Before reporting a bug, update to the latest [BmSDK](https://github.com/Team-BmSDK/BmSDK-AC/releases/latest) and [mod](https://github.com/etkramer/SplitScreenMod/archive/refs/heads/main.zip) and check that it still happens. Then search the [existing issues](https://github.com/etkramer/SplitScreenMod/issues?q=is%3Aissue). If someone already reported it, add what you know there.

Otherwise, [open an issue](https://github.com/etkramer/SplitScreenMod/issues/new/choose) and pick the bug report template. Fill out the different sections and you're done! Please don't forget to attach `Binaries\Win32\BmSDK.log` from your game folder, and copy it before you start the game again, because every launch wipes it.

For ideas, [open an issue](https://github.com/etkramer/SplitScreenMod/issues/new/choose) with the feature request template. Have a look at the [mod's configuration options](README.md#%EF%B8%8F-options) first, in case the mod can already do it. Questions go in the [discussions](https://github.com/etkramer/SplitScreenMod/discussions).

## Development setup

1. Follow BmSDK's guide to [set up your environment](https://github.com/Team-BmSDK/BmSDK-AC#-setting-up-for-mod-development).
2. Fork this repo and clone your fork into `[game folder]\BmGame\Mods`. Remove any other copy of the mod from that folder.
3. Run `dotnet tool restore` in the cloned folder to install the formatter, CSharpier.
4. Open the solution in `[game folder]\BmGame\ScriptsDev`. It includes every mod in the `Mods` folder.

The game compiles the scripts itself. If you save a `.cs` file while it's running, it reloads the mod. Restart the game after changing `mod.toml` or a native detour.

If you're new to BmSDK, start with its [docs](https://bmsdk.dev/docs).

## Coding conventions

- Run `dotnet csharpier format .` on the mod before you commit. Your editor picks up the other style rules from `.editorconfig`.
- Solo play should stay like the unmodded game. Check `GameState.IsMultiplayer()` before changing how something behaves.
- The mod supports up to four players, so loop over all of them instead of only handling P2.
- Steam and Epic have different native addresses. Pass both to `GameBuild.Offset`.
- Use modern C# where it makes the code easier to read, such as pattern matching, collection expressions and expression-bodied members.
- Give classes and redirects an XML `<summary>` that says what they do and why the game needs it. Put side effects and quirks of the game in `<remarks>`, and link related code with `<see cref="..."/>`.
- Use `//` comments only for single lines that would look odd without one.

## Testing

There are no automated tests, so try your change in the game with at least two players. Play the same part in solo too, to check that it still works like the original. Afterwards, look for errors in `BmSDK.log`.

In your pull request, write down what you tested, on which store and with how many players. It's fine if you only own one version of the game, just mention it so someone else can try the other.

## Git conventions

- Create a branch from `main` and open your pull request against `main`.
- Keep each pull request to one fix or feature.
- Name commits and pull requests after [Conventional Commits](https://www.conventionalcommits.org), for example `fix: let extra players use doors properly`.
- In the pull request, describe what goes wrong on `main` and how you fixed it. Link the issue if there is one.
