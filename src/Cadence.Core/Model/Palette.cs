namespace Cadence.Core.Model;

/// <summary>A named colour, stored as <c>#RRGGBB</c>.</summary>
public readonly record struct NamedColor(string Name, string Hex);

/// <summary>A two-colour preset for the Gradient background.</summary>
public readonly record struct GradientPreset(string Name, string From, string To);

/// <summary>Fixed colours: mid-tones that read on light and dark surfaces as chips, bars and dots.</summary>
public static class Palette
{
    /// <summary>Project and epic colours.</summary>
    public static readonly NamedColor[] Colors =
    [
        new("Red", "#E5484D"),
        new("Orange", "#F17A2E"),
        new("Amber", "#E0A100"),
        new("Lime", "#7CB518"),
        new("Green", "#2FA866"),
        new("Teal", "#12A594"),
        new("Cyan", "#1E9FC7"),
        new("Blue", "#3B7DED"),
        new("Indigo", "#5B5BD6"),
        new("Violet", "#8E4EC6"),
        new("Pink", "#D6409F"),
        new("Slate", "#6B7A90"),
    ];

    /// <summary>Gradient background presets (Settings → Appearance). The first is the default.</summary>
    public static readonly GradientPreset[] Gradients =
    [
        new("Dusk", "#3A5BA0", "#8E5BA8"),
        new("Ocean", "#1D5F8A", "#1E9C8C"),
        new("Sunset", "#C2553F", "#8E3D78"),
        new("Forest", "#2E6B4F", "#8A9A3A"),
        new("Slate", "#36404F", "#6B7A90"),
        new("Ember", "#8A2E2E", "#D08A2E"),
    ];
}
