using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Windows.Forms;
using Winsentials.Core;
using Winsentials.Native;

namespace Winsentials.UI;

/// <summary>
/// Hidden top-level window that receives WM_HOTKEY and the "show yourself" broadcast sent by a second instance.
/// It must be a normal (not message-only) window, because message-only windows don't receive broadcasts.
/// </summary>
internal sealed class HostWindow : NativeWindow
{
    public static readonly uint ShowMessage = NativeMethods.RegisterWindowMessageW("winsentials.ShowMainWindow");

    public event Action<int>? HotkeyPressed;
    public event Action? ShowRequested;

    public HostWindow()
    {
        CreateHandle(new CreateParams
        {
            Caption = "winsentials host",
            Style = unchecked((int)0x80000000), // WS_POPUP, never made visible
            ExStyle = NativeMethods.WS_EX_TOOLWINDOW,
        });
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == NativeMethods.WM_HOTKEY)
        {
            HotkeyPressed?.Invoke((int)m.WParam);
            return;
        }
        if ((uint)m.Msg == ShowMessage)
        {
            ShowRequested?.Invoke();
            return;
        }
        base.WndProc(ref m);
    }
}

/// <summary>
/// The application: owns the tray icon, the hidden host window, the hotkey and utility managers, and the
/// (lazily created) main window. Closing the main window destroys it, so an idle tray-only winsentials holds no
/// window controls at all.
/// </summary>
internal sealed class TrayApp : ApplicationContext
{
    private readonly AppSettings _settings;
    private readonly HostWindow _host;
    private readonly HotkeyManager _hotkeys;
    private readonly UtilityManager _manager;
    private readonly Icon _icon;
    private readonly NotifyIcon _tray;
    private readonly List<(Utility Utility, ToolStripMenuItem Item)> _utilityItems = new();
    private MainForm? _main;
    private bool _exiting;
    private bool _disposed;

    public TrayApp(bool startMinimized)
    {
        _settings = SettingsStore.Load(SettingsStore.AppSettingsFile, AppJson.Instance.AppSettings);

        _host = new HostWindow();
        _hotkeys = new HotkeyManager(_host.Handle);
        _manager = new UtilityManager(_hotkeys);
        _host.HotkeyPressed += _hotkeys.HandleHotkey;
        _host.ShowRequested += ShowMainWindow;

        _icon = LoadIcon();
        _tray = new NotifyIcon { Icon = _icon, Text = AppInfo.Name };
        Notifier.Handler = ShowBalloon;

        _manager.Initialize();
        _tray.ContextMenuStrip = BuildMenu();
        _tray.MouseClick += (_, e) =>
        {
            if (e.Button == MouseButtons.Left) ShowMainWindow();
        };
        _tray.Visible = true;

        if (!startMinimized) ShowMainWindow();
    }

    private static Icon LoadIcon()
    {
        try
        {
            string? path = Environment.ProcessPath;
            Icon? icon = path is null ? null : Icon.ExtractAssociatedIcon(path);
            if (icon is not null) return icon;
        }
        catch (Exception ex)
        {
            Log.Warn("Could not load the application icon", ex);
        }
        return (Icon)SystemIcons.Application.Clone();
    }

    // ------------------------------------------------------------------ tray menu

    private ContextMenuStrip BuildMenu()
    {
        var menu = new ContextMenuStrip
        {
            Renderer = new ToolStripProfessionalRenderer(new DarkColors()) { RoundedEdges = false },
            BackColor = Theme.Surface,
            ForeColor = Theme.Text,
            Font = Theme.Normal,
            ShowImageMargin = true,
        };

        var open = new ToolStripMenuItem("Open " + AppInfo.Name) { Font = Theme.Bold };
        open.Click += (_, _) => ShowMainWindow();
        menu.Items.Add(open);
        menu.Items.Add(new ToolStripSeparator());

        foreach (Utility utility in _manager.Utilities)
        {
            Utility u = utility;
            var item = new ToolStripMenuItem(u.TrayText) { ForeColor = Theme.Text };
            if (u.SupportsManualTrigger)
                item.Click += (_, _) => _manager.Trigger(u, TriggerSource.Manual);
            else
                item.Click += (_, _) => _manager.SetEnabled(u, !u.SettingsBase.Enabled);
            menu.Items.Add(item);
            _utilityItems.Add((u, item));
        }
        if (_utilityItems.Count > 0) menu.Items.Add(new ToolStripSeparator());

        var exit = new ToolStripMenuItem("Exit");
        exit.Click += (_, _) => ExitApplication();
        menu.Items.Add(exit);

        // Refresh state when the menu opens instead of on every change.
        menu.Opening += (_, _) =>
        {
            foreach ((Utility u, ToolStripMenuItem item) in _utilityItems)
            {
                if (u.SupportsManualTrigger)
                    item.Enabled = u.IsRunning;
                else
                    item.Checked = u.SettingsBase.Enabled;

                item.ShortcutKeyDisplayString = u.SupportsHotkey && u.SettingsBase.Hotkey is { } text ? text : null;
            }
        };
        return menu;
    }

    private sealed class DarkColors : ProfessionalColorTable
    {
        public override Color ToolStripDropDownBackground => Theme.Surface;
        public override Color ImageMarginGradientBegin => Theme.Surface;
        public override Color ImageMarginGradientMiddle => Theme.Surface;
        public override Color ImageMarginGradientEnd => Theme.Surface;
        public override Color MenuBorder => Theme.Border;
        public override Color MenuItemBorder => Theme.Border;
        public override Color MenuItemSelected => Theme.Hover;
        public override Color MenuItemSelectedGradientBegin => Theme.Hover;
        public override Color MenuItemSelectedGradientEnd => Theme.Hover;
        public override Color SeparatorDark => Theme.Border;
        public override Color SeparatorLight => Theme.Border;
        public override Color CheckBackground => Theme.Accent;
        public override Color CheckSelectedBackground => Theme.Accent;
        public override Color CheckPressedBackground => Theme.Accent;
    }

    // ------------------------------------------------------------------ main window

    private void ShowMainWindow()
    {
        if (_exiting) return;
        if (_main is { IsDisposed: false } existing)
        {
            if (existing.WindowState == FormWindowState.Minimized) existing.WindowState = FormWindowState.Normal;
            existing.Show();
            existing.Activate();
            return;
        }

        var form = new MainForm(_manager, _icon);
        form.FormClosed += OnMainClosed;
        _main = form;
        form.Show();
    }

    private void OnMainClosed(object? sender, FormClosedEventArgs e)
    {
        _main = null;
        if (_exiting || e.CloseReason != CloseReason.UserClosing || _settings.TrayHintShown) return;

        _settings.TrayHintShown = true;
        SettingsStore.Save(SettingsStore.AppSettingsFile, _settings, AppJson.Instance.AppSettings);
        ShowBalloon(AppInfo.Name, "Still running in the system tray. Right-click the icon to exit.", false);
    }

    private void ShowBalloon(string title, string text, bool warning)
    {
        _tray.ShowBalloonTip(4000, title, text, warning ? ToolTipIcon.Warning : ToolTipIcon.Info);
    }

    private void ExitApplication()
    {
        _exiting = true;
        ExitThread();
    }

    // ------------------------------------------------------------------ shutdown

    protected override void Dispose(bool disposing)
    {
        if (disposing && !_disposed)
        {
            _disposed = true;
            _exiting = true;
            Notifier.Handler = null;
            try { _main?.Close(); } catch (Exception ex) { Log.Warn("Closing the main window failed", ex); }
            _manager.Dispose(); // stops utilities (unhooks, timers) and unregisters every shortcut
            _tray.Visible = false;
            _tray.ContextMenuStrip?.Dispose();
            _tray.Dispose();
            _icon.Dispose();
            _host.DestroyHandle();
            Log.Info("winsentials exited cleanly");
        }
        base.Dispose(disposing);
    }
}
