using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using Nexonic.Core;

namespace Nexonic.App;

/// <summary>
/// The notification-area icon, drawn by Windows itself (Shell_NotifyIcon). Its menu is a native Windows menu built from
/// <see cref="Menu"/> each time it opens: Windows runs it (TrackPopupMenuEx), so it keeps the focus and stays open on
/// every setup. A WPF popup opened from the hidden tray window could lose the focus and close at once (#284, #287).
/// </summary>
sealed class TrayIcon : IDisposable
{
    const int CallbackMessage = 0x8000 + 1;  // WM_APP + 1
    const uint NIM_ADD = 0, NIM_MODIFY = 1, NIM_DELETE = 2, NIM_SETVERSION = 4, NOTIFYICON_VERSION_4 = 4;
    const uint NIF_MESSAGE = 1, NIF_ICON = 2, NIF_TIP = 4, NIF_INFO = 0x10;
    const uint NIIF_INFO = 1;
    const int WM_LBUTTONDBLCLK = 0x203, WM_CONTEXTMENU = 0x7B, WM_NULL = 0;
    const uint MF_STRING = 0, MF_GRAYED = 1, MF_CHECKED = 8, MF_POPUP = 0x10, MF_SEPARATOR = 0x800;
    const uint TPM_RIGHTBUTTON = 2, TPM_NONOTIFY = 0x80, TPM_RETURNCMD = 0x100, TPM_LAYOUTRTL = 0x8000;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct NotifyIconData
    {
        public uint cbSize;
        public IntPtr hWnd;
        public uint uID;
        public uint uFlags;
        public uint uCallbackMessage;
        public IntPtr hIcon;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string szTip;
        public uint dwState;
        public uint dwStateMask;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string szInfo;
        public uint uTimeoutOrVersion;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string szInfoTitle;
        public uint dwInfoFlags;
        public Guid guidItem;
        public IntPtr hBalloonIcon;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] static extern bool Shell_NotifyIconW(uint message, ref NotifyIconData data);
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] static extern uint ExtractIconExW(string file, int index, IntPtr[]? large, IntPtr[] small, uint count);
    [DllImport("user32.dll")] static extern bool DestroyIcon(IntPtr icon);
    [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr hWnd);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern uint RegisterWindowMessageW(string name);
    [DllImport("user32.dll")] static extern IntPtr CreatePopupMenu();
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern bool AppendMenuW(IntPtr menu, uint flags, IntPtr id, string? text);
    [DllImport("user32.dll")] static extern int TrackPopupMenuEx(IntPtr menu, uint flags, int x, int y, IntPtr hwnd, IntPtr tpm);
    [DllImport("user32.dll")] static extern bool DestroyMenu(IntPtr menu);
    [DllImport("user32.dll")] static extern bool PostMessageW(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam);
    [DllImport("user32.dll")] static extern bool GetCursorPos(out Point32 point);
    // Undocumented but stable since Windows 10 1903: lets the native menu follow the app's light or dark look.
    [DllImport("uxtheme.dll", EntryPoint = "#135")] static extern int SetPreferredAppMode(int mode);
    [DllImport("uxtheme.dll", EntryPoint = "#136")] static extern void FlushMenuThemes();

    [StructLayout(LayoutKind.Sequential)] struct Point32 { public int X, Y; }

    readonly HwndSource window;
    readonly IntPtr icon;
    readonly uint taskbarCreated;
    readonly string tip;
    bool added, disposed, showing;

    public event Action? DoubleClick;
    /// <summary>The menu's items (never shown itself): headers, ticks, sub-menus and Click handlers are read from here.</summary>
    public ContextMenu Menu { get; } = new();

    public TrayIcon(string tip)
    {
        this.tip = tip.Length > 127 ? tip[..127] : tip;
        // A hidden window that receives the icon's mouse messages (and Explorer's "taskbar restarted" broadcast).
        window = new HwndSource(new HwndSourceParameters("Nexonic Download Manager tray") { Width = 0, Height = 0, WindowStyle = 0 });
        window.AddHook(Hook);
        taskbarCreated = RegisterWindowMessageW("TaskbarCreated");
        var small = new IntPtr[1];
        ExtractIconExW(Environment.ProcessPath!, 0, null, small, 1);
        icon = small[0];
        Add();
    }

    NotifyIconData Data(uint flags) => new()
    {
        cbSize = (uint)Marshal.SizeOf<NotifyIconData>(), hWnd = window.Handle, uID = 1, uFlags = flags,
        uCallbackMessage = CallbackMessage, hIcon = icon, szTip = tip, szInfo = "", szInfoTitle = "",
    };

    void Add()
    {
        var d = Data(NIF_MESSAGE | NIF_ICON | NIF_TIP);
        added = Shell_NotifyIconW(NIM_ADD, ref d);
        if (!added) return;
        // Version 4: a right-click (or Shift+F10 / the menu key) arrives once, as WM_CONTEXTMENU.
        d.uTimeoutOrVersion = NOTIFYICON_VERSION_4;
        Shell_NotifyIconW(NIM_SETVERSION, ref d);
    }

    /// <summary>A notification next to the icon (Windows shows it as a toast).</summary>
    public void Balloon(string title, string text)
    {
        if (!added || disposed) return;
        var d = Data(NIF_INFO);
        d.szInfoTitle = title.Length > 63 ? title[..63] : title;
        d.szInfo = text.Length > 255 ? text[..254] + "…" : text;
        d.uTimeoutOrVersion = 3000;
        d.dwInfoFlags = NIIF_INFO;
        Shell_NotifyIconW(NIM_MODIFY, ref d);
    }

    IntPtr Hook(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == CallbackMessage)
        {
            switch ((int)lParam & 0xFFFF)
            {
                case WM_LBUTTONDBLCLK: DoubleClick?.Invoke(); break;
                case WM_CONTEXTMENU: ShowMenu((short)((long)wParam & 0xFFFF), (short)(((long)wParam >> 16) & 0xFFFF)); break;
            }
            handled = true;
        }
        else if (taskbarCreated != 0 && msg == (int)taskbarCreated && !disposed) Add();  // Explorer restarted: show the icon again
        return IntPtr.Zero;
    }

    void ShowMenu(int x, int y)
    {
        if (showing || disposed) return;
        showing = true;
        try
        {
            // Let the owners refresh ticks and words first, as they did when the WPF menu opened.
            Menu.RaiseEvent(new RoutedEventArgs(ContextMenu.OpenedEvent, Menu));
            if (x == 0 && y == 0 && GetCursorPos(out var p)) (x, y) = (p.X, p.Y);
            FollowTheme();
            var commands = new List<MenuItem>();
            var native = Build(Menu.Items, commands);
            try
            {
                // Microsoft's rule for notification-area menus: the owner window takes the foreground first, and a
                // message is posted afterwards, or the menu would not close when the user clicks elsewhere.
                SetForegroundWindow(window.Handle);
                var flags = TPM_RIGHTBUTTON | TPM_RETURNCMD | TPM_NONOTIFY | (L.RightToLeft ? TPM_LAYOUTRTL : 0);
                var chosen = TrackPopupMenuEx(native, flags, x, y, window.Handle, IntPtr.Zero);
                PostMessageW(window.Handle, WM_NULL, IntPtr.Zero, IntPtr.Zero);
                if (chosen > 0 && chosen <= commands.Count) Run(commands[chosen - 1]);
            }
            finally { DestroyMenu(native); }
        }
        finally { showing = false; }
    }

    /// <summary>A native menu from the WPF items. Each command gets the number of its place in the list.</summary>
    static IntPtr Build(ItemCollection items, List<MenuItem> commands)
    {
        var menu = CreatePopupMenu();
        var lastWasSeparator = true;
        foreach (var o in items)
        {
            if (o is Separator)
            {
                if (!lastWasSeparator) AppendMenuW(menu, MF_SEPARATOR, IntPtr.Zero, null);
                lastWasSeparator = true;
                continue;
            }
            if (o is not MenuItem item || item.Visibility != Visibility.Visible) continue;
            var text = Text(item.Header);
            var flags = MF_STRING | (item.IsEnabled ? 0 : MF_GRAYED) | (item.IsChecked ? MF_CHECKED : 0);
            if (item.HasItems)
            {
                item.RaiseEvent(new RoutedEventArgs(MenuItem.SubmenuOpenedEvent, item));
                AppendMenuW(menu, flags | MF_POPUP, Build(item.Items, commands), text);
            }
            else
            {
                commands.Add(item);
                AppendMenuW(menu, flags, (IntPtr)commands.Count, text);
            }
            lastWasSeparator = false;
        }
        return menu;
    }

    /// <summary>WPF marks the access key with _, Windows with &amp;.</summary>
    static string Text(object? header)
    {
        var s = header?.ToString() ?? "";
        var b = new System.Text.StringBuilder(s.Length + 2);
        for (var i = 0; i < s.Length; i++)
        {
            if (s[i] == '&') b.Append("&&");
            else if (s[i] == '_' && i + 1 < s.Length && s[i + 1] == '_') { b.Append('_'); i++; }
            else if (s[i] == '_') b.Append('&');
            else b.Append(s[i]);
        }
        return b.ToString();
    }

    /// <summary>What a click on the WPF item would do: tick or untick it, then its Click handlers.</summary>
    static void Run(MenuItem item)
    {
        if (item.IsCheckable) item.IsChecked = !item.IsChecked;
        item.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent, item));
    }

    /// <summary>The native menu in the app's look: dark when the app is dark (Options → Appearance), light otherwise.</summary>
    static void FollowTheme()
    {
        try
        {
#pragma warning disable WPF0001
            var dark = Application.Current?.ThemeMode == ThemeMode.Dark;
#pragma warning restore WPF0001
            SetPreferredAppMode(dark ? 2 : 3);  // ForceDark : ForceLight
            FlushMenuThemes();
        }
        catch { }  // older Windows: the standard light menu
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        if (added) { var d = Data(0); Shell_NotifyIconW(NIM_DELETE, ref d); }
        if (icon != IntPtr.Zero) DestroyIcon(icon);
        window.Dispose();
    }

    public static MenuItem Item(string header, Action click)
    {
        var item = new MenuItem { Header = header };
        item.Click += (_, _) => click();
        return item;
    }
}
