using NAudio.CoreAudioApi;

namespace WolarinAudio.Services;

/// <summary>
/// Event-driven Output Max Volume Cap (hearing protection) &amp; Microphone Volume Lock (Mic Lock).
/// Zero polling overhead: subscribes directly to Core Audio AudioEndpointVolume.OnVolumeNotification.
/// </summary>
public sealed class VolumeGuardService : IDisposable
{
    private readonly MMDeviceEnumerator _enumerator = new();
    private readonly object _lock = new();
    private readonly List<WatchedEndpoint> _watched = [];
    private bool _disposed;

    public void ApplySettings(AppSettings settings)
    {
        lock (_lock)
        {
            ClearLocked();
            if (_disposed) return;

            foreach (var pref in settings.OutputDevices)
            {
                if (pref.MaxVolumePercent is int maxPct && maxPct is > 0 and < 100)
                    WatchEndpointLocked(pref.Id, maxPct / 100f, isExactLock: false);
            }

            foreach (var pref in settings.InputDevices)
            {
                if (pref.LockedVolumePercent is int lockPct && lockPct is > 0 and <= 100)
                    WatchEndpointLocked(pref.Id, lockPct / 100f, isExactLock: true);
            }
        }
    }

    private void WatchEndpointLocked(string deviceId, float targetScalar, bool isExactLock)
    {
        try
        {
            var device = _enumerator.GetDevice(deviceId);
            if (device.State != DeviceState.Active)
            {
                device.Dispose();
                return;
            }

            var watcher = new WatchedEndpoint(device, targetScalar, isExactLock);
            watcher.EnforceNow();
            _watched.Add(watcher);
        }
        catch
        {
            // Ignore offline / unavailable endpoints; re-applied automatically when devices change.
        }
    }

    private void ClearLocked()
    {
        foreach (var w in _watched) w.Dispose();
        _watched.Clear();
    }

    public void Dispose()
    {
        lock (_lock)
        {
            if (_disposed) return;
            _disposed = true;
            ClearLocked();
        }
        _enumerator.Dispose();
    }

    private sealed class WatchedEndpoint : IDisposable
    {
        private readonly MMDevice _device;
        private readonly AudioEndpointVolume _volume;
        private readonly float _targetScalar;
        private readonly bool _isExactLock;
        private readonly object _disposeLock = new();
        private volatile bool _disposed;
        private int _enforcing;

        public WatchedEndpoint(MMDevice device, float targetScalar, bool isExactLock)
        {
            _device = device;
            _volume = device.AudioEndpointVolume;
            _targetScalar = Math.Clamp(targetScalar, 0.01f, 1.0f);
            _isExactLock = isExactLock;
            _volume.OnVolumeNotification += OnVolumeChanged;
        }

        public void EnforceNow()
        {
            try { ScheduleEnforce(_volume.MasterVolumeLevelScalar); } catch { }
        }

        // Never call SetMasterVolumeLevelScalar synchronously inside AUDIOSES OnVolumeNotification callback.
        private void OnVolumeChanged(AudioVolumeNotificationData data) => ScheduleEnforce(data.MasterVolume);

        private void ScheduleEnforce(float current)
        {
            if (_disposed) return;
            var needsFix = _isExactLock
                ? Math.Abs(current - _targetScalar) > 0.015f
                : current > _targetScalar + 0.008f;

            if (!needsFix) return;
            if (Interlocked.Exchange(ref _enforcing, 1) == 1) return;

            ThreadPool.QueueUserWorkItem(_ =>
            {
                try
                {
                    lock (_disposeLock)
                    {
                        if (!_disposed)
                            _volume.MasterVolumeLevelScalar = _targetScalar;
                    }
                }
                catch { }
                finally
                {
                    Interlocked.Exchange(ref _enforcing, 0);
                }
            });
        }

        public void Dispose()
        {
            lock (_disposeLock)
            {
                if (_disposed) return;
                _disposed = true;
                try { _volume.OnVolumeNotification -= OnVolumeChanged; } catch { }
                try { _device.Dispose(); } catch { }
            }
        }
    }
}
