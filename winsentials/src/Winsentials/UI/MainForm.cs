using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;
using Winsentials.Core;

namespace Winsentials.UI;

/// <summary>One line per utility: name, description, master switch, shortcut, run button, settings gear.</summary>
internal sealed class UtilityRow : Panel
{
    public const int RowHeight = 64;

    private readonly Utility _utility;
    private readonly UtilityManager _manager;
    private readonly Label _status;
    private readonly ToggleSwitch _toggle;
    private readonly HotkeyBox? _hotkey;
    private readonly Button? _run;
    private string? _transientError;

    public UtilityRow(Utility utility, UtilityManager manager, ToolTip tips, Action<Utility> openSettings, int width)
    {
        _utility = utility;
        _manager = manager;
        Size = new Size(width, RowHeight);
        DoubleBuffered = true;
        BackColor = Theme.Back;

        Controls.Add(new Label { Text = utility.Name, Font = Theme.Bold, ForeColor = Theme.Text, Location = new Point(14, 9), Size = new Size(320, 20), AutoEllipsis = true });
        Controls.Add(new Label { Text = utility.Description, Font = Theme.Small, ForeColor = Theme.Muted, Location = new Point(14, 29), Size = new Size(320, 16), AutoEllipsis = true });
        _status = new Label { Font = Theme.Small, ForeColor = Theme.Error, Location = new Point(14, 45), Size = new Size(320, 15), AutoEllipsis = true };
        Controls.Add(_status);

        _toggle = new ToggleSwitch { Location = new Point(344, 22) };
        _toggle.CheckedChanged += (_, _) =>
        {
            _transientError = null;
            _manager.SetEnabled(_utility, _toggle.Checked);
        };
        tips.SetToolTip(_toggle, "Enable or disable this utility");
        Controls.Add(_toggle);

        if (utility.SupportsHotkey)
        {
            _hotkey = new HotkeyBox { Location = new Point(394, 20), Size = new Size(130, 24) };
            _hotkey.CaptureStarted += (_, _) => _manager.SuspendHotkeys();
            _hotkey.CaptureEnded += (_, _) => _manager.ResumeHotkeys();
            _hotkey.GestureCommitted += OnHotkeyCommitted;
            tips.SetToolTip(_hotkey, "Click, then press a shortcut. Backspace clears it.");
            Controls.Add(_hotkey);
        }

        if (utility.SupportsManualTrigger)
        {
            _run = new Button { Text = "Run", Location = new Point(532, 18), Size = new Size(56, 28) };
            Theme.StyleButton(_run);
            _run.Click += (_, _) =>
            {
                _transientError = null;
                _manager.Trigger(_utility, TriggerSource.Manual);
            };
            tips.SetToolTip(_run, "Run now");
            Controls.Add(_run);
        }

        var gear = new Button { Text = Theme.GearGlyph, Font = Theme.IconFont, Location = new Point(594, 18), Size = new Size(32, 28) };
        Theme.StyleButton(gear);
        gear.Font = Theme.IconFont;
        gear.Click += (_, _) => openSettings(_utility);
        tips.SetToolTip(gear, "Settings");
        Controls.Add(gear);

        RefreshState();
    }

    public Utility Utility => _utility;

    public void RefreshState()
    {
        UtilitySettings s = _utility.SettingsBase;
        _toggle.SetCheckedSilently(s.Enabled);
        if (_hotkey is not null) _hotkey.Gesture = HotkeyGesture.TryParse(s.Hotkey, out HotkeyGesture g) ? g : null;
        if (_run is not null) _run.Enabled = _utility.IsRunning;

        string? message = _transientError;
        if (message is null && s.Enabled && !_utility.IsRunning) message = "Not running: " + (_utility.Error ?? "unknown error");
        message ??= _utility.HotkeyError;
        _status.Text = message ?? string.Empty;
    }

    private void OnHotkeyCommitted(HotkeyGesture? gesture)
    {
        _transientError = null;
        HotkeyResult result = _manager.SetHotkey(_utility, gesture);
        if (!result.Success) _transientError = result.Error;
        RefreshState();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        using var pen = new Pen(Theme.Border);
        e.Graphics.DrawLine(pen, 0, Height - 1, Width, Height - 1);
    }
}

internal sealed class MainForm : DarkForm
{
    private const int FormWidth = 640;
    private const int HeaderHeight = 48;
    private const int FooterHeight = 44;
    private const int MaxVisibleRows = 6;

    private readonly UtilityManager _manager;
    private readonly List<UtilityRow> _rows = new();
    private readonly Dictionary<Utility, Form> _settingsForms = new();
    private readonly ToolTip _tips = new();
    private readonly ToggleSwitch _startup;
    private readonly Label _startupNote;
    private bool _suppressStartup;

    public MainForm(UtilityManager manager, Icon icon)
    {
        _manager = manager;
        Text = AppInfo.Name;
        Icon = icon;
        FormBorderStyle = FormBorderStyle.FixedSingle;
        MaximizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;

        int rowCount = manager.Utilities.Count;
        int bodyHeight = Math.Max(1, Math.Min(rowCount, MaxVisibleRows)) * UtilityRow.RowHeight;
        ClientSize = new Size(FormWidth, HeaderHeight + bodyHeight + FooterHeight);

        // header
        Controls.Add(new Label { Text = AppInfo.Name, Font = Theme.Title, ForeColor = Theme.Text, AutoSize = true, Location = new Point(12, 10) });
        Controls.Add(new Label { Text = "v" + AppInfo.Version, Font = Theme.Small, ForeColor = Theme.Muted, AutoSize = true, Location = new Point(130, 18) });
        Controls.Add(Separator(HeaderHeight - 1));

        // utility rows
        var body = new Panel
        {
            Location = new Point(0, HeaderHeight),
            Size = new Size(FormWidth, bodyHeight),
            AutoScroll = true,
            BackColor = Theme.Back,
        };
        int rowWidth = rowCount > MaxVisibleRows ? FormWidth - 20 : FormWidth;
        for (int i = 0; i < rowCount; i++)
        {
            var row = new UtilityRow(manager.Utilities[i], manager, _tips, OpenSettings, rowWidth) { Location = new Point(0, i * UtilityRow.RowHeight) };
            _rows.Add(row);
            body.Controls.Add(row);
        }
        Controls.Add(body);

        // footer: launch with Windows
        int footerTop = HeaderHeight + bodyHeight;
        Controls.Add(Separator(footerTop));
        _startup = new ToggleSwitch { Location = new Point(14, footerTop + 12) };
        Controls.Add(_startup);
        Controls.Add(new Label { Text = "Launch with Windows", ForeColor = Theme.Text, Location = new Point(62, footerTop + 10), Size = new Size(160, 24), TextAlign = ContentAlignment.MiddleLeft });
        _startupNote = new Label { Font = Theme.Small, ForeColor = Theme.Error, Location = new Point(230, footerTop + 10), Size = new Size(396, 24), TextAlign = ContentAlignment.MiddleLeft, AutoEllipsis = true };
        Controls.Add(_startupNote);
        SyncStartup();
        _startup.CheckedChanged += OnStartupChanged;

        _manager.StateChanged += OnStateChanged;
    }

    private static Panel Separator(int y) => new() { Location = new Point(0, y), Size = new Size(FormWidth, 1), BackColor = Theme.Border };

    private void OnStateChanged(Utility utility)
    {
        foreach (UtilityRow row in _rows)
        {
            if (row.Utility == utility) row.RefreshState();
        }
    }

    private void SyncStartup()
    {
        StartupState state = StartupRegistration.GetState();
        _suppressStartup = true;
        _startup.SetCheckedSilently(state == StartupState.On);
        _suppressStartup = false;
        _startupNote.Text = state == StartupState.Stale ? "The registered startup path is out of date. Switch on to repair it." : string.Empty;
    }

    private void OnStartupChanged(object? sender, EventArgs e)
    {
        if (_suppressStartup) return;
        try
        {
            StartupRegistration.Set(_startup.Checked);
        }
        catch (Exception ex)
        {
            Log.Error("Could not update the startup registration", ex);
            MessageBox.Show(this, $"Couldn't update the startup entry:\n{ex.Message}", AppInfo.Name, MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
        SyncStartup();
    }

    private void OpenSettings(Utility utility)
    {
        if (_settingsForms.TryGetValue(utility, out Form? existing) && !existing.IsDisposed)
        {
            existing.Activate();
            return;
        }
        Form form = utility.CreateSettingsForm(_manager);
        form.FormClosed += (_, _) => _settingsForms.Remove(utility);
        _settingsForms[utility] = form;
        form.Show(this);
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        _manager.StateChanged -= OnStateChanged;
        _manager.ResumeHotkeys(); // in case the window closed while a shortcut box was capturing
        _tips.Dispose();
        base.OnFormClosed(e);
    }
}
