using System.Runtime.InteropServices;
using NAudio.CoreAudioApi;
using NAudio.CoreAudioApi.Interfaces;

namespace WolarinAudio.Services;

public sealed class AudioDeviceService : IDisposable
{
    private readonly MMDeviceEnumerator _enumerator = new();
    private readonly NotificationClient _notificationClient;
    private readonly object _cacheLock = new();
    private readonly object _volLock = new();
    private readonly Dictionary<AudioDirection, CacheEntry> _cache = [];
    private static readonly TimeSpan CacheLifetime = TimeSpan.FromSeconds(30);
    private string? _cachedVolDeviceId;
    private MMDevice? _cachedVolDevice;
    private volatile bool _volCacheStale;
    private bool _disposed;

    public event Action<AudioDirection?>? DevicesChanged;
    public event Action<AudioDirection, string?>? DefaultDeviceChanged;
    public event Action<string, DeviceConnectionState>? DeviceStateChanged;

    public AudioDeviceService()
    {
        _notificationClient = new NotificationClient(this);
        try
        {
            _enumerator.RegisterEndpointNotificationCallback(_notificationClient);
        }
        catch
        {
            // Continue with on-demand enumeration if COM registration is unavailable.
        }
    }

    public IReadOnlyList<AudioDeviceInfo> GetDevices(
        AudioDirection direction,
        bool forceRefresh = false,
        bool includeInactive = false)
    {
        List<CachedDevice> devices;
        lock (_cacheLock)
        {
            if (!forceRefresh && _cache.TryGetValue(direction, out var cached) && cached.ExpiresAt > DateTimeOffset.UtcNow)
            {
                devices = cached.Devices;
            }
            else
            {
                devices = EnumerateDirection(direction);
                _cache[direction] = new CacheEntry(devices, DateTimeOffset.UtcNow + CacheLifetime);
            }
        }

        var defaultId = GetDefaultDeviceId(direction);
        var defaultCommId = GetDefaultDeviceId(direction, Role.Communications);

        return devices
            .Where(d => includeInactive || d.State == DeviceConnectionState.Active)
            .Select(device => new AudioDeviceInfo
            {
                Id = device.Id,
                Name = device.Name,
                Direction = direction,
                State = device.State,
                IsDefault = string.Equals(device.Id, defaultId, StringComparison.OrdinalIgnoreCase),
                IsDefaultCommunications = string.Equals(device.Id, defaultCommId, StringComparison.OrdinalIgnoreCase)
            })
            .ToList();
    }

    public IReadOnlyList<AudioDeviceInfo> GetDevicesWithPreferences(
        AudioDirection direction,
        IReadOnlyList<DevicePreference> preferences,
        bool includeUnlistedInactive = false,
        bool forceRefresh = false)
    {
        var systemDevices = GetDevices(direction, forceRefresh, includeInactive: true);
        var byId = systemDevices.ToDictionary(x => x.Id, StringComparer.OrdinalIgnoreCase);
        var prefIds = preferences.Select(x => x.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);

        var result = new List<AudioDeviceInfo>();
        var added = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        // 1. Preserve every saved preference in its saved order, even if currently offline/unplugged/not-present
        foreach (var pref in preferences)
        {
            if (string.IsNullOrWhiteSpace(pref.Id) || !added.Add(pref.Id)) continue;
            if (byId.TryGetValue(pref.Id, out var live))
            {
                result.Add(live);
            }
            else
            {
                result.Add(new AudioDeviceInfo
                {
                    Id = pref.Id,
                    Name = string.IsNullOrWhiteSpace(pref.Name) ? pref.Id : pref.Name,
                    Direction = direction,
                    State = DeviceConnectionState.NotPresent,
                    IsDefault = false,
                    Volume = (pref.SavedVolumePercent ?? 100) / 100f
                });
            }
        }

        // 2. Append any newly discovered Active devices (or unlisted inactive if requested)
        foreach (var live in systemDevices)
        {
            if (added.Contains(live.Id)) continue;
            if (!live.IsActive && !includeUnlistedInactive && !prefIds.Contains(live.Id)) continue;
            added.Add(live.Id);
            result.Add(live);
        }

        return result;
    }

    private List<CachedDevice> EnumerateDirection(AudioDirection direction)
    {
        var flow = direction == AudioDirection.Output ? DataFlow.Render : DataFlow.Capture;
        var list = new List<CachedDevice>();
        try
        {
            var collection = _enumerator.EnumerateAudioEndPoints(
                flow,
                DeviceState.Active | DeviceState.Unplugged | DeviceState.Disabled);

            foreach (var device in collection)
            {
                using (device)
                {
                    list.Add(new CachedDevice(device.ID, SafeFriendlyName(device), MapState(device.State)));
                }
            }
        }
        catch
        {
            try
            {
                var collection = _enumerator.EnumerateAudioEndPoints(flow, DeviceState.Active);
                foreach (var device in collection)
                {
                    using (device)
                    {
                        list.Add(new CachedDevice(device.ID, SafeFriendlyName(device), DeviceConnectionState.Active));
                    }
                }
            }
            catch { }
        }

        return list.OrderBy(x => x.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    private static string SafeFriendlyName(MMDevice device)
    {
        try
        {
            var friendly = device.FriendlyName;
            return string.IsNullOrWhiteSpace(friendly) ? device.ID : friendly;
        }
        catch
        {
            return device.ID;
        }
    }

    public string? GetDefaultDeviceId(AudioDirection direction, Role role = Role.Multimedia)
    {
        try
        {
            var flow = direction == AudioDirection.Output ? DataFlow.Render : DataFlow.Capture;
            using var endpoint = _enumerator.GetDefaultAudioEndpoint(flow, role);
            return endpoint.ID;
        }
        catch
        {
            return null;
        }
    }

    private MMDevice? GetCachedVolumeDeviceLocked(string deviceId)
    {
        if (_volCacheStale)
        {
            _volCacheStale = false;
            ClearCachedVolumeDeviceLocked();
        }

        if (_cachedVolDevice is not null &&
            string.Equals(_cachedVolDeviceId, deviceId, StringComparison.OrdinalIgnoreCase))
        {
            return _cachedVolDevice;
        }

        ClearCachedVolumeDeviceLocked();
        var dev = _enumerator.GetDevice(deviceId);
        if (dev.State != DeviceState.Active)
        {
            dev.Dispose();
            return null;
        }
        _cachedVolDevice = dev;
        _cachedVolDeviceId = deviceId;
        return dev;
    }

    private void ClearCachedVolumeDeviceLocked()
    {
        try { _cachedVolDevice?.Dispose(); } catch { }
        _cachedVolDevice = null;
        _cachedVolDeviceId = null;
    }

    public (float Volume, bool Muted) GetDeviceVolume(string? deviceId)
    {
        if (string.IsNullOrWhiteSpace(deviceId)) return (0f, false);
        lock (_volLock)
        {
            try
            {
                var device = GetCachedVolumeDeviceLocked(deviceId);
                if (device is null) return (0f, false);
                var vol = device.AudioEndpointVolume;
                return (Math.Clamp(vol.MasterVolumeLevelScalar, 0f, 1f), vol.Mute);
            }
            catch
            {
                ClearCachedVolumeDeviceLocked();
                return (0f, false);
            }
        }
    }

    public bool SetDeviceVolume(string? deviceId, float volume01)
    {
        if (string.IsNullOrWhiteSpace(deviceId)) return false;
        lock (_volLock)
        {
            try
            {
                var device = GetCachedVolumeDeviceLocked(deviceId);
                if (device is null) return false;
                device.AudioEndpointVolume.MasterVolumeLevelScalar = Math.Clamp(volume01, 0f, 1f);
                return true;
            }
            catch
            {
                ClearCachedVolumeDeviceLocked();
                return false;
            }
        }
    }

    public bool SetDeviceMute(string? deviceId, bool muted)
    {
        if (string.IsNullOrWhiteSpace(deviceId)) return false;
        lock (_volLock)
        {
            try
            {
                var device = GetCachedVolumeDeviceLocked(deviceId);
                if (device is null) return false;
                device.AudioEndpointVolume.Mute = muted;
                return true;
            }
            catch
            {
                ClearCachedVolumeDeviceLocked();
                return false;
            }
        }
    }

    public float GetDevicePeakLevel(string? deviceId)
    {
        if (string.IsNullOrWhiteSpace(deviceId)) return 0f;
        lock (_volLock)
        {
            try
            {
                var device = GetCachedVolumeDeviceLocked(deviceId);
                if (device is null) return 0f;
                return Math.Clamp(device.AudioMeterInformation.MasterPeakValue, 0f, 1f);
            }
            catch
            {
                ClearCachedVolumeDeviceLocked();
                return 0f;
            }
        }
    }

    public (bool Success, bool Muted, float Volume, string? DeviceId, string DeviceName) ToggleDefaultMute(AudioDirection direction)
    {
        var id = GetDefaultDeviceId(direction);
        if (string.IsNullOrWhiteSpace(id)) return (false, false, 0f, null, Localization.T("NotSelected"));
        lock (_volLock)
        {
            try
            {
                var device = GetCachedVolumeDeviceLocked(id);
                if (device is null) return (false, false, 0f, id, Localization.T("NotSelected"));
                var ep = device.AudioEndpointVolume;
                ep.Mute = !ep.Mute;
                return (true, ep.Mute, Math.Clamp(ep.MasterVolumeLevelScalar, 0f, 1f), id, SafeFriendlyName(device));
            }
            catch
            {
                ClearCachedVolumeDeviceLocked();
                return (false, false, 0f, id, Localization.T("NotSelected"));
            }
        }
    }

    public void SetDefaultDevice(string deviceId, bool includeCommunications = true)
    {
        var policy = (IPolicyConfig)new PolicyConfigClient();
        try
        {
            var roles = includeCommunications
                ? new[] { ERole.Console, ERole.Multimedia, ERole.Communications }
                : new[] { ERole.Console, ERole.Multimedia };

            foreach (var role in roles)
            {
                var result = policy.SetDefaultEndpoint(deviceId, role);
                Marshal.ThrowExceptionForHR(result);
            }
        }
        finally
        {
            Marshal.FinalReleaseComObject(policy);
        }
    }

    public bool TryEnableDevice(string deviceId)
    {
        try
        {
            var policy = (IPolicyConfig)new PolicyConfigClient();
            try
            {
                var hr = policy.SetEndpointVisibility(deviceId, 1);
                InvalidateCache();
                return hr >= 0;
            }
            finally
            {
                Marshal.FinalReleaseComObject(policy);
            }
        }
        catch
        {
            return false;
        }
    }

    public AudioDirection? TryGetDeviceDirection(string deviceId)
    {
        try
        {
            using var dev = _enumerator.GetDevice(deviceId);
            return dev.DataFlow == DataFlow.Capture ? AudioDirection.Input : AudioDirection.Output;
        }
        catch
        {
            return null;
        }
    }

    public void InvalidateCache(AudioDirection? direction = null)
    {
        lock (_cacheLock)
        {
            if (direction.HasValue)
                _cache.Remove(direction.Value);
            else
                _cache.Clear();
        }

        _volCacheStale = true;
        lock (_volLock)
        {
            _volCacheStale = false;
            ClearCachedVolumeDeviceLocked();
        }
    }

    /// <summary>
    /// Safe invalidation for IMMNotificationClient callbacks: NEVER calls COM Release/Dispose
    /// or acquires _volLock on the MMDevApi callback thread (prevents MMDevApi <-> AUDIOSES AB-BA deadlock).
    /// </summary>
    private void MarkCacheStaleFromComCallback()
    {
        _volCacheStale = true;
        lock (_cacheLock)
        {
            _cache.Clear();
        }
    }

    private void HandleDeviceStateChanged(string deviceId, DeviceState newState)
    {
        if (_disposed) return;
        MarkCacheStaleFromComCallback();
        var mapped = MapState(newState);
        ThreadPool.QueueUserWorkItem(_ =>
        {
            if (_disposed) return;
            DeviceStateChanged?.Invoke(deviceId, mapped);
            DevicesChanged?.Invoke(null);
        });
    }

    private void HandleDevicesTopologyChanged()
    {
        if (_disposed) return;
        MarkCacheStaleFromComCallback();
        ThreadPool.QueueUserWorkItem(_ =>
        {
            if (_disposed) return;
            DevicesChanged?.Invoke(null);
        });
    }

    private void HandleDefaultDeviceChanged(DataFlow flow, Role role, string defaultDeviceId)
    {
        if (_disposed) return;
        if (role != Role.Multimedia) return;
        MarkCacheStaleFromComCallback();
        var direction = flow == DataFlow.Capture ? AudioDirection.Input : AudioDirection.Output;
        ThreadPool.QueueUserWorkItem(_ =>
        {
            if (_disposed) return;
            DefaultDeviceChanged?.Invoke(direction, defaultDeviceId);
        });
    }

    private static DeviceConnectionState MapState(DeviceState state) => state switch
    {
        DeviceState.Active => DeviceConnectionState.Active,
        DeviceState.Disabled => DeviceConnectionState.Disabled,
        DeviceState.Unplugged => DeviceConnectionState.Unplugged,
        _ => DeviceConnectionState.NotPresent
    };

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        lock (_volLock) { ClearCachedVolumeDeviceLocked(); }
        try
        {
            _enumerator.UnregisterEndpointNotificationCallback(_notificationClient);
        }
        catch { }
        _enumerator.Dispose();
    }

    private sealed class NotificationClient(AudioDeviceService owner) : IMMNotificationClient
    {
        public void OnDeviceStateChanged(string deviceId, DeviceState newState) =>
            owner.HandleDeviceStateChanged(deviceId, newState);

        public void OnDeviceAdded(string pwstrDeviceId) =>
            owner.HandleDevicesTopologyChanged();

        public void OnDeviceRemoved(string deviceId) =>
            owner.HandleDevicesTopologyChanged();

        public void OnDefaultDeviceChanged(DataFlow flow, Role role, string defaultDeviceId) =>
            owner.HandleDefaultDeviceChanged(flow, role, defaultDeviceId);

        public void OnPropertyValueChanged(string pwstrDeviceId, PropertyKey key) { }
    }

    private sealed record CachedDevice(string Id, string Name, DeviceConnectionState State);
    private sealed record CacheEntry(List<CachedDevice> Devices, DateTimeOffset ExpiresAt);

    private enum ERole { Console = 0, Multimedia = 1, Communications = 2 }

    [ComImport]
    [Guid("870AF99C-171D-4F9E-AF0D-E63DF40C2BC9")]
    private class PolicyConfigClient { }

    [ComImport]
    [Guid("F8679F50-850A-41CF-9C72-430F290290C8")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IPolicyConfig
    {
        [PreserveSig] int GetMixFormat([MarshalAs(UnmanagedType.LPWStr)] string deviceId, out IntPtr format);
        [PreserveSig] int GetDeviceFormat([MarshalAs(UnmanagedType.LPWStr)] string deviceId, int isDefault, out IntPtr format);
        [PreserveSig] int ResetDeviceFormat([MarshalAs(UnmanagedType.LPWStr)] string deviceId);
        [PreserveSig] int SetDeviceFormat([MarshalAs(UnmanagedType.LPWStr)] string deviceId, IntPtr endpointFormat, IntPtr mixFormat);
        [PreserveSig] int GetProcessingPeriod([MarshalAs(UnmanagedType.LPWStr)] string deviceId, int isDefault, out long defaultPeriod, out long minimumPeriod);
        [PreserveSig] int SetProcessingPeriod([MarshalAs(UnmanagedType.LPWStr)] string deviceId, ref long period);
        [PreserveSig] int GetShareMode([MarshalAs(UnmanagedType.LPWStr)] string deviceId, IntPtr mode);
        [PreserveSig] int SetShareMode([MarshalAs(UnmanagedType.LPWStr)] string deviceId, IntPtr mode);
        [PreserveSig] int GetPropertyValue([MarshalAs(UnmanagedType.LPWStr)] string deviceId, IntPtr key, IntPtr value);
        [PreserveSig] int SetPropertyValue([MarshalAs(UnmanagedType.LPWStr)] string deviceId, IntPtr key, IntPtr value);
        [PreserveSig] int SetDefaultEndpoint([MarshalAs(UnmanagedType.LPWStr)] string deviceId, ERole role);
        [PreserveSig] int SetEndpointVisibility([MarshalAs(UnmanagedType.LPWStr)] string deviceId, int visible);
    }
}
