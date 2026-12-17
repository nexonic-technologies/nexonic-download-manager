using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Windows;

namespace Nexonic.App;

/// <summary>
/// Opens downloaded files and folders without ever closing the app. A file Windows has no app for (a .dmg, say) gets
/// Windows' "Open with" list; a file that was moved or deleted gets a message instead of an error.
/// </summary>
public static class FileOpener
{
    const int NoAssociation = 1155, Cancelled = 1223;

    public static void Open(string? path, Window? owner = null)
    {
        if (string.IsNullOrEmpty(path)) return;
        if (!File.Exists(path) && !Directory.Exists(path)) { Missing(path, owner); return; }
        try { Process.Start(new ProcessStartInfo(path) { UseShellExecute = true }); }
        catch (Win32Exception e) when (e.NativeErrorCode == NoAssociation) { OpenWith(path, owner); }
        catch (Win32Exception e) when (e.NativeErrorCode == Cancelled) { }
        catch (Exception e) { Problem($"{Path.GetFileName(path)} can't be opened: {e.Message}", owner); }
    }

    /// <summary>Windows' "Open with" list.</summary>
    public static void OpenWith(string? path, Window? owner = null)
    {
        if (string.IsNullOrEmpty(path)) return;
        if (!File.Exists(path)) { Missing(path, owner); return; }
        try { Process.Start(new ProcessStartInfo("rundll32.exe") { ArgumentList = { "shell32.dll,OpenAs_RunDLL", path }, UseShellExecute = false }); }
        catch (Exception e) { Problem($"{Path.GetFileName(path)} can't be opened: {e.Message}", owner); }
    }

    /// <summary>Shows the file selected in File Explorer, or its folder when the file is gone.</summary>
    public static void ShowInFolder(string? path, Window? owner = null)
    {
        if (string.IsNullOrEmpty(path)) return;
        try
        {
            if (File.Exists(path) || Directory.Exists(path)) Process.Start("explorer.exe", $"/select,\"{path}\"");
            else if (Path.GetDirectoryName(path) is { } folder && Directory.Exists(folder)) Process.Start("explorer.exe", $"\"{folder}\"");
            else Missing(path, owner);
        }
        catch (Exception e) { Problem($"The folder can't be shown: {e.Message}", owner); }
    }

    static void Missing(string path, Window? owner) =>
        Problem($"{Path.GetFileName(path)} is no longer where it was saved. It may have been moved, renamed or deleted.\n\n{path}", owner);

    static void Problem(string text, Window? owner)
    {
        if (owner != null) MessageBox.Show(owner, text, "Nexonic Download Manager", MessageBoxButton.OK, MessageBoxImage.Information);
        else MessageBox.Show(text, "Nexonic Download Manager", MessageBoxButton.OK, MessageBoxImage.Information);
    }
}
