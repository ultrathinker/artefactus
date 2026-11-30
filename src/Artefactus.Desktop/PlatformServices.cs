using System.Diagnostics;
using Avalonia.Controls;

namespace Artefactus.Desktop;

/// <summary>Opens an address in the owner's default browser.</summary>
public interface IBrowserLauncher
{
    void Open(string url);
}

/// <summary>Puts text on the clipboard.</summary>
public interface IClipboardService
{
    Task SetTextAsync(string text);
}

/// <summary>Shows folders and files in Explorer.</summary>
public interface IShellService
{
    void OpenFolder(string path);
}

/// <summary>The answer to a question with a tick box: <see cref="Option"/> is true only for a confirmed, ticked one.</summary>
public readonly record struct ConfirmAnswer(bool Confirmed, bool Option);

/// <summary>Asks the owner a yes/no question in a small window of its own (never drawn over the web view).</summary>
public interface IConfirmer
{
    Task<bool> ConfirmAsync(string title, string message, string confirmLabel);

    /// <summary>The same question with a tick box under it, labelled <paramref name="option"/> and not ticked at first.</summary>
    Task<ConfirmAnswer> ConfirmAsync(string title, string message, string confirmLabel, string option);
}

public sealed class SystemBrowserLauncher : IBrowserLauncher
{
    public void Open(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
        {
            AppLog.Warn("Refused to open a non-web address in the browser.");
            return;
        }

        try
        {
            Process.Start(new ProcessStartInfo(uri.AbsoluteUri) { UseShellExecute = true });
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            AppLog.Error("The browser did not open.", e);
        }
    }
}

public sealed class ExplorerShellService : IShellService
{
    public void OpenFolder(string path)
    {
        if (!Directory.Exists(path)) return;
        try
        {
            Process.Start(new ProcessStartInfo("explorer.exe") { ArgumentList = { path }, UseShellExecute = false });
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            AppLog.Error("Explorer did not open the folder.", e);
        }
    }
}

/// <summary>The clipboard of a window; it waits for the window to exist.</summary>
public sealed class WindowClipboardService : IClipboardService
{
    readonly Func<TopLevel?> _topLevel;

    public WindowClipboardService(Func<TopLevel?> topLevel) => _topLevel = topLevel;

    public async Task SetTextAsync(string text)
    {
        var clipboard = _topLevel()?.Clipboard;
        if (clipboard is null) return;
        try
        {
            await clipboard.SetTextAsync(text);
        }
        catch (Exception e) when (e is System.Runtime.InteropServices.COMException or InvalidOperationException or UnauthorizedAccessException)
        {
            AppLog.Error("The clipboard is busy.", e);
        }
    }
}
