using Winsentials.Core;
using Winsentials.UI;

namespace Winsentials.Utilities;

internal sealed class Love4wallpaperSettingsForm : SettingsFormBase
{
    public Love4wallpaperSettingsForm(UtilityManager manager, Love4wallpaperUtility utility) : base(manager, utility)
    {
        Love4wallpaperSettings s = utility.Settings;

        AddToggle("Ignore fullscreen applications", s.IgnoreFullscreen, v => s.IgnoreFullscreen = v);
        AddToggle("Ignore windows that are already minimized", s.IgnoreMinimized, v => s.IgnoreMinimized = v);
        AddToggle("Ignore winsentials' own windows", s.IgnoreSelf, v => s.IgnoreSelf = v);
        AddExclusions("Excluded programs (never minimized)", s.Exclusions, list => s.Exclusions = list);
        AddNote("Windows blocks a normal process from minimizing administrator windows. Exclude those programs here, " +
                "or run winsentials as administrator. Windows without a minimize button are never touched.", 48);
        Finish();
    }
}
