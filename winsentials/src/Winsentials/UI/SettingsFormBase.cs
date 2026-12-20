using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;
using Winsentials.Core;

namespace Winsentials.UI;

/// <summary>
/// Shared shell for a utility's settings window. Changes apply immediately (no OK/Cancel): each edit updates the
/// settings object and calls <see cref="UtilityManager.Commit"/>, which validates, applies and saves.
/// Derive, call the Add* helpers in order, then call <see cref="Finish"/>.
/// </summary>
internal abstract class SettingsFormBase : DarkForm
{
    private const int ContentWidth = 392;
    private readonly UtilityManager _manager;
    private readonly Utility _utility;
    private int _y = 16;

    protected SettingsFormBase(UtilityManager manager, Utility utility)
    {
        _manager = manager;
        _utility = utility;
        Text = utility.Name + " settings";
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.CenterParent;
    }

    protected void AddToggle(string text, bool initial, Action<bool> apply)
    {
        var toggle = new ToggleSwitch { Location = new Point(14, _y + 2) };
        toggle.SetCheckedSilently(initial);
        var label = new Label
        {
            Text = text,
            Location = new Point(62, _y),
            Size = new Size(ContentWidth - 48, 24),
            TextAlign = ContentAlignment.MiddleLeft,
            ForeColor = Theme.Text,
            Cursor = Cursors.Hand,
        };
        label.Click += (_, _) => toggle.Checked = !toggle.Checked;
        toggle.CheckedChanged += (_, _) =>
        {
            apply(toggle.Checked);
            _manager.Commit(_utility);
        };
        Controls.Add(toggle);
        Controls.Add(label);
        _y += 30;
    }

    protected void AddNote(string text, int height)
    {
        Controls.Add(new Label
        {
            Text = text,
            Location = new Point(14, _y),
            Size = new Size(ContentWidth, height),
            ForeColor = Theme.Muted,
            Font = Theme.Small,
        });
        _y += height + 6;
    }

    protected void AddExclusions(string caption, IEnumerable<string> items, Action<List<string>> apply)
    {
        Controls.Add(new Label
        {
            Text = caption,
            Location = new Point(14, _y + 4),
            Size = new Size(ContentWidth, 20),
            Font = Theme.Bold,
            ForeColor = Theme.Text,
        });
        _y += 28;

        var editor = new ExclusionListEditor(items) { Location = new Point(14, _y) };
        editor.ItemsChanged += (_, _) =>
        {
            apply(editor.Items);
            _manager.Commit(_utility);
        };
        Controls.Add(editor);
        _y += editor.Height + 12;
    }

    protected void Finish()
    {
        var close = new Button { Text = "Close", Size = new Size(80, 28), Location = new Point(14 + ContentWidth - 80, _y) };
        Theme.StyleButton(close);
        close.DialogResult = DialogResult.Cancel;
        Controls.Add(close);
        CancelButton = close;
        ClientSize = new Size(ContentWidth + 28, _y + 28 + 14);
    }
}
