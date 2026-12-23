using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.UI.Xaml.Controls;
using Cadence.Core.Model;
using Cadence.Core.Storage;
using Cadence.Services;

namespace Cadence.ViewModels;

public sealed partial class MainViewModel : ObservableObject
{
    private static readonly TimeSpan InfoTimeout = TimeSpan.FromSeconds(8);

    internal MainViewModel(DataService data)
    {
        Data = data;
        Appearance = new AppearanceSettingsViewModel(data);
        Timer = new TimerViewModel(data);
        Dashboard = new DashboardViewModel(data, Timer);
        Update = new UpdateViewModel(data, this);
        data.Changed += UpdateReview;
        data.HistoryMoved += () => Dismiss("undo"); // its button would undo something else now
        data.ReloadedExternal += disk => Show(new Notice
        {
            Key = "sync",
            Title = $"Updated from {disk.WrittenByName}",
            Message = $"Loaded the changes saved there at {disk.WrittenAt.ToLocalTime():t}.",
        }, InfoTimeout);
        data.ConflictDetected += AskWhichVersion;
        data.ConflictCopiesFound += copies => Show(new Notice
        {
            Key = "conflict-copies",
            Title = "Sync conflict copies",
            Message = copies.Count == 1
                ? $"The data folder has a conflicting copy, {Path.GetFileName(copies[0])}. Review it in Settings → Data."
                : $"The data folder has {copies.Count} conflicting copies of data.json. Review them in Settings → Data.",
            Severity = InfoBarSeverity.Warning,
            PrimaryText = "Open settings",
            PrimaryCommand = OpenDataSettingsCommand,
        });
        data.SaveProblem += message =>
        {
            if (message is null) Dismiss("save");
            else Show(new Notice { Key = "save", Title = "Couldn't save", Message = message, Severity = InfoBarSeverity.Error });
        };
    }

    internal DataService Data { get; }

    public AppearanceSettingsViewModel Appearance { get; }

    public TimerViewModel Timer { get; }

    public DashboardViewModel Dashboard { get; }

    public UpdateViewModel Update { get; }

    public ObservableCollection<Notice> Notices { get; } = [];

    /// <summary>Raised by <see cref="OpenDataSettingsCommand"/>; the window shows Settings → Data.</summary>
    public event Action? DataSettingsRequested;

    [RelayCommand]
    private void OpenDataSettings() => DataSettingsRequested?.Invoke();

    /// <summary>"Adjust" on an auto-stop notice: the window opens the task (first) at that session.</summary>
    public event Action<Guid, Guid>? SessionRequested;

    /// <summary>"Deleted 'X'" with an Undo button. Call after the delete was marked as a change.</summary>
    internal void ShowDeleted(string what) => Show(new Notice
    {
        Key = "undo",
        Title = $"Deleted {what}",
        PrimaryText = "Undo",
        PrimaryCommand = new RelayCommand(Undo),
    }, InfoTimeout);

    internal void Undo()
    {
        if (Data.Undo() is { } task) Show(new Notice
        {
            Key = "undo",
            Title = $"Can't undo further back than “{task}”",
            Message = "That task has tracked time, which would be lost. You can still delete it.",
        }, InfoTimeout);
    }

    /// <summary>How the update went that closed the previous dashboard.</summary>
    internal void ReportUpdate(bool done, Version current, string wanted)
    {
        if (done) Show(new Notice { Key = "update", Title = $"Cadence is updated to {current}", Severity = InfoBarSeverity.Success }, InfoTimeout);
        else Show(new Notice
        {
            Key = "update",
            Title = $"The update to {wanted} wasn't installed",
            Message = $"You still have version {current}, and your data is as it was. You can try again in Settings → About.",
            Severity = InfoBarSeverity.Error,
        });
    }

    private Guid? _review;

    /// <summary>
    /// A session that was ended for the user (no answer to the reminder, a crash) gets a notice until it's closed,
    /// adjusted or edited; with more of them, one after the other.
    /// </summary>
    private void UpdateReview()
    {
        var review = TaskTimer.NeedsReview(Data.Data);
        if (review?.Session.Id == _review) return;
        _review = review?.Session.Id;
        if (review is not var (task, session)) { Dismiss("review"); return; }

        var end = session.End.ToLocalTime();
        var at = DateOnly.FromDateTime(end.DateTime) == DashboardViewModel.Today ? "" : end.ToString("ddd d MMM, ", CultureInfo.InvariantCulture);
        Show(new Notice
        {
            Key = "review",
            Title = $"Timer for “{task.Title}” was auto-stopped at {at}{end.ToString("H:mm", CultureInfo.InvariantCulture)}",
            Message = session.EndReason == SessionEndReason.Recovered
                ? "The app or the PC stopped unexpectedly; this is when it was last seen running."
                : "There was no answer to the reminder, so the time counts until then.",
            Severity = InfoBarSeverity.Warning,
            PrimaryText = "Adjust",
            PrimaryCommand = new RelayCommand(() =>
            {
                Reviewed(session.Id);
                SessionRequested?.Invoke(task.Id, session.Id);
            }),
            Closed = () => Reviewed(session.Id),
        });
    }

    private void Reviewed(Guid session)
    {
        if (Data.Data.Tasks.SelectMany(t => t.Sessions).FirstOrDefault(s => s.Id == session) is not { } found) return;
        found.NeedsReview = false;
        Data.MarkChanged(undo: false);
    }

    public void Show(Notice notice, TimeSpan? timeout = null)
    {
        Dismiss(notice.Key);
        notice.CloseCommand = new RelayCommand(() =>
        {
            Notices.Remove(notice);
            notice.Closed?.Invoke();
        });
        Notices.Add(notice);
        if (timeout is { } t) _ = RemoveLaterAsync(notice, t);
    }

    private async Task RemoveLaterAsync(Notice notice, TimeSpan delay)
    {
        await Task.Delay(delay); // resumes on the UI thread
        Notices.Remove(notice);
    }

    public void Dismiss(string key)
    {
        foreach (var old in Notices.Where(n => n.Key == key).ToList()) Notices.Remove(old);
    }

    private void AskWhichVersion(DataHeader disk) => Show(new Notice
    {
        Key = "sync",
        Title = $"Changed on {disk.WrittenByName}",
        Message = $"The data was changed there at {disk.WrittenAt.ToLocalTime():t} while you had unsaved changes here. The version you don't keep goes to a snapshot.",
        Severity = InfoBarSeverity.Warning,
        IsClosable = false,
        PrimaryText = "Load theirs",
        PrimaryCommand = new RelayCommand(() => Resolve(Data.LoadTheirs, disk)),
        SecondaryText = "Keep mine",
        SecondaryCommand = new RelayCommand(() => Resolve(Data.KeepMine, disk)),
    });

    private void Resolve(Action choice, DataHeader disk)
    {
        Dismiss("sync");
        try { choice(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or DataFileException)
        {
            Show(new Notice { Key = "save", Title = "That didn't work", Message = e.Message, Severity = InfoBarSeverity.Error });
            AskWhichVersion(disk); // nothing is saved until this is settled
        }
    }
}
