namespace Etkramer.SplitScreen;

/// <summary>The character and suit of an extra player.</summary>
public sealed record PlayerConfig(string Character, string Suit)
{
    public readonly string MeshName = $"{Character}_{Suit}";
}

/// <summary>The [options] of mod.toml.</summary>
/// <param name="Players">P2, P3 and P4, in that order.</param>
public sealed record SplitScreenConfig(
    bool UseHorizontalLayout,
    bool UseLetterboxing,
    bool UseOptimizations,
    bool FirstControllerPlaysP2,
    List<PlayerConfig> Players
)
{
    /// <summary>
    /// Reads a parsed mod.toml. Missing or invalid options are reported and get their default.
    /// </summary>
    public static SplitScreenConfig Parse(TomlTable toml)
    {
        toml.TryGetValue("options", out var value);
        var options = value as TomlTable ?? [];

        return new(
            UseHorizontalLayout: ReadBool(options, "2p_horizontal_layout", false),
            UseLetterboxing: ReadBool(options, "letterboxing", false),
            UseOptimizations: ReadBool(options, "optimizations", false),
            FirstControllerPlaysP2: ReadBool(options, "first_controller_plays_p2", false),
            Players: ReadPlayers(
                options,
                "players",
                [
                    new("Playable_RobinStoryDLC", "Std"),
                    new("Playable_Catwoman", "Std"),
                    new("Playable_Nightwing", "Std"),
                ]
            )
        );
    }

    private static bool ReadBool(TomlTable options, string key, bool fallback)
    {
        options.TryGetValue(key, out var value);
        if (value is bool result)
        {
            return result;
        }

        ReportDefault(key);
        return fallback;
    }

    private static List<PlayerConfig> ReadPlayers(
        TomlTable options,
        string key,
        List<PlayerConfig> fallback
    )
    {
        options.TryGetValue(key, out var value);
        var players = (value as TomlArray)?.Select(ParsePlayer).ToList();
        if (players is { Count: 3 } && !players.Contains(null))
        {
            return players!;
        }

        ReportDefault(key);
        return fallback;
    }

    private static PlayerConfig? ParsePlayer(object? entry) =>
        entry is TomlArray and [string { Length: > 0 } character, string { Length: > 0 } suit]
            ? new(character, suit)
            : null;

    private static void ReportDefault(string key) =>
        Debug.LogError(
            $"SplitScreenMod: '{key}' is missing or invalid in mod.toml, using the default"
        );
}
