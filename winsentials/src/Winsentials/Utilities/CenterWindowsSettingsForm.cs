using Winsentials.Core;
using Winsentials.UI;

namespace Winsentials.Utilities;

internal sealed class CenterWindowsSettingsForm : SettingsFormBase
{
    public CenterWindowsSettingsForm(UtilityManager manager, CenterWindowsUtility utility) : base(manager, utility)
    {
        CenterWindowsSettings s = utility.Settings;

        AddToggle("Ignore fullscreen applications", s.IgnoreFullscreen, v => s.IgnoreFullscreen = v);
        AddToggle("Restore maximized windows, then center them", s.RestoreMaximized, v => s.RestoreMaximized = v);
        AddNote("Maximized windows are left alone unless the option above is on. Minimized windows are never touched.", 32);
        AddExclusions("Excluded programs (never moved)", s.Exclusions, list => s.Exclusions = list);
        AddNote("Matched by executable name. Useful for apps that manage their own window position.", 32);
        Finish();
    }
}
