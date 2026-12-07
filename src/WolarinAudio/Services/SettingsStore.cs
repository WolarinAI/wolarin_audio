using System.IO;
using System.Text.Json;

namespace WolarinAudio.Services;

public sealed class SettingsStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true
    };

    private readonly object _ioLock = new();
    private readonly object _debounceLock = new();
    private readonly string _path;
    private CancellationTokenSource? _pendingSaveCts;

    public string SettingsPath => _path;

    public SettingsStore()
    {
        var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        var directory = Path.Combine(appData, "WolarinAudio");
        Directory.CreateDirectory(directory);
        _path = Path.Combine(directory, "settings.json");

        // Seamless one-time migration from legacy AudioFlow settings if present
        if (!File.Exists(_path))
        {
            var legacyPath = Path.Combine(appData, "AudioFlow", "settings.json");
            if (File.Exists(legacyPath))
            {
                try { File.Copy(legacyPath, _path, overwrite: false); } catch { }
            }
        }
    }

    public AppSettings Load()
    {
        lock (_ioLock)
        {
            try
            {
                if (!File.Exists(_path)) return new AppSettings();
                var loaded = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(_path), JsonOptions) ?? new AppSettings();
                loaded.OutputDevices ??= [];
                loaded.InputDevices ??= [];
                loaded.Language = Localization.NormalizeLanguage(loaded.Language);
                if (string.Equals(loaded.TrayIconStyle, "GlassSquircle", StringComparison.OrdinalIgnoreCase))
                    loaded.TrayIconStyle = nameof(TrayIconStyle.WolarinGlass);
                return loaded;
            }
            catch
            {
                return new AppSettings();
            }
        }
    }

    public void Save(AppSettings settings)
    {
        CancelPendingDebouncedSave();
        WriteAtomic(JsonSerializer.Serialize(settings, JsonOptions));
    }

    public void SaveDebounced(AppSettings settings, int delayMs = 550)
    {
        string snapshot;
        try { snapshot = JsonSerializer.Serialize(settings, JsonOptions); }
        catch { return; }

        CancellationTokenSource cts;
        lock (_debounceLock)
        {
            _pendingSaveCts?.Cancel();
            _pendingSaveCts?.Dispose();
            cts = new CancellationTokenSource();
            _pendingSaveCts = cts;
        }

        _ = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(delayMs, cts.Token);
                if (!cts.IsCancellationRequested)
                    WriteAtomic(snapshot);
            }
            catch (OperationCanceledException) { }
            catch { }
        });
    }

    private void CancelPendingDebouncedSave()
    {
        lock (_debounceLock)
        {
            _pendingSaveCts?.Cancel();
            _pendingSaveCts?.Dispose();
            _pendingSaveCts = null;
        }
    }

    private void WriteAtomic(string json)
    {
        lock (_ioLock)
        {
            try
            {
                var temporary = _path + ".tmp";
                File.WriteAllText(temporary, json);
                File.Move(temporary, _path, true);
            }
            catch { }
        }
    }
}
