using Avalonia.Threading;

namespace Artefactus.Desktop;

/// <summary>
/// Where the models hand work back to the window. The application uses the Avalonia dispatcher; tests use one that runs the
/// work at once, so a view model can be exercised without a message loop.
/// </summary>
public interface IUiDispatcher
{
    bool IsOnUiThread { get; }

    void Post(Action action);
}

/// <summary>The dispatcher of the running Avalonia application.</summary>
public sealed class AvaloniaUiDispatcher : IUiDispatcher
{
    public bool IsOnUiThread => Dispatcher.UIThread.CheckAccess();

    public void Post(Action action)
    {
        if (IsOnUiThread) action();
        else Dispatcher.UIThread.Post(action);
    }
}
