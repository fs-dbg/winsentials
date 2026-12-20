using System;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using System.Windows.Forms;

namespace Winsentials.Core;

internal enum TriggerSource
{
    /// <summary>The utility's global shortcut was pressed.</summary>
    Hotkey,

    /// <summary>The Run button in the window or the tray menu.</summary>
    Manual,
}

/// <summary>Settings every utility has. Utilities derive from this and add their own properties.</summary>
internal abstract class UtilitySettings
{
    [JsonPropertyOrder(-3)]
    public int SchemaVersion { get; set; } = 1;

    /// <summary>Master switch. A disabled utility holds no hooks, timers or shortcuts.</summary>
    [JsonPropertyOrder(-2)]
    public bool Enabled { get; set; }

    /// <summary>Global shortcut in text form ("Ctrl+Alt+C"), or null for none.</summary>
    [JsonPropertyOrder(-1)]
    public string? Hotkey { get; set; }

    /// <summary>Called after loading and after every edit: clamp or repair values here.</summary>
    public virtual void Validate()
    {
        if (Hotkey is not null && !HotkeyGesture.TryParse(Hotkey, out _))
        {
            Log.Warn($"Ignoring invalid shortcut \"{Hotkey}\" in settings");
            Hotkey = null;
        }
    }
}

/// <summary>
/// A self-contained feature. Add a new one by deriving from <see cref="Utility{TSettings}"/>; it is discovered
/// automatically and gets a row in the window, a tray entry, a shortcut and a settings file for free.
/// </summary>
internal abstract class Utility
{
    /// <summary>Stable lower-case id, used as the settings file name. Never change it after release.</summary>
    public abstract string Id { get; }
    public abstract string Name { get; }
    public abstract string Description { get; }

    /// <summary>Tray menu text: the action for run-style utilities, or the toggle label for background ones.</summary>
    public virtual string TrayText => Name;

    /// <summary>False for continuous background utilities that have nothing to "run".</summary>
    public virtual bool SupportsManualTrigger => true;

    /// <summary>False when a global shortcut makes no sense for this utility.</summary>
    public virtual bool SupportsHotkey => true;

    public abstract UtilitySettings SettingsBase { get; }

    /// <summary>True while the utility is started (enabled and OnStart succeeded).</summary>
    public bool IsRunning { get; internal set; }

    /// <summary>Why the utility failed to start, if it did.</summary>
    public string? Error { get; internal set; }

    /// <summary>Why the shortcut is not active (conflict), if it isn't.</summary>
    public string? HotkeyError { get; internal set; }

    /// <summary>Acquire hooks, timers and other resources. Only called while enabled.</summary>
    public virtual void OnStart() { }

    /// <summary>Release everything acquired in <see cref="OnStart"/>. Must be safe to call repeatedly.</summary>
    public virtual void OnStop() { }

    /// <summary>The settings were edited while the utility is running.</summary>
    public virtual void OnSettingsChanged() { }

    /// <summary>Run the utility's action once.</summary>
    public virtual void Trigger(TriggerSource source) { }

    /// <summary>Creates the window opened by the gear button.</summary>
    public abstract Form CreateSettingsForm(UtilityManager manager);

    internal abstract void LoadSettings();
    internal abstract bool SaveSettings();
}

/// <summary>Strongly typed settings plumbing. Each utility supplies its source-generated JSON type info.</summary>
internal abstract class Utility<TSettings> : Utility where TSettings : UtilitySettings, new()
{
    protected abstract JsonTypeInfo<TSettings> JsonInfo { get; }

    public TSettings Settings { get; private set; } = new();

    public sealed override UtilitySettings SettingsBase => Settings;

    internal sealed override void LoadSettings()
    {
        Settings = SettingsStore.Load(SettingsStore.UtilityFile(Id), JsonInfo);
        Settings.Validate();
    }

    internal sealed override bool SaveSettings() =>
        SettingsStore.Save(SettingsStore.UtilityFile(Id), Settings, JsonInfo);
}
