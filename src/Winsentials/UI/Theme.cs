using System;
using System.Drawing;
using System.Drawing.Text;
using System.Windows.Forms;
using Winsentials.Native;

namespace Winsentials.UI;

/// <summary>Flat, dark, neutral palette and shared fonts. No gradients, no glow, square corners.</summary>
internal static class Theme
{
    public static readonly Color Back = Color.FromArgb(27, 27, 27);
    public static readonly Color Surface = Color.FromArgb(34, 34, 34);
    public static readonly Color Field = Color.FromArgb(45, 45, 45);
    public static readonly Color Border = Color.FromArgb(64, 64, 64);
    public static readonly Color Hover = Color.FromArgb(60, 60, 60);
    public static readonly Color Text = Color.FromArgb(232, 232, 232);
    public static readonly Color Muted = Color.FromArgb(150, 150, 150);
    public static readonly Color Accent = Color.FromArgb(76, 139, 200);
    public static readonly Color Error = Color.FromArgb(229, 107, 107);

    public static readonly Font Normal = new("Segoe UI", 9f);
    public static readonly Font Small = new("Segoe UI", 8.25f);
    public static readonly Font Bold = new("Segoe UI Semibold", 9.5f);
    public static readonly Font Title = new("Segoe UI Semibold", 13f);

    /// <summary>Icon font and glyph for the settings gear (Segoe Fluent Icons on Windows 11, MDL2 Assets on Windows 10).</summary>
    public static readonly Font IconFont;
    public static readonly string GearGlyph;

    static Theme()
    {
        string? name = null;
        using (var installed = new InstalledFontCollection())
        {
            foreach (FontFamily family in installed.Families)
            {
                if (family.Name == "Segoe Fluent Icons") { name = family.Name; break; }
                if (family.Name == "Segoe MDL2 Assets") name = family.Name;
            }
        }
        if (name is not null)
        {
            IconFont = new Font(name, 10f);
            GearGlyph = "\uE713";
        }
        else
        {
            IconFont = new Font("Segoe UI Symbol", 10f);
            GearGlyph = "\u2699";
        }
    }

    public static void StyleButton(Button button)
    {
        button.FlatStyle = FlatStyle.Flat;
        button.FlatAppearance.BorderSize = 1;
        button.FlatAppearance.BorderColor = Border;
        button.FlatAppearance.MouseOverBackColor = Hover;
        button.FlatAppearance.MouseDownBackColor = Border;
        button.UseVisualStyleBackColor = false;
        button.BackColor = Field;
        button.ForeColor = Text;
        button.Font = Normal;
    }

    /// <summary>Gives scrollbars and drop-downs of a native control their dark variant (Windows 10 1809+; harmless elsewhere).</summary>
    public static void UseDarkNativeTheme(Control control, string theme = "DarkMode_Explorer")
    {
        void Apply() => NativeMethods.SetWindowTheme(control.Handle, theme, null);
        if (control.IsHandleCreated) Apply();
        else control.HandleCreated += (_, _) => Apply();
    }
}

/// <summary>Base for every winsentials window: dark colours, dark title bar, DPI-aware scaling.</summary>
internal class DarkForm : Form
{
    public DarkForm()
    {
        AutoScaleDimensions = new SizeF(96F, 96F);
        AutoScaleMode = AutoScaleMode.Dpi;
        BackColor = Theme.Back;
        ForeColor = Theme.Text;
        Font = Theme.Normal;
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        int on = 1;
        NativeMethods.DwmSetWindowAttribute(Handle, NativeMethods.DWMWA_USE_IMMERSIVE_DARK_MODE, ref on, sizeof(int));
    }
}
