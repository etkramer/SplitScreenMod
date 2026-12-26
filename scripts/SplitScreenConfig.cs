using System.Globalization;

namespace Etkramer.SplitScreen;

/// <summary>The character and suit of an extra player.</summary>
public sealed record PlayerConfig(string Character, string Suit)
{
    public readonly string MeshName = $"{Character}_{Suit}";
}

/// <summary>The [options] of mod.toml.</summary>
public sealed class SplitScreenConfig
{
    public required bool UseHorizontalLayout { get; init; }
    public required bool UseLetterboxing { get; init; }
    public required float LetterboxAspect { get; init; }
    public required bool UseKeyboardPlayer { get; init; }

    /// <summary>P2, P3 and P4, in that order.</summary>
    public required List<PlayerConfig> Players { get; init; }

    /// <summary>Reads a parsed mod.toml. Missing options get their default.</summary>
    public static SplitScreenConfig Parse(TomlTable toml)
    {
        var options = Get(toml, "options", new TomlTable());

        return new()
        {
            UseHorizontalLayout = Get(options, "layout_horizontal", true),
            UseLetterboxing = Get(options, "letterboxing", false),
            LetterboxAspect = Get(options, "letterbox_aspect", 16f / 9f),
            UseKeyboardPlayer = Get(options, "keyboard_player", false),
            Players =
            [
                .. Get(options, "players", new TomlArray())
                    .Cast<TomlArray>()
                    .Select(p => new PlayerConfig((string)p[0]!, (string)p[1]!)),
            ],
        };
    }

    private static T Get<T>(TomlTable table, string key, T fallback) =>
        !table.TryGetValue(key, out var value) ? fallback
        : value is T typed ? typed
        : (T)Convert.ChangeType(value, typeof(T), CultureInfo.InvariantCulture);
}
