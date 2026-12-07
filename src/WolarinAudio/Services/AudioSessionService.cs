using System.Collections.Concurrent;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using NAudio.CoreAudioApi;
using NAudio.CoreAudioApi.Interfaces;

namespace WolarinAudio.Services;

/// <summary>
/// Per-application volume mixer via Windows Core Audio IAudioSessionManager2 (grouped cleanly by app).
/// Uses PID metadata caching and a coalesced background writer so slider dragging runs at 0 ms UI latency.
/// </summary>
public sealed class AudioSessionService : IDisposable
{
    private readonly MMDeviceEnumerator _enumerator = new();
    private readonly Dictionary<string, ImageSource?> _iconCache = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<int, CachedProcessInfo> _processCache = [];
    private readonly ConcurrentDictionary<string, float> _pendingVolumes = new(StringComparer.OrdinalIgnoreCase);
    private readonly object _lock = new();
    private int _volumePumpRunning;
    private bool _disposed;

    public IReadOnlyList<AppAudioSessionRow> GetActiveSessions()
    {
        var grouped = new Dictionary<string, SessionGroup>(StringComparer.OrdinalIgnoreCase);

        lock (_lock)
        {
            if (_disposed) return [];
            try
            {
                using var device = _enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
                var sessions = device.AudioSessionManager.Sessions;
                var seenPids = new HashSet<int>();

                for (var i = 0; i < sessions.Count; i++)
                {
                    var session = sessions[i];
                    if (session.State == AudioSessionState.AudioSessionStateExpired) continue;
                    if (session.IsSystemSoundsSession) continue;

                    var pid = (int)session.GetProcessID;
                    if (pid <= 0) continue;
                    seenPids.Add(pid);

                    var (appName, exePath) = ResolveProcessInfoCached(pid, session.DisplayName);
                    if (string.IsNullOrWhiteSpace(appName)) continue;

                    // Group multi-process browsers (Chrome, Edge, Discord) by exe path or process name into one clean slider
                    var key = !string.IsNullOrWhiteSpace(exePath) ? exePath : $"pid:{pid}";
                    var vol = Math.Clamp(session.SimpleAudioVolume.Volume, 0f, 1f);
                    var muted = session.SimpleAudioVolume.Mute;

                    if (!grouped.TryGetValue(key, out var g))
                    {
                        g = new SessionGroup(key, pid, appName, GetCachedIcon(exePath), (int)Math.Round(vol * 100f), muted, session.State == AudioSessionState.AudioSessionStateActive);
                        grouped[key] = g;
                    }
                    else if (session.State == AudioSessionState.AudioSessionStateActive)
                    {
                        g.IsPlaying = true;
                        g.VolumePercent = (int)Math.Round(vol * 100f);
                        g.IsMuted = muted;
                    }
                }

                // Prune exited PIDs from cache periodically
                if (_processCache.Count > 64)
                {
                    foreach (var stalePid in _processCache.Keys.Where(p => !seenPids.Contains(p)).ToList())
                        _processCache.Remove(stalePid);
                }
            }
            catch
            {
                return [];
            }
        }

        return grouped.Values
            .OrderByDescending(x => x.IsPlaying)
            .ThenBy(x => x.DisplayName, StringComparer.CurrentCultureIgnoreCase)
            .Select(x => new AppAudioSessionRow
            {
                SessionKey = x.Key,
                ProcessId = x.Pid,
                DisplayName = x.DisplayName,
                AppIcon = x.Icon,
                VolumePercent = x.VolumePercent,
                IsMuted = x.IsMuted
            })
            .ToList();
    }

    /// <summary>
    /// Non-blocking latest-value-wins volume update for buttery-smooth slider dragging on the UI thread.
    /// </summary>
    public void QueueSessionVolume(string sessionKey, float volume01)
    {
        if (_disposed || string.IsNullOrWhiteSpace(sessionKey)) return;
        _pendingVolumes[sessionKey] = Math.Clamp(volume01, 0f, 1f);
        if (Interlocked.CompareExchange(ref _volumePumpRunning, 1, 0) == 0)
            _ = Task.Run(DrainPendingVolumes);
    }

    private void DrainPendingVolumes()
    {
        try
        {
            while (!_disposed)
            {
                var batch = new List<KeyValuePair<string, float>>();
                foreach (var key in _pendingVolumes.Keys)
                {
                    if (_pendingVolumes.TryRemove(key, out var vol))
                        batch.Add(new KeyValuePair<string, float>(key, vol));
                }

                if (batch.Count == 0) break;

                ApplyVolumeBatch(batch);

                // Small coalesce yield so rapid 120Hz drags batch cleanly without flooding WASAPI
                if (!_pendingVolumes.IsEmpty)
                    Thread.Sleep(12);
            }
        }
        finally
        {
            Interlocked.Exchange(ref _volumePumpRunning, 0);
            if (!_disposed && !_pendingVolumes.IsEmpty &&
                Interlocked.CompareExchange(ref _volumePumpRunning, 1, 0) == 0)
            {
                _ = Task.Run(DrainPendingVolumes);
            }
        }
    }

    public void SetSessionVolume(string sessionKey, float volume01)
    {
        var clamped = Math.Clamp(volume01, 0f, 1f);
        ApplyVolumeBatch([new KeyValuePair<string, float>(sessionKey, clamped)]);
    }

    public bool ToggleSessionMute(string sessionKey)
    {
        bool? nextState = null;
        ModifyMatchingSessions(sessionKey, session =>
        {
            nextState ??= !session.SimpleAudioVolume.Mute;
            session.SimpleAudioVolume.Mute = nextState.Value;
        });
        return nextState ?? false;
    }

    private void ApplyVolumeBatch(List<KeyValuePair<string, float>> batch)
    {
        var targets = new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase);
        foreach (var kv in batch)
            targets[kv.Key] = kv.Value;

        lock (_lock)
        {
            if (_disposed) return;
            try
            {
                using var device = _enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
                var sessions = device.AudioSessionManager.Sessions;
                for (var i = 0; i < sessions.Count; i++)
                {
                    var session = sessions[i];
                    if (session.State == AudioSessionState.AudioSessionStateExpired || session.IsSystemSoundsSession) continue;

                    var pid = (int)session.GetProcessID;
                    if (pid <= 0) continue;

                    var (_, exePath) = ResolveProcessInfoCached(pid, session.DisplayName);
                    var key = !string.IsNullOrWhiteSpace(exePath) ? exePath : $"pid:{pid}";
                    if (targets.TryGetValue(key, out var vol))
                    {
                        session.SimpleAudioVolume.Volume = vol;
                        if (vol > 0f && session.SimpleAudioVolume.Mute)
                            session.SimpleAudioVolume.Mute = false;
                    }
                }
            }
            catch { }
        }
    }

    private void ModifyMatchingSessions(string sessionKey, Action<AudioSessionControl> action)
    {
        lock (_lock)
        {
            if (_disposed) return;
            try
            {
                using var device = _enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
                var sessions = device.AudioSessionManager.Sessions;
                for (var i = 0; i < sessions.Count; i++)
                {
                    var session = sessions[i];
                    if (session.State == AudioSessionState.AudioSessionStateExpired || session.IsSystemSoundsSession) continue;

                    var pid = (int)session.GetProcessID;
                    if (pid <= 0) continue;

                    var (_, exePath) = ResolveProcessInfoCached(pid, session.DisplayName);
                    var key = !string.IsNullOrWhiteSpace(exePath) ? exePath : $"pid:{pid}";
                    if (string.Equals(key, sessionKey, StringComparison.OrdinalIgnoreCase))
                    {
                        action(session);
                    }
                }
            }
            catch { }
        }
    }

    private (string DisplayName, string? ExePath) ResolveProcessInfoCached(int pid, string sessionDisplayName)
    {
        if (_processCache.TryGetValue(pid, out var cached))
        {
            var cachedName = cached.DisplayName;
            if (!string.IsNullOrWhiteSpace(sessionDisplayName) && !sessionDisplayName.StartsWith("@%"))
                cachedName = NormalizeDisplayName(sessionDisplayName);
            return (cachedName, cached.ExePath);
        }

        string? exePath = null;
        string name = "";
        try
        {
            using var proc = Process.GetProcessById(pid);
            name = proc.ProcessName;
            try
            {
                exePath = proc.MainModule?.FileName;
                var desc = proc.MainModule?.FileVersionInfo.FileDescription;
                if (!string.IsNullOrWhiteSpace(desc))
                    name = desc.Trim();
            }
            catch { }
        }
        catch { }

        if (!string.IsNullOrWhiteSpace(sessionDisplayName) && !sessionDisplayName.StartsWith("@%"))
            name = sessionDisplayName.Trim();

        name = NormalizeDisplayName(name);
        _processCache[pid] = new CachedProcessInfo(name, exePath);
        return (name, exePath);
    }

    private static string NormalizeDisplayName(string raw)
    {
        var name = raw.Trim();
        if (!string.IsNullOrWhiteSpace(name) && char.IsLower(name[0]))
            name = char.ToUpperInvariant(name[0]) + name[1..];
        return name;
    }

    private ImageSource? GetCachedIcon(string? exePath)
    {
        if (string.IsNullOrWhiteSpace(exePath) || !File.Exists(exePath)) return null;
        if (_iconCache.TryGetValue(exePath, out var cached)) return cached;

        ImageSource? source = null;
        try
        {
            using var icon = Icon.ExtractAssociatedIcon(exePath);
            if (icon is not null)
            {
                var bmp = Imaging.CreateBitmapSourceFromHIcon(
                    icon.Handle,
                    Int32Rect.Empty,
                    BitmapSizeOptions.FromWidthAndHeight(24, 24));
                bmp.Freeze();
                source = bmp;
            }
        }
        catch { }

        _iconCache[exePath] = source;
        return source;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _pendingVolumes.Clear();
        _enumerator.Dispose();
    }

    private sealed record CachedProcessInfo(string DisplayName, string? ExePath);

    private sealed class SessionGroup(string key, int pid, string displayName, ImageSource? icon, int volumePercent, bool isMuted, bool isPlaying)
    {
        public string Key { get; } = key;
        public int Pid { get; } = pid;
        public string DisplayName { get; } = displayName;
        public ImageSource? Icon { get; } = icon;
        public int VolumePercent { get; set; } = volumePercent;
        public bool IsMuted { get; set; } = isMuted;
        public bool IsPlaying { get; set; } = isPlaying;
    }
}
