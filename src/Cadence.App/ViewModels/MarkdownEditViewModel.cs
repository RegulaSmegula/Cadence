using CommunityToolkit.Mvvm.ComponentModel;
using Cadence.Core.Model;

namespace Cadence.ViewModels;

/// <summary>
/// The text of a <see cref="Controls.MarkdownEditor"/>: a description or a document. What is typed goes to
/// <paramref name="save"/> at once (null when blank), with true for typing, which is one step for undo until a pause.
/// </summary>
public sealed partial class MarkdownEditViewModel(string? stored, Action<string?, bool> save) : ObservableObject
{
    /// <summary>As typed: the TextBox has its own line breaks.</summary>
    private string _text = stored ?? "";

    public string Text
    {
        get => _text;
        set => Set(value, typing: true);
    }

    private void Set(string value, bool typing)
    {
        if (value == _text) return;
        _text = value;
        Changed();
        save(ToStore(value), typing);
    }

    private static string? ToStore(string text) => string.IsNullOrWhiteSpace(text) ? null : text.ReplaceLineEndings("\n");

    /// <summary>The stored text may have changed elsewhere: undo, or other data was loaded.</summary>
    internal void Refresh(string? stored)
    {
        if (ToStore(_text) == stored) return;
        _text = stored ?? "";
        Changed();
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ButtonText), nameof(ShowRendered), nameof(ShowHint), nameof(Rendered))]
    public partial bool IsEditing { get; set; }

    public bool HasText => !string.IsNullOrWhiteSpace(_text);
    public string ButtonText => IsEditing ? "Done" : "Edit";
    public bool ShowRendered => !IsEditing && HasText;
    public bool ShowHint => !IsEditing && !HasText;
    /// <summary>For the view mode; empty while editing, so it isn't built at every keystroke.</summary>
    public string Rendered => ShowRendered ? _text : "";

    internal void ToggleCheck(int line) => Set(Markdown.ToggleCheck(_text, line), typing: false);

    /// <summary>Adds an image at the end, in a paragraph of its own.</summary>
    internal void Append(string markdown) => Set(HasText ? $"{_text.TrimEnd()}\n\n{markdown}" : markdown, typing: false);

    private void Changed()
    {
        foreach (var name in (string[])[nameof(Text), nameof(HasText), nameof(ShowRendered), nameof(ShowHint), nameof(Rendered)]) OnPropertyChanged(name);
    }
}
