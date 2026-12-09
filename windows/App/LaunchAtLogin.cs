using Microsoft.Win32;

namespace Nexonic.App;

/// <summary>
/// Options → General → Start with Windows: an entry in this user's Run list that opens the app in the tray
/// (--startup), so downloads and queues continue without a window. Rewritten at every start, so it follows the app
/// when an update moves it. The Microsoft Store edition's folder changes with each version, so it starts through the
/// app's alias in WindowsApps instead.
/// </summary>
public static class LaunchAtLogin
{
    const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    const string Name = "Nexonic Download Manager";

    public static string? Command()
    {
        var exe = Environment.ProcessPath;
        if (string.IsNullOrEmpty(exe)) return null;
        if (exe.Contains(@"\WindowsApps\", StringComparison.OrdinalIgnoreCase))
            exe = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Microsoft", "WindowsApps", "NexonicDownloadManager.exe");
        return $"\"{exe}\" --startup";
    }

    public static void Apply(bool on)
    {
        try
        {
            using var key = Registry.CurrentUser.CreateSubKey(RunKey, writable: true);
            if (!on) { key.DeleteValue(Name, throwOnMissingValue: false); return; }
            if (Command() is { } command && key.GetValue(Name) as string != command) key.SetValue(Name, command);
        }
        catch { /* the Run list is locked by policy: the option just has no effect */ }
    }
}
