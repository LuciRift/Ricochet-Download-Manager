using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows.Input;

namespace Ricochet.App.ViewModels;

/// <summary>
/// The smallest useful base for a bindable object.
/// </summary>
/// <remarks>
/// Hand-written rather than taken from a toolkit. It is twenty lines, it is
/// the only thing this app needed from one, and a dependency that exists to
/// save twenty lines is a dependency to keep up to date for the life of the
/// project.
/// </remarks>
public abstract class Observable : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;

    protected void Raise([CallerMemberName] string? name = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));

    /// <summary>Sets a field and reports it, returning whether anything
    /// actually changed so a caller can skip work it does not need.</summary>
    protected bool Set<T>(ref T field, T value, [CallerMemberName] string? name = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return false;
        field = value;
        Raise(name);
        return true;
    }
}

/// <summary>A command backed by a delegate, with an optional guard.</summary>
public sealed class Command : ICommand
{
    private readonly Action _run;
    private readonly Func<bool>? _can;

    public Command(Action run, Func<bool>? can = null)
    {
        _run = run;
        _can = can;
    }

    public event EventHandler? CanExecuteChanged;

    public bool CanExecute(object? parameter) => _can?.Invoke() ?? true;

    public void Execute(object? parameter)
    {
        if (CanExecute(parameter)) _run();
    }

    /// <summary>Called by a view model when the answer to
    /// <see cref="CanExecute"/> may have changed.</summary>
    public void Refresh() => CanExecuteChanged?.Invoke(this, EventArgs.Empty);
}

/// <summary>
/// An asynchronous command that cannot be started twice.
/// </summary>
/// <remarks>
/// Running is part of the guard, so a double click on Send cannot post a
/// reply twice, and the button goes insensitive for the duration without
/// every view having to track that itself.
/// </remarks>
public sealed class AsyncCommand : ICommand
{
    private readonly Func<Task> _run;
    private readonly Func<bool>? _can;
    private bool _running;

    public AsyncCommand(Func<Task> run, Func<bool>? can = null)
    {
        _run = run;
        _can = can;
    }

    public event EventHandler? CanExecuteChanged;

    public bool IsRunning => _running;

    public bool CanExecute(object? parameter) => !_running && (_can?.Invoke() ?? true);

    public async void Execute(object? parameter)
    {
        if (!CanExecute(parameter)) return;
        _running = true;
        Refresh();
        try
        {
            await _run();
        }
        finally
        {
            _running = false;
            Refresh();
        }
    }

    public void Refresh() => CanExecuteChanged?.Invoke(this, EventArgs.Empty);
}
