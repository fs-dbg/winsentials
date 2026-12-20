using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using Winsentials.Core;
using System.ComponentModel;

namespace Winsentials.UI;

/// <summary>Flat on/off switch. Space or click toggles it.</summary>
internal sealed class ToggleSwitch : Control
{
    private bool _checked;

    public event EventHandler? CheckedChanged;

    public ToggleSwitch()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer
                 | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
        TabStop = true;
        Cursor = Cursors.Hand;
        Size = new Size(38, 20);
    }

	[DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public bool Checked
    {
        get => _checked;
        set
        {
            if (_checked == value) return;
            _checked = value;
            Invalidate();
            CheckedChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    /// <summary>Updates the visual state without raising <see cref="CheckedChanged"/> (used when syncing from settings).</summary>
    public void SetCheckedSilently(bool value)
    {
        if (_checked == value) return;
        _checked = value;
        Invalidate();
    }

    protected override void OnClick(EventArgs e)
    {
        base.OnClick(e);
        if (Enabled) Checked = !Checked;
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.KeyCode == Keys.Space && Enabled)
        {
            Checked = !Checked;
            e.Handled = true;
        }
    }

    protected override void OnEnabledChanged(EventArgs e) { base.OnEnabledChanged(e); Invalidate(); }
    protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
    protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }

    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics;
        g.Clear(Parent?.BackColor ?? Theme.Back);

        var track = new Rectangle(0, 0, Width - 1, Height - 1);
        bool on = _checked && Enabled;
        using (var fill = new SolidBrush(on ? Theme.Accent : Theme.Field)) g.FillRectangle(fill, track);
        using (var pen = new Pen(Focused ? Theme.Muted : (on ? Theme.Accent : Theme.Border))) g.DrawRectangle(pen, track);

        const int pad = 3;
        int size = track.Height - pad * 2 + 1;
        int x = _checked ? track.Width - pad - size + 1 : pad;
        var knob = new Rectangle(x, pad, size, size);
        using (var fill = new SolidBrush(Enabled ? Theme.Text : Theme.Muted)) g.FillRectangle(fill, knob);
    }
}

/// <summary>
/// Click it, press a combination. Backspace/Delete clears it, Esc cancels. Shortcuts are suspended while it has focus
/// so pressing the current combination reaches the box instead of running the utility.
/// </summary>
internal sealed class HotkeyBox : TextBox
{
    private HotkeyGesture? _gesture;

    /// <summary>Raised when the user chose a new shortcut, or null when they cleared it.</summary>
    public event Action<HotkeyGesture?>? GestureCommitted;
    public event EventHandler? CaptureStarted;
    public event EventHandler? CaptureEnded;

    public HotkeyBox()
    {
        ReadOnly = true;
        BorderStyle = BorderStyle.FixedSingle;
        BackColor = Theme.Field;
        Font = Theme.Normal;
        TextAlign = HorizontalAlignment.Center;
        ShortcutsEnabled = false;
        Cursor = Cursors.Hand;
        ShowCurrent();
    }

    /// <summary>The shortcut shown. Setting it never raises <see cref="GestureCommitted"/>.</summary>
	[DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public HotkeyGesture? Gesture
    {
        get => _gesture;
        set
        {
            _gesture = value;
            if (!Focused) ShowCurrent();
        }
    }

    private void ShowCurrent()
    {
        Text = _gesture?.ToString() ?? "Not set";
        ForeColor = _gesture is null ? Theme.Muted : Theme.Text;
        SelectionStart = 0;
        SelectionLength = 0;
    }

    protected override void OnEnter(EventArgs e)
    {
        base.OnEnter(e);
        Text = "Press shortcut...";
        ForeColor = Theme.Accent;
        SelectionLength = 0;
        CaptureStarted?.Invoke(this, EventArgs.Empty);
    }

    protected override void OnLeave(EventArgs e)
    {
        base.OnLeave(e);
        ShowCurrent();
        CaptureEnded?.Invoke(this, EventArgs.Empty);
    }

    protected override bool IsInputKey(Keys keyData) => (keyData & Keys.KeyCode) != Keys.Tab;

    protected override void OnKeyDown(KeyEventArgs e)
    {
        e.Handled = true;
        e.SuppressKeyPress = true;

        Keys key = e.KeyCode;
        if (key is Keys.ControlKey or Keys.ShiftKey or Keys.Menu or Keys.LWin or Keys.RWin) return; // wait for the main key

        if (e.Modifiers == Keys.None)
        {
            if (key is Keys.Back or Keys.Delete) { Commit(null); return; }
            if (key == Keys.Escape) { LeaveBox(); return; }
        }

        var modifiers = HotkeyModifiers.None;
        if (e.Control) modifiers |= HotkeyModifiers.Ctrl;
        if (e.Alt) modifiers |= HotkeyModifiers.Alt;
        if (e.Shift) modifiers |= HotkeyModifiers.Shift;

        var gesture = new HotkeyGesture(modifiers, (int)key); // Keys values are the Win32 virtual-key codes
        if (!gesture.IsValid)
        {
            Text = "Use Ctrl or Alt + a key";
            return;
        }
        Commit(gesture);
    }

    private void Commit(HotkeyGesture? gesture)
    {
        GestureCommitted?.Invoke(gesture);
        LeaveBox();
    }

    private void LeaveBox() => FindForm()?.SelectNextControl(this, true, true, true, true);

    protected override void Dispose(bool disposing)
    {
        // If the box dies while capturing, make sure shortcuts come back.
        if (disposing && Focused) CaptureEnded?.Invoke(this, EventArgs.Empty);
        base.Dispose(disposing);
    }
}

/// <summary>List of excluded executable names with add, browse and remove. Items are always normalised and sorted.</summary>
internal sealed class ExclusionListEditor : Panel
{
    private readonly ListBox _list;
    private readonly TextBox _entry;

    public event EventHandler? ItemsChanged;

    public ExclusionListEditor(IEnumerable<string> items)
    {
        Size = new Size(392, 150);

        _list = new ListBox
        {
            Location = new Point(0, 0),
            Size = new Size(392, 112),
            IntegralHeight = false,
            SelectionMode = SelectionMode.MultiExtended,
            BorderStyle = BorderStyle.FixedSingle,
            BackColor = Theme.Field,
            ForeColor = Theme.Text,
            Font = Theme.Normal,
        };
        Theme.UseDarkNativeTheme(_list);

        _entry = new TextBox
        {
            Location = new Point(0, 120),
            Size = new Size(176, 24),
            BorderStyle = BorderStyle.FixedSingle,
            BackColor = Theme.Field,
            ForeColor = Theme.Text,
            Font = Theme.Normal,
            PlaceholderText = "program.exe",
        };
        _entry.KeyDown += (_, e) =>
        {
            if (e.KeyCode != Keys.Enter) return;
            e.SuppressKeyPress = true;
            e.Handled = true;
            AddName(_entry.Text);
        };

        Button add = MakeButton("Add", 182, 56);
        add.Click += (_, _) => AddName(_entry.Text);
        Button browse = MakeButton("Browse...", 244, 76);
        browse.Click += (_, _) => Browse();
        Button remove = MakeButton("Remove", 326, 66);
        remove.Click += (_, _) => RemoveSelected();

        Controls.AddRange(new Control[] { _list, _entry, add, browse, remove });
        Fill(ExeNames.NormalizeList(items));
    }

    public List<string> Items => _list.Items.Cast<string>().ToList();

    private static Button MakeButton(string text, int x, int width)
    {
        var button = new Button { Text = text, Location = new Point(x, 119), Size = new Size(width, 26) };
        Theme.StyleButton(button);
        return button;
    }

    private void Fill(List<string> names)
    {
        _list.BeginUpdate();
        _list.Items.Clear();
        foreach (string name in names) _list.Items.Add(name);
        _list.EndUpdate();
    }

    private void AddName(string raw)
    {
        string name = ExeNames.Normalize(raw);
        _entry.Clear();
        if (name.Length == 0) return;

        List<string> names = Items;
        if (names.Contains(name)) return;
        names.Add(name);
        Fill(ExeNames.NormalizeList(names));
        ItemsChanged?.Invoke(this, EventArgs.Empty);
    }

    private void Browse()
    {
        using var dialog = new OpenFileDialog { Title = "Choose a program to exclude", Filter = "Programs (*.exe)|*.exe", CheckFileExists = true };
        if (dialog.ShowDialog(FindForm()) == DialogResult.OK) AddName(Path.GetFileName(dialog.FileName));
    }

    private void RemoveSelected()
    {
        if (_list.SelectedItems.Count == 0) return;
        var remove = new HashSet<string>(_list.SelectedItems.Cast<string>(), StringComparer.Ordinal);
        Fill(Items.Where(name => !remove.Contains(name)).ToList());
        ItemsChanged?.Invoke(this, EventArgs.Empty);
    }
}
