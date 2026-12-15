// Windows: tray icon with the native context menu of the system. Avalonia's TrayIcon draws the menu itself (a popup in
// the look of the app) and has no event for the right click, so on Windows the icon is added with Shell_NotifyIcon and
// the menu shown with TrackPopupMenuEx. Everything here runs on the UI thread; its message loop also serves this window.

using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Avalonia.Threading;

namespace ProjectManager.Services;

/// <summary>An entry of the tray menu: with an action, with a submenu, or (neither) a disabled text.</summary>
public sealed record TrayEntry(string Text, Action? Run = null, List<TrayEntry>? Sub = null)
{
    public static readonly TrayEntry Separator = new("");

    public bool Enabled => Run is not null || Sub is not null;
}

[SupportedOSPlatform("windows")]
public sealed class WindowsTray : IDisposable
{
    private const string ClassName = "ProjectManagerTray";

    // the window class is registered once and keeps the delegate, so it must never be collected
    private static readonly WndProc Proc = HandleMessage;
    private static ushort _class;
    private static uint _taskbarCreated;
    private static WindowsTray? _current;

    private readonly string _toolTip;
    private readonly Action _clicked;
    private IntPtr _window;
    private IntPtr _icon;
    private bool _menuOpen;

    /// <summary>The menu; built anew on every right click.</summary>
    public List<TrayEntry> Menu { get; set; } = [];

    public WindowsTray(string toolTip, Action clicked)
    {
        _toolTip = toolTip;
        _clicked = clicked;
        var module = GetModuleHandleW(null);
        if (_class == 0)
        {
            _taskbarCreated = RegisterWindowMessageW("TaskbarCreated");
            _class = RegisterClassW(new WndClass { Proc = Proc, Instance = module, ClassName = ClassName });
            if (_class == 0) throw new Win32Exception();
        }
        // a hidden top-level window: a message-only one gets no TaskbarCreated and cannot come to the foreground
        _window = CreateWindowExW(WsExToolWindow, ClassName, toolTip, WsPopup, 0, 0, 0, 0, 0, 0, module, 0);
        if (_window == 0) throw new Win32Exception();
        _current = this;
        AddIcon();
    }

    public void Dispose()
    {
        if (_window == 0) return;
        RemoveIcon();
        DestroyWindow(_window);
        _window = 0;
        if (_current == this) _current = null;
    }

    // ---------------------------------------------------------------- icon

    /// <summary>Fails while the taskbar is not there yet (start with the system); TaskbarCreated then adds the icon.</summary>
    private void AddIcon()
    {
        // the icon of the program file (ApplicationIcon), in the size of the taskbar
        var dpi = GetDpiForSystem();
        _icon = LoadImageW(GetModuleHandleW(null), IdiApplication, ImageIcon,
            GetSystemMetricsForDpi(SmCxSmIcon, dpi), GetSystemMetricsForDpi(SmCySmIcon, dpi), 0);
        var data = Data();
        data.Flags = NifMessage | NifIcon | NifTip | NifShowTip;
        data.CallbackMessage = WmTray;
        data.Icon = _icon;
        data.Tip = _toolTip;
        if (!Shell_NotifyIconW(NimAdd, ref data)) return;
        data.Version = NotifyIconVersion4;
        Shell_NotifyIconW(NimSetVersion, ref data);
    }

    private void RemoveIcon()
    {
        var data = Data();
        Shell_NotifyIconW(NimDelete, ref data);
        if (_icon != 0) DestroyIcon(_icon);
        _icon = 0;
    }

    private NotifyIconData Data() => new()
    {
        Size = Marshal.SizeOf<NotifyIconData>(), Window = _window, Id = 1, Tip = "", Info = "", InfoTitle = "",
    };

    // ---------------------------------------------------------------- messages

    private static IntPtr HandleMessage(IntPtr window, uint message, IntPtr wParam, IntPtr lParam)
    {
        if (_current is { } tray && tray._window == window)
        {
            if (message == WmTray)
            {
                switch ((uint)(lParam & 0xffff))
                {
                    case NinSelect or NinKeySelect:
                        Dispatcher.UIThread.Post(tray._clicked);
                        break;
                    case WmContextMenu:
                        // the position of the icon or the pointer, signed (screens left of or above the main one)
                        tray.ShowMenu((short)(wParam & 0xffff), (short)((wParam >> 16) & 0xffff));
                        break;
                }
                return 0;
            }
            if (message == _taskbarCreated)
            {
                // the explorer was restarted or the scaling changed
                tray.RemoveIcon();
                tray.AddIcon();
                return 0;
            }
            // only Dispose closes the window
            if (message == WmClose) return 0;
        }
        return DefWindowProcW(window, message, wParam, lParam);
    }

    // ---------------------------------------------------------------- menu

    private void ShowMenu(int x, int y)
    {
        if (_menuOpen) return;
        var actions = new List<Action>();
        var menu = Build(Menu, actions);
        _menuOpen = true;
        try
        {
            // without the foreground the menu would stay open after a click somewhere else
            SetForegroundWindow(_window);
            var align = GetSystemMetrics(SmMenuDropAlignment) != 0 ? TpmRightAlign : 0;
            var id = TrackPopupMenuEx(menu, TpmReturnCmd | TpmNoNotify | TpmRightButton | align, x, y, _window, 0);
            PostMessageW(_window, WmNull, 0, 0);
            // not in here: the action may remove this window (Exit)
            if (id > 0) Dispatcher.UIThread.Post(actions[id - 1]);
        }
        finally
        {
            _menuOpen = false;
            DestroyMenu(menu); // with its submenus
        }
    }

    /// <summary>The id of an entry is its position in <paramref name="actions"/> + 1 (0: nothing chosen).</summary>
    private static IntPtr Build(List<TrayEntry> entries, List<Action> actions)
    {
        var menu = CreatePopupMenu();
        foreach (var entry in entries)
        {
            // a single & would underline the next character
            var text = entry.Text.Replace("&", "&&");
            if (entry == TrayEntry.Separator) AppendMenuW(menu, MfSeparator, 0, null);
            else if (entry.Sub is { } sub) AppendMenuW(menu, MfPopup, Build(sub, actions), text);
            else if (entry.Run is { } run)
            {
                actions.Add(run);
                AppendMenuW(menu, 0, actions.Count, text);
            }
            else AppendMenuW(menu, MfGrayed, 0, text);
        }
        return menu;
    }

    // ---------------------------------------------------------------- Win32

    private const uint WmNull = 0x0000, WmClose = 0x0010, WmContextMenu = 0x007b, WmTray = 0x8001; // WM_APP + 1
    private const uint NinSelect = 0x0400, NinKeySelect = 0x0401;
    private const uint NimAdd = 0, NimDelete = 2, NimSetVersion = 4, NotifyIconVersion4 = 4;
    private const uint NifMessage = 0x01, NifIcon = 0x02, NifTip = 0x04, NifShowTip = 0x80;
    private const uint MfGrayed = 0x0001, MfPopup = 0x0010, MfSeparator = 0x0800;
    private const uint TpmRightButton = 0x0002, TpmRightAlign = 0x0008, TpmNoNotify = 0x0080, TpmReturnCmd = 0x0100;
    private const uint WsPopup = 0x80000000, WsExToolWindow = 0x00000080;
    private const int SmMenuDropAlignment = 40, SmCxSmIcon = 49, SmCySmIcon = 50;
    private const uint ImageIcon = 1;
    private const int IdiApplication = 32512; // also the id the compiler gives the ApplicationIcon

    private delegate IntPtr WndProc(IntPtr window, uint message, IntPtr wParam, IntPtr lParam);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private class WndClass
    {
        public uint Style;
        public WndProc? Proc;
        public int ClassExtra;
        public int WindowExtra;
        public IntPtr Instance;
        public IntPtr Icon;
        public IntPtr Cursor;
        public IntPtr Background;
        public string? MenuName;
        public string? ClassName;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct NotifyIconData
    {
        public int Size;
        public IntPtr Window;
        public uint Id;
        public uint Flags;
        public uint CallbackMessage;
        public IntPtr Icon;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Tip;
        public uint State;
        public uint StateMask;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string Info;
        public uint Version;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string InfoTitle;
        public uint InfoFlags;
        public Guid Guid;
        public IntPtr BalloonIcon;
    }

    [DllImport("kernel32", CharSet = CharSet.Unicode)]
    private static extern IntPtr GetModuleHandleW(string? name);

    [DllImport("shell32", CharSet = CharSet.Unicode)]
    private static extern bool Shell_NotifyIconW(uint message, ref NotifyIconData data);

    [DllImport("user32", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern ushort RegisterClassW([In] WndClass windowClass);

    [DllImport("user32", CharSet = CharSet.Unicode)]
    private static extern uint RegisterWindowMessageW(string name);

    [DllImport("user32", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr CreateWindowExW(uint exStyle, string className, string title, uint style, int x, int y,
        int width, int height, IntPtr parent, IntPtr menu, IntPtr instance, IntPtr param);

    [DllImport("user32")]
    private static extern bool DestroyWindow(IntPtr window);

    [DllImport("user32")]
    private static extern IntPtr DefWindowProcW(IntPtr window, uint message, IntPtr wParam, IntPtr lParam);

    [DllImport("user32")]
    private static extern bool PostMessageW(IntPtr window, uint message, IntPtr wParam, IntPtr lParam);

    [DllImport("user32")]
    private static extern bool SetForegroundWindow(IntPtr window);

    [DllImport("user32")]
    private static extern IntPtr LoadImageW(IntPtr instance, IntPtr name, uint type, int width, int height, uint flags);

    [DllImport("user32")]
    private static extern bool DestroyIcon(IntPtr icon);

    [DllImport("user32")]
    private static extern uint GetDpiForSystem();

    [DllImport("user32")]
    private static extern int GetSystemMetrics(int index);

    [DllImport("user32")]
    private static extern int GetSystemMetricsForDpi(int index, uint dpi);

    [DllImport("user32")]
    private static extern IntPtr CreatePopupMenu();

    [DllImport("user32")]
    private static extern bool DestroyMenu(IntPtr menu);

    [DllImport("user32", CharSet = CharSet.Unicode)]
    private static extern bool AppendMenuW(IntPtr menu, uint flags, IntPtr id, string? text);

    [DllImport("user32")]
    private static extern int TrackPopupMenuEx(IntPtr menu, uint flags, int x, int y, IntPtr window, IntPtr param);
}
