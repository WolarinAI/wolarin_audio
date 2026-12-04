using System.Runtime.InteropServices;
using System.Text;

namespace WolarinAudio.Services;

/// <summary>
/// Fast (~15ms) Win32 SetupAPI reader for DEVPKEY_Bluetooth_Battery ({104EA319-6EE2-4701-BD47-8DDBF425BBE5}, 2).
/// </summary>
public sealed class BluetoothBatteryService
{
    private static readonly DevPropKey PkeyBattery = new(new Guid("104EA319-6EE2-4701-BD47-8DDBF425BBE5"), 2);
    private static readonly DevPropKey PkeyFriendlyName = new(new Guid("A45C254E-DF1C-4EFD-8020-67D146A850E0"), 14);
    private static readonly DevPropKey PkeyDeviceDesc = new(new Guid("A45C254E-DF1C-4EFD-8020-67D146A850E0"), 2);
    private static readonly TimeSpan CacheDuration = TimeSpan.FromSeconds(25);

    private readonly object _lock = new();
    private List<(string NormalizedName, int BatteryPercent)> _cached = [];
    private DateTimeOffset _expiresAt = DateTimeOffset.MinValue;

    public void Invalidate()
    {
        lock (_lock) _expiresAt = DateTimeOffset.MinValue;
    }

    public int? GetBatteryForDevice(string deviceName, bool forceRefresh = false)
    {
        if (string.IsNullOrWhiteSpace(deviceName)) return null;
        var entries = GetEntries(forceRefresh);
        if (entries.Count == 0) return null;

        var needle = ExtractDeviceCoreName(deviceName);
        if (needle.Length < 3) return null;

        foreach (var (norm, pct) in entries)
        {
            if (norm.Equals(needle, StringComparison.OrdinalIgnoreCase) ||
                norm.Contains(needle, StringComparison.OrdinalIgnoreCase) ||
                needle.Contains(norm, StringComparison.OrdinalIgnoreCase))
            {
                return pct;
            }
        }

        return null;
    }

    private List<(string NormalizedName, int BatteryPercent)> GetEntries(bool forceRefresh)
    {
        lock (_lock)
        {
            if (!forceRefresh && _expiresAt > DateTimeOffset.UtcNow)
                return _cached;

            _cached = ScanWin32BluetoothBatteries();
            _expiresAt = DateTimeOffset.UtcNow + CacheDuration;
            return _cached;
        }
    }

    private static string ExtractDeviceCoreName(string raw)
    {
        // e.g. "Наушники (Redmi Buds 6 Ayturgan)" -> "Redmi Buds 6 Ayturgan"
        var open = raw.IndexOf('(');
        var close = raw.LastIndexOf(')');
        var core = open >= 0 && close > open + 2 ? raw[(open + 1)..close] : raw;
        return StripBluetoothSuffixes(core);
    }

    private static string StripBluetoothSuffixes(string name)
    {
        var s = name.Trim();
        string[] suffixes =
        [
            "Hands-Free AG Audio",
            "Hands-Free AG",
            "Hands-Free",
            "Avrcp Transport",
            "Stereo",
            "Headset"
        ];

        foreach (var suffix in suffixes)
        {
            if (s.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
                s = s[..^suffix.Length].Trim();
        }

        return s;
    }

    private static List<(string NormalizedName, int BatteryPercent)> ScanWin32BluetoothBatteries()
    {
        var result = new List<(string, int)>();
        // DIGCF_PRESENT (0x02) | DIGCF_ALLCLASSES (0x04)
        var handle = SetupDiGetClassDevs(IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, 0x06);
        if (handle == new IntPtr(-1) || handle == IntPtr.Zero) return result;

        try
        {
            var data = new SpDevinfoData { CbSize = (uint)Marshal.SizeOf<SpDevinfoData>() };
            var batBuf = new byte[16];
            var nameBuf = new byte[512];

            for (uint i = 0; SetupDiEnumDeviceInfo(handle, i, ref data); i++)
            {
                var kBat = PkeyBattery;
                if (!SetupDiGetDevicePropertyW(handle, ref data, ref kBat, out _, batBuf, (uint)batBuf.Length, out var req, 0) || req < 1)
                    continue;

                int pct = batBuf[0];
                if (pct is < 0 or > 100) continue;

                string name = "";
                var kName = PkeyFriendlyName;
                if (SetupDiGetDevicePropertyW(handle, ref data, ref kName, out _, nameBuf, (uint)nameBuf.Length, out req, 0) && req >= 2)
                {
                    name = Encoding.Unicode.GetString(nameBuf, 0, (int)req - 2).Trim('\0');
                }
                else
                {
                    var kDesc = PkeyDeviceDesc;
                    if (SetupDiGetDevicePropertyW(handle, ref data, ref kDesc, out _, nameBuf, (uint)nameBuf.Length, out req, 0) && req >= 2)
                        name = Encoding.Unicode.GetString(nameBuf, 0, (int)req - 2).Trim('\0');
                }

                var normalized = StripBluetoothSuffixes(name);
                if (normalized.Length >= 3)
                    result.Add((normalized, pct));
            }
        }
        catch
        {
            // Never disrupt audio UI if SetupAPI returns an error.
        }
        finally
        {
            SetupDiDestroyDeviceInfoList(handle);
        }

        return result;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct SpDevinfoData
    {
        public uint CbSize;
        public Guid ClassGuid;
        public uint DevInst;
        public IntPtr Reserved;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct DevPropKey(Guid fmtid, uint pid)
    {
        public Guid Fmtid = fmtid;
        public uint Pid = pid;
    }

    [DllImport("setupapi.dll", SetLastError = true)]
    private static extern IntPtr SetupDiGetClassDevs(IntPtr classGuid, IntPtr enumerator, IntPtr hwndParent, uint flags);

    [DllImport("setupapi.dll", SetLastError = true)]
    private static extern bool SetupDiEnumDeviceInfo(IntPtr devInfoSet, uint memberIndex, ref SpDevinfoData devInfoData);

    [DllImport("setupapi.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool SetupDiGetDevicePropertyW(
        IntPtr devInfoSet,
        ref SpDevinfoData devInfoData,
        ref DevPropKey key,
        out uint propType,
        byte[] buffer,
        uint bufferSize,
        out uint requiredSize,
        uint flags);

    [DllImport("setupapi.dll", SetLastError = true)]
    private static extern bool SetupDiDestroyDeviceInfoList(IntPtr devInfoSet);
}
