using System;
using System.Collections.Generic;
using System.Reflection;

namespace Winsentials.Core;

/// <summary>
/// Discovers utilities, owns their lifecycle and keeps settings, shortcuts and running state consistent.
/// Every call into a utility is guarded so one misbehaving utility can't take the application down.
/// All members must be used from the UI thread.
/// </summary>
internal sealed class UtilityManager : IDisposable
{
    private readonly HotkeyManager _hotkeys;
    private readonly List<Utility> _utilities = new();
    private bool _disposed;

    public UtilityManager(HotkeyManager hotkeys) => _hotkeys = hotkeys;

    public IReadOnlyList<Utility> Utilities => _utilities;

    /// <summary>Raised after a utility's enabled/running/shortcut/settings state changed.</summary>
    public event Action<Utility>? StateChanged;

    /// <summary>Finds every concrete Utility in this assembly, loads its settings and starts the enabled ones.</summary>
    public void Initialize()
    {
        foreach (Type type in typeof(Utility).Assembly.GetTypes())
        {
            if (type.IsAbstract || !type.IsSubclassOf(typeof(Utility)) || type.GetConstructor(Type.EmptyTypes) is null) continue;
            try
            {
                var utility = (Utility)Activator.CreateInstance(type)!;
                utility.LoadSettings();
                _utilities.Add(utility);
            }
            catch (Exception ex)
            {
                Log.Error($"Could not load utility {type.Name}", ex);
            }
        }
        _utilities.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase));

        foreach (Utility utility in _utilities)
        {
            if (!utility.SettingsBase.Enabled) continue;
            Start(utility);
            ApplyHotkey(utility);
        }
        Log.Info($"Loaded {_utilities.Count} utilities: {string.Join(", ", _utilities.ConvertAll(u => u.Id))}");
    }

    public void SetEnabled(Utility utility, bool enabled)
    {
        utility.SettingsBase.Enabled = enabled;
        if (enabled)
        {
            Start(utility);
            ApplyHotkey(utility);
        }
        else
        {
            Stop(utility);
            _hotkeys.Unregister(utility.Id);
            utility.HotkeyError = null;
        }
        Persist(utility);
        StateChanged?.Invoke(utility);
    }

    /// <summary>Changes the shortcut. On failure nothing changes and the error explains why.</summary>
    public HotkeyResult SetHotkey(Utility utility, HotkeyGesture? gesture)
    {
        if (!utility.SupportsHotkey) return HotkeyResult.Fail($"{utility.Name} has no shortcut.");

        if (gesture is null)
        {
            _hotkeys.Unregister(utility.Id);
            utility.SettingsBase.Hotkey = null;
        }
        else
        {
            HotkeyGesture g = gesture.Value;
            HotkeyResult result = utility.SettingsBase.Enabled
                ? _hotkeys.Register(utility.Id, utility.Name, g, () => Trigger(utility, TriggerSource.Hotkey))
                : _hotkeys.Probe(utility.Id, g);
            if (!result.Success) return result;
            utility.SettingsBase.Hotkey = g.ToString();
        }

        utility.HotkeyError = null;
        Persist(utility);
        StateChanged?.Invoke(utility);
        return HotkeyResult.Ok;
    }

    public void Trigger(Utility utility, TriggerSource source)
    {
        if (!utility.IsRunning) return;
        try
        {
            utility.Trigger(source);
        }
        catch (Exception ex)
        {
            Log.Error($"{utility.Name} failed while running", ex);
            Notifier.Show(utility.Name, $"Something went wrong: {ex.Message}", warning: true);
        }
    }

    /// <summary>Call after editing a utility's settings object: validates, applies and saves.</summary>
    public void Commit(Utility utility)
    {
        utility.SettingsBase.Validate();
        if (utility.IsRunning)
        {
            try
            {
                utility.OnSettingsChanged();
            }
            catch (Exception ex)
            {
                Log.Error($"{utility.Name} failed to apply new settings", ex);
            }
        }
        Persist(utility);
        StateChanged?.Invoke(utility);
    }

    public void SuspendHotkeys() => _hotkeys.Suspend();
    public void ResumeHotkeys() => _hotkeys.Resume();

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        foreach (Utility utility in _utilities) Stop(utility);
        _hotkeys.Dispose();
    }

    private void Start(Utility utility)
    {
        if (utility.IsRunning) return;
        try
        {
            utility.OnStart();
            utility.IsRunning = true;
            utility.Error = null;
            Log.Info($"{utility.Name} started");
        }
        catch (Exception ex)
        {
            Log.Error($"{utility.Name} failed to start", ex);
            utility.Error = ex.Message;
            utility.IsRunning = false;
            Stop(utility); // release anything half-acquired
            Notifier.Show(utility.Name, $"Couldn't start: {ex.Message}", warning: true);
        }
    }

    private void Stop(Utility utility)
    {
        bool wasRunning = utility.IsRunning;
        utility.IsRunning = false;
        try
        {
            utility.OnStop();
            if (wasRunning) Log.Info($"{utility.Name} stopped");
        }
        catch (Exception ex)
        {
            Log.Error($"{utility.Name} failed to stop cleanly", ex);
        }
    }

    private void ApplyHotkey(Utility utility)
    {
        _hotkeys.Unregister(utility.Id);
        utility.HotkeyError = null;

        string? text = utility.SettingsBase.Hotkey;
        if (!utility.SupportsHotkey || text is null || !HotkeyGesture.TryParse(text, out HotkeyGesture gesture)) return;

        HotkeyResult result = _hotkeys.Register(utility.Id, utility.Name, gesture, () => Trigger(utility, TriggerSource.Hotkey));
        if (!result.Success)
        {
            utility.HotkeyError = result.Error;
            Log.Warn($"{utility.Name}: {result.Error}");
        }
    }

    private void Persist(Utility utility)
    {
        if (!utility.SaveSettings())
            Notifier.Show(utility.Name, "Couldn't save settings. See the log file for details.", warning: true);
    }
}
