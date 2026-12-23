using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Cadence.Core.Model;
using Cadence.Services;
using Windows.UI;

namespace Cadence.ViewModels;

public sealed partial class GradientPresetItem(GradientPreset preset)
{
    public string Name { get; } = preset.Name;
    public Color From { get; } = AppearanceSettingsViewModel.ParseHex(preset.From, default);
    public Color To { get; } = AppearanceSettingsViewModel.ParseHex(preset.To, default);
}

/// <summary>
/// Settings → Appearance: the window background, stored in the shared settings so both PCs use it.
/// The window follows <see cref="Background"/> and the gradient colours.
/// </summary>
public sealed partial class AppearanceSettingsViewModel : ObservableObject
{
    private readonly DataService _data;
    private bool _loading;

    internal AppearanceSettingsViewModel(DataService data)
    {
        _data = data;
        data.Changed += Load;
        Load();
    }

    /// <summary>ComboBox items, in <see cref="BackgroundMode"/> order.</summary>
    public string[] BackgroundNames { get; } = ["Solid", "Mica", "Mica Alt", "Acrylic", "Gradient"];

    public GradientPresetItem[] Presets { get; } = [.. Palette.Gradients.Select(p => new GradientPresetItem(p))];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Background), nameof(IsGradient))]
    public partial int BackgroundIndex { get; set; } = (int)BackgroundMode.Acrylic;

    [ObservableProperty]
    public partial Color GradientFrom { get; set; }

    [ObservableProperty]
    public partial Color GradientTo { get; set; }

    public BackgroundMode Background => Enum.IsDefined((BackgroundMode)BackgroundIndex) ? (BackgroundMode)BackgroundIndex : BackgroundMode.Acrylic;
    public bool IsGradient => Background == BackgroundMode.Gradient;

    partial void OnBackgroundIndexChanged(int value) => Store();
    partial void OnGradientFromChanged(Color value) => Store();
    partial void OnGradientToChanged(Color value) => Store();

    [RelayCommand]
    private void ApplyPreset(GradientPresetItem preset)
    {
        GradientFrom = preset.From;
        GradientTo = preset.To;
    }

    private void Load()
    {
        var settings = _data.Data.Settings;
        var fallback = Palette.Gradients[0];
        _loading = true;
        BackgroundIndex = (int)settings.Background;
        GradientFrom = ParseHex(settings.GradientFrom, ParseHex(fallback.From, default));
        GradientTo = ParseHex(settings.GradientTo, ParseHex(fallback.To, default));
        _loading = false;
    }

    private void Store()
    {
        if (_loading) return;
        var settings = _data.Data.Settings;
        settings.Background = Background;
        settings.GradientFrom = ToHex(GradientFrom);
        settings.GradientTo = ToHex(GradientTo);
        _data.MarkChanged();
    }

    /// <summary>Parses <c>#RRGGBB</c>; anything else gives <paramref name="fallback"/>.</summary>
    public static Color ParseHex(string? hex, Color fallback) =>
        hex is ['#', .. var digits] && digits.Length == 6 && uint.TryParse(digits, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var rgb)
            ? Color.FromArgb(255, (byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb)
            : fallback;

    public static string ToHex(Color c) => $"#{c.R:X2}{c.G:X2}{c.B:X2}";
}
