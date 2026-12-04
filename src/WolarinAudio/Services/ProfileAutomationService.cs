using System.Diagnostics;
using System.Windows.Threading;

namespace WolarinAudio.Services;

public sealed record AudioStateSnapshot(
    string? OutputDeviceId,
    int? OutputVolumePercent,
    string? InputDeviceId,
    int? InputVolumePercent,
    bool? InputMuted);

/// <summary>
/// Watches running foreground games/apps and automatically switches to matching Wolarin Audio profiles,
/// smoothly restoring previous devices &amp; volumes when the app closes.
/// </summary>
public sealed class ProfileAutomationService : IDisposable
{
    private readonly DispatcherTimer _timer;
    private readonly Func<AudioStateSnapshot> _captureSnapshot;
    private readonly Action<AudioProfile> _activateProfile;
    private readonly Action<AudioStateSnapshot> _restoreSnapshot;

    private AppSettings _settings = new();
    private string? _activeAutoProfileId;
    private AudioStateSnapshot? _previousSnapshot;
    private bool _disposed;

    public ProfileAutomationService(
        Dispatcher dispatcher,
        Func<AudioStateSnapshot> captureSnapshot,
        Action<AudioProfile> activateProfile,
        Action<AudioStateSnapshot> restoreSnapshot)
    {
        _captureSnapshot = captureSnapshot;
        _activateProfile = activateProfile;
        _restoreSnapshot = restoreSnapshot;

        _timer = new DispatcherTimer(TimeSpan.FromMilliseconds(2500), DispatcherPriority.Background, (_, _) => Poll(), dispatcher);
        _timer.Stop();
    }

    public string? ActiveAutoProfileId => _activeAutoProfileId;

    public void ApplySettings(AppSettings settings)
    {
        _settings = settings;
        var hasWatchers = settings.AutoProfilesEnabled &&
                          settings.Profiles.Any(p => p.AutoActivateOnProcess && p.ParsedProcessNames().Count > 0);
        if (hasWatchers) _timer.Start();
        else _timer.Stop();
    }

    public void ClearAutoState()
    {
        _activeAutoProfileId = null;
        _previousSnapshot = null;
    }

    public static IReadOnlyList<string> GetRunningAppProcessNames()
    {
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var processes = Process.GetProcesses();
        try
        {
            foreach (var p in processes)
            {
                try
                {
                    if (p.MainWindowHandle != IntPtr.Zero && !string.IsNullOrWhiteSpace(p.ProcessName))
                        names.Add(p.ProcessName);
                }
                catch { }
                finally { p.Dispose(); }
            }
        }
        catch { }

        return names.OrderBy(x => x, StringComparer.OrdinalIgnoreCase).ToList();
    }

    private void Poll()
    {
        if (_disposed || !_settings.AutoProfilesEnabled) return;

        var rules = _settings.Profiles
            .Where(p => p.AutoActivateOnProcess && p.ParsedProcessNames().Count > 0)
            .ToList();
        if (rules.Count == 0) return;

        var running = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var processes = Process.GetProcesses();
        try
        {
            foreach (var p in processes)
            {
                try
                {
                    if (!string.IsNullOrWhiteSpace(p.ProcessName))
                        running.Add(p.ProcessName);
                }
                catch { }
                finally { p.Dispose(); }
            }
        }
        catch { return; }

        AudioProfile? matched = null;
        foreach (var profile in rules)
        {
            if (profile.ParsedProcessNames().Any(running.Contains))
            {
                matched = profile;
                break;
            }
        }

        if (matched is not null)
        {
            if (!string.Equals(_activeAutoProfileId, matched.Id, StringComparison.OrdinalIgnoreCase))
            {
                _previousSnapshot ??= _captureSnapshot();
                _activeAutoProfileId = matched.Id;
                _activateProfile(matched);
            }
        }
        else if (_activeAutoProfileId is not null)
        {
            var snap = _previousSnapshot;
            _activeAutoProfileId = null;
            _previousSnapshot = null;
            if (snap is not null)
                _restoreSnapshot(snap);
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _timer.Stop();
    }
}
