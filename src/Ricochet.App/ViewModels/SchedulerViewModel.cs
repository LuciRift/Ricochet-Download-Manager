using System.Globalization;
using Ricochet.Core.Infrastructure;
using Ricochet.Core.Model;

namespace Ricochet.App.ViewModels;

/// <summary>A day of the week in the schedule.</summary>
public sealed class DayToggle(DayOfWeek day, bool on, Action changed) : Observable
{
    private bool _on = on;
    public DayOfWeek Day { get; } = day;
    public string Label { get; } = CultureInfo.CurrentCulture.DateTimeFormat.GetAbbreviatedDayName(day);
    public bool On
    {
        get => _on;
        set
        {
            if (Set(ref _on, value)) changed();
        }
    }
}

/// <summary>When downloads run and how fast: the schedule, the queue's
/// width, and the global speed limit.</summary>
public sealed class SchedulerViewModel : Observable
{
    private readonly ShellViewModel _shell;
    private int _running;
    private int _queued;
    private string _speed = "0 B/s";

    public SchedulerViewModel(ShellViewModel shell)
    {
        _shell = shell;
        var s = shell.Settings.Schedule;
        // Monday first, the way the week is usually drawn.
        foreach (var day in new[] { DayOfWeek.Monday, DayOfWeek.Tuesday, DayOfWeek.Wednesday, DayOfWeek.Thursday, DayOfWeek.Friday, DayOfWeek.Saturday, DayOfWeek.Sunday })
            Days.Add(new DayToggle(day, s.Days.Contains(day), SaveDays));
        SetLimit = new RelayCommand<string>(kb => GlobalLimit = int.TryParse(kb, out var v) ? v : 0);
    }

    private Settings Settings => _shell.Settings;

    public List<DayToggle> Days { get; } = [];
    public RelayCommand<string> SetLimit { get; }

    public int Running { get => _running; private set => Set(ref _running, value); }
    public int Queued { get => _queued; private set => Set(ref _queued, value); }
    public string Speed { get => _speed; private set => Set(ref _speed, value); }

    public bool Enabled
    {
        get => Settings.Schedule.Enabled;
        set
        {
            if (Settings.Schedule.Enabled == value) return;
            Settings.Schedule.Enabled = value;
            Save();
        }
    }

    public TimeSpan Start
    {
        get => Settings.Schedule.Start;
        set
        {
            if (Settings.Schedule.Start == value) return;
            Settings.Schedule.Start = value;
            Save();
        }
    }

    public TimeSpan Stop
    {
        get => Settings.Schedule.Stop;
        set
        {
            if (Settings.Schedule.Stop == value) return;
            Settings.Schedule.Stop = value;
            Save();
        }
    }

    public int AfterQueueIndex
    {
        get => (int)Settings.Schedule.AfterQueue;
        set
        {
            if ((int)Settings.Schedule.AfterQueue == value || value < 0) return;
            Settings.Schedule.AfterQueue = (AfterQueue)value;
            Save();
        }
    }

    public double MaxConcurrent
    {
        get => Settings.MaxConcurrent;
        set
        {
            var v = (int)Math.Round(value);
            if (Settings.MaxConcurrent == v) return;
            Settings.MaxConcurrent = Math.Clamp(v, 1, 10);
            Save();
        }
    }

    /// <summary>KB/s, 0 for none.</summary>
    public int GlobalLimit
    {
        get => Settings.GlobalLimitKbps;
        set
        {
            if (Settings.GlobalLimitKbps == value) return;
            Settings.GlobalLimitKbps = Math.Max(0, value);
            Save();
            Raise(nameof(GlobalLimitText));
        }
    }

    public string GlobalLimitText
    {
        get => Settings.GlobalLimitKbps > 0 ? Settings.GlobalLimitKbps.ToString(CultureInfo.InvariantCulture) : string.Empty;
        set => GlobalLimit = int.TryParse(value?.Trim(), out var v) ? v : 0;
    }

    public string LimitLabel => Settings.GlobalLimitKbps > 0 ? Sizes.Rate(Settings.GlobalLimitKbps * 1024.0) : "No limit";

    public string WindowLabel
    {
        get
        {
            var s = Settings.Schedule;
            if (!s.Enabled) return "Downloads run whenever they are queued.";
            if (Scheduler.IsOpen(s, DateTime.Now)) return "The window is open now: queued downloads are running.";
            var next = Scheduler.NextOpening(s, DateTime.Now);
            return next is null ? "No days are ticked, so nothing will run." : $"Queued downloads wait until {next.Value:dddd HH:mm}.";
        }
    }

    public void Tick()
    {
        Running = _shell.Manager.ActiveCount;
        Queued = _shell.Manager.QueuedCount;
        Speed = Sizes.Rate(_shell.Manager.TotalSpeed);
        Raise(nameof(WindowLabel));
    }

    private void SaveDays()
    {
        Settings.Schedule.Days = Days.Where(d => d.On).Select(d => d.Day).ToList();
        Save();
    }

    private void Save()
    {
        _shell.SaveSettings();
        Raise(nameof(WindowLabel));
        Raise(nameof(LimitLabel));
    }
}

/// <summary>A command that takes the button's CommandParameter.</summary>
public sealed class RelayCommand<T>(Action<T?> run) : System.Windows.Input.ICommand
{
    public event EventHandler? CanExecuteChanged { add { } remove { } }
    public bool CanExecute(object? parameter) => true;
    public void Execute(object? parameter) => run(parameter is T t ? t : default);
}
