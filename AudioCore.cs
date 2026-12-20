using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;

namespace AudioSwitch;

public sealed record MasterVolumeInfo(
    string? DeviceId,
    string DeviceTitle,
    int VolumePercent,
    bool IsMuted,
    bool HasDevice,
    bool IsLoudnessEqEnabled);

public sealed record AppSessionSnapshot(
    uint ProcessId,
    string AppKey,
    string Name,
    int VolumePercent,
    bool IsMuted,
    bool IsSystemSounds,
    bool IsFavorite,
    bool IsHidden,
    ImageSource? Icon,
    string? RoutedDeviceId,
    string? RoutedDeviceName,
    float PeakLevel);

public sealed record AppSessionGroups(
    List<AppSessionSnapshot> Visible,
    List<AppSessionSnapshot> Hidden);

public sealed partial class AudioManager : IDisposable
{
    public const int E_ACCESSDENIED = unchecked((int)0x80070005);
    public const string SystemSoundsAppKey = "__system_sounds__";

    private const uint DEVICE_STATE_ACTIVE = 0x00000001;
    private const uint DEVICE_STATE_DISABLED = 0x00000002;
    private const uint DEVICE_STATE_UNPLUGGED = 0x00000008;
    private const uint DEVICE_STATE_VISIBLE = DEVICE_STATE_ACTIVE | DEVICE_STATE_DISABLED | DEVICE_STATE_UNPLUGGED;

    private const uint STGM_READ = 0x00000000;
    private const uint STGM_READWRITE = 0x00000002;
    private const uint CLSCTX_ALL = 23;
    private const int MaxIconCacheEntries = 64;
    private const int MaxProcessCacheEntries = 96;
    private const int MaxFxGuidCacheEntries = 32;

    private const ushort VT_EMPTY = 0;
    private const ushort VT_BOOL = 11;
    private const ushort VT_UI4 = 19;
    private const ushort VT_LPWSTR = 31;
    private const ushort VT_CLSID = 72;

    private static readonly Regex EndpointIdRegex = new(
        @"^\{[0-9a-fA-F]{1,8}\.[0-9a-fA-F]{1,8}\.[0-9a-fA-F]{1,8}\.[0-9a-fA-F]{8}\}\.\{[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}\}$",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static readonly Guid IID_IAudioEndpointVolume = new("5CDF2C82-841E-4546-9722-0CF74078229A");
    private static readonly Guid IID_IAudioMeterInformation = new("C02216F6-8C67-4B5B-9D00-D008E73E0064");
    private static readonly Guid IID_IAudioSessionManager2 = new("77AA99A0-1BD6-484F-8BC7-2C654C9A9B6F");
    private static readonly Guid IID_IAudioSystemEffectsPropertyStore = new("302ae7f9-d7e0-43e4-971b-1f8293613d2a");

    private static readonly Guid CLSID_WMALFX = new("62dc1a93-ae24-464c-a43e-452f824c4250");
    private static readonly Guid CLSID_WMAGFX = new("637c490d-eee3-4c0a-973f-371958802da2");

    private static readonly PROPERTYKEY PKEY_Device_FriendlyName = new()
    {
        fmtid = new Guid("a45c254e-df1c-4efd-8020-67d146a850e0"),
        pid = 14
    };

    private static readonly PROPERTYKEY PKEY_DisableSysFx = new()
    {
        fmtid = new Guid("1da5d803-d492-4edd-8c23-e0c0ffee7f0e"),
        pid = 5
    };

    private static readonly PROPERTYKEY PKEY_LoudnessEq = new()
    {
        fmtid = new Guid("fc52a749-4be9-4510-896e-966ba6525980"),
        pid = 3
    };

    private static readonly PROPERTYKEY PKEY_LoudnessReleaseTime = new()
    {
        fmtid = new Guid("fc52a749-4be9-4510-896e-966ba6525980"),
        pid = 4
    };

    private static readonly PROPERTYKEY PKEY_LoudnessEqAlt = new()
    {
        fmtid = new Guid("e0a941a0-88a2-4df5-8d6b-dd20bb06e8fb"),
        pid = 4
    };

    private static readonly Lazy<PinnedWavBuffer> TestChimeBuffer = new(() => new PinnedWavBuffer(GenerateStereoChimeWav()));

    private readonly object _policyLock = new();
    private readonly object _cacheLock = new();
    private readonly object _meterLock = new();
    private readonly IMMDeviceEnumerator _enumerator;
    private readonly NotificationClient _notificationClient;
    private readonly AudioPolicyConfigClient _audioPolicyConfig;
    private readonly object _policyConfigCom;
    private readonly Dictionary<string, ImageSource?> _iconCache = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<uint, CachedProcessInfo> _processCache = new();
    private readonly Dictionary<string, List<Guid>> _fxGuidCache = new(StringComparer.OrdinalIgnoreCase);
    private List<(uint Key, IAudioMeterInformation Meter)> _sessionMeters = new(16);

    private IAudioMeterInformation? _renderEndpointMeter;
    private string? _renderMeterKey;
    private IAudioMeterInformation? _captureEndpointMeter;
    private string? _captureMeterKey;
    private volatile bool _disposed;
    private readonly VolumeQueue _volume = new(() => new SliderWriter());
    public bool IsWritingVolume => _volume.HasPendingWrites;

    internal void QueueEndpointVolume(string? endpoint, int percent)
    {
        if (IsValidEndpointId(endpoint)) _volume.Post(new(endpoint, 0, false), percent);
    }

    internal void QueueSessionVolume(uint pid, bool system, int percent)
    {
        if (system || pid != 0) _volume.Post(new(null, pid, system), percent);
    }

    public event Action? DevicesChanged;

    public AudioManager()
    {
        _enumerator = (IMMDeviceEnumerator)new MMDeviceEnumerator();
        _policyConfigCom = new PolicyConfigClient();
        _notificationClient = new NotificationClient(OnNotificationReceived);
        _enumerator.RegisterEndpointNotificationCallback(_notificationClient);
        _audioPolicyConfig = new AudioPolicyConfigClient();
    }

    public static bool IsValidEndpointId(string? deviceId) =>
        !string.IsNullOrEmpty(deviceId) && deviceId.Length <= 80 && EndpointIdRegex.IsMatch(deviceId) && !deviceId.EndsWith('\n');

    public void ClearTransientCaches()
    {
        ReleaseMeterCache();
        lock (_cacheLock)
        {
            _processCache.Clear();
            _fxGuidCache.Clear();
            _iconCache.Clear();
        }
    }

    public void ReleaseMeterCache()
    {
        lock (_meterLock)
        {
            for (int i = 0; i < _sessionMeters.Count; i++)
                ReleaseAcquired(_sessionMeters[i].Meter);
            _sessionMeters.Clear();

            ReleaseAcquired(_renderEndpointMeter);
            _renderEndpointMeter = null;
            _renderMeterKey = null;

            ReleaseAcquired(_captureEndpointMeter);
            _captureEndpointMeter = null;
            _captureMeterKey = null;
        }
    }

    private void OnNotificationReceived()
    {
        if (!_disposed) DevicesChanged?.Invoke();
    }

    public void InvalidateDeviceCache()
    {
        ReleaseMeterCache();
        lock (_cacheLock)
        {
            _fxGuidCache.Clear();
        }
    }

    #region Devices, Switching, Communications, Power & 1-Click Loudness Equalization

    public DeviceGroups GetDeviceGroups(
        EDataFlow flow,
        IDictionary<string, FavoriteEntry> favorites,
        IReadOnlyList<string>? customOrder = null)
    {
        var active = new List<AudioDeviceInfo>();
        var disabled = new List<AudioDeviceInfo>();
        var seenIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        string? defaultId = GetDefaultDeviceId(flow, ERole.eConsole);
        string? commsId = GetDefaultDeviceId(flow, ERole.eCommunications);

        if (_enumerator.EnumAudioEndpoints(flow, DEVICE_STATE_VISIBLE, out var collection) == 0 && collection != null)
        {
            try
            {
                collection.GetCount(out uint count);
                for (uint i = 0; i < count; i++)
                {
                    if (collection.Item(i, out var device) != 0 || device == null)
                        continue;

                    try
                    {
                        device.GetId(out string id);
                        device.GetState(out uint rawState);
                        string fullName = GetFriendlyName(device);
                        var (title, subtitle) = SplitDeviceName(fullName);
                        bool isFav = favorites.ContainsKey(id);

                        if (isFav)
                        {
                            favorites[id].Title = title;
                            favorites[id].Subtitle = subtitle;
                            favorites[id].Flow = flow;
                        }

                        var status = rawState switch
                        {
                            DEVICE_STATE_ACTIVE => DeviceStatus.Active,
                            DEVICE_STATE_DISABLED => DeviceStatus.Disabled,
                            DEVICE_STATE_UNPLUGGED => DeviceStatus.Unplugged,
                            _ => DeviceStatus.NotPresent
                        };

                        bool supportsLoudness = flow == EDataFlow.eRender && status == DeviceStatus.Active;
                        bool loudnessOn = supportsLoudness && GetLoudnessEqualization(device, id);

                        var info = new AudioDeviceInfo
                        {
                            Id = id,
                            Title = title,
                            Subtitle = subtitle,
                            IsDefault = status == DeviceStatus.Active && string.Equals(id, defaultId, StringComparison.OrdinalIgnoreCase),
                            IsDefaultCommunications = status == DeviceStatus.Active && string.Equals(id, commsId, StringComparison.OrdinalIgnoreCase),
                            IsFavorite = isFav,
                            Status = status,
                            IsInput = flow == EDataFlow.eCapture,
                            SupportsLoudnessEq = supportsLoudness,
                            IsLoudnessEqEnabled = loudnessOn
                        };

                        seenIds.Add(id);

                        if (status == DeviceStatus.Active)
                            active.Add(info);
                        else
                            disabled.Add(info);
                    }
                    finally
                    {
                        ReleaseAcquired(device);
                    }
                }
            }
            finally
            {
                ReleaseAcquired(collection);
            }
        }

        foreach (var (id, entry) in favorites)
        {
            if (entry.Flow != flow || seenIds.Contains(id))
                continue;

            disabled.Add(new AudioDeviceInfo
            {
                Id = id,
                Title = string.IsNullOrEmpty(entry.Title) ? Loc.Instance.DeviceFallback : entry.Title,
                Subtitle = entry.Subtitle,
                IsDefault = false,
                IsDefaultCommunications = false,
                IsFavorite = true,
                IsInput = flow == EDataFlow.eCapture,
                Status = DeviceStatus.NotPresent
            });
        }

        var orderLookup = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        if (customOrder != null)
        {
            for (int i = 0; i < customOrder.Count; i++)
                orderLookup.TryAdd(customOrder[i], i);
        }

        active = active
            .OrderBy(d => orderLookup.TryGetValue(d.Id, out int idx) ? idx : int.MaxValue)
            .ThenByDescending(d => d.IsFavorite)
            .ThenBy(d => d.Title, StringComparer.CurrentCultureIgnoreCase)
            .ToList();

        return DeviceGroups.WithDisabled(active, disabled);
    }

    public List<AudioDeviceInfo> GetActiveRenderDevices(IReadOnlyList<string>? customOrder = null)
        => GetActiveDevices(EDataFlow.eRender,customOrder);

    public List<AudioDeviceInfo> GetActiveDevices(EDataFlow flow,IReadOnlyList<string>? customOrder)
    {
        var result = new List<AudioDeviceInfo>();
        string? defaultId = GetDefaultDeviceId(flow, ERole.eConsole);
        string? commsId = GetDefaultDeviceId(flow, ERole.eCommunications);

        if (_enumerator.EnumAudioEndpoints(flow, DEVICE_STATE_ACTIVE, out var collection) != 0 || collection == null)
            return result;

        try
        {
            collection.GetCount(out uint count);
            for (uint i = 0; i < count; i++)
            {
                if (collection.Item(i, out var device) != 0 || device == null)
                    continue;

                try
                {
                    device.GetId(out string id);
                    var (title, subtitle) = SplitDeviceName(GetFriendlyName(device));
                    result.Add(new AudioDeviceInfo
                    {
                        Id = id,
                        Title = title,
                        Subtitle = subtitle,
                        IsDefault = string.Equals(id, defaultId, StringComparison.OrdinalIgnoreCase),
                        IsDefaultCommunications = string.Equals(id, commsId, StringComparison.OrdinalIgnoreCase),
                        Status = DeviceStatus.Active
                    });
                }
                finally
                {
                    ReleaseAcquired(device);
                }
            }
        }
        finally
        {
            ReleaseAcquired(collection);
        }

        if (customOrder is { Count: > 0 })
        {
            var lookup = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < customOrder.Count; i++)
                lookup.TryAdd(customOrder[i], i);

            result = result
                .OrderBy(d => lookup.TryGetValue(d.Id, out int idx) ? idx : int.MaxValue)
                .ThenBy(d => d.Title, StringComparer.CurrentCultureIgnoreCase)
                .ToList();
        }

        return result;
    }

    public void SetDefaultDevice(string deviceId)
    {
        if (!IsValidEndpointId(deviceId)) return;

        lock (_policyLock)
        {
            if (_disposed) return;

            if (_policyConfigCom is IPolicyConfig config)
            {
                config.SetDefaultEndpoint(deviceId, ERole.eConsole);
                config.SetDefaultEndpoint(deviceId, ERole.eMultimedia);
            }
            else if (_policyConfigCom is IPolicyConfigVista vistaConfig)
            {
                vistaConfig.SetDefaultEndpoint(deviceId, ERole.eConsole);
                vistaConfig.SetDefaultEndpoint(deviceId, ERole.eMultimedia);
            }
        }
    }

    public void SetDefaultCommunicationsDevice(string deviceId)
    {
        if (!IsValidEndpointId(deviceId)) return;

        lock (_policyLock)
        {
            if (_disposed) return;

            if (_policyConfigCom is IPolicyConfig config)
                config.SetDefaultEndpoint(deviceId, ERole.eCommunications);
            else if (_policyConfigCom is IPolicyConfigVista vistaConfig)
                vistaConfig.SetDefaultEndpoint(deviceId, ERole.eCommunications);
        }
    }

    public int SetDeviceEnabled(string deviceId, bool enabled)
    {
        if (!IsValidEndpointId(deviceId)) return -1;

        lock (_policyLock)
        {
            if (_disposed) return -1;

            int visible = enabled ? 1 : 0;
            if (_policyConfigCom is IPolicyConfig config)
                return config.SetEndpointVisibility(deviceId, visible);
            if (_policyConfigCom is IPolicyConfigVista vistaConfig)
                return vistaConfig.SetEndpointVisibility(deviceId, visible);
            return -1;
        }
    }

    public Task<int> SetLoudnessEqualizationAsync(string deviceId, bool enable) =>
        Task.Run(() => SetLoudnessEqualization(deviceId, enable));

    private bool GetLoudnessEqualization(IMMDevice device, string deviceId)
    {
        if (!IsValidEndpointId(deviceId))
            return false;

        lock (_policyLock)
        {
            if (_disposed) return false;

            if (_policyConfigCom is IPolicyConfig config)
            {
                if (TryGetFxProperty(config, deviceId, PKEY_DisableSysFx, out var disablePv))
                {
                    try
                    {
                        if (disablePv.vt == VT_UI4 && disablePv.uintVal != 0)
                            return false;
                    }
                    finally
                    {
                        PropVariantClear(ref disablePv);
                    }
                }
            }
        }

        foreach (var contextGuid in GetFxContextGuidsCached(deviceId))
        {
            if (TryReadUserFxLoudness(device, contextGuid, out bool enabledInUserStore))
                return enabledInUserStore;
        }

        lock (_policyLock)
        {
            if (_disposed) return false;

            if (_policyConfigCom is IPolicyConfig flatConfig)
            {
                if (TryGetFxProperty(flatConfig, deviceId, PKEY_LoudnessEq, out var pv))
                {
                    try
                    {
                        if (pv.vt == VT_BOOL) return pv.boolVal != 0;
                        if (pv.vt == VT_UI4) return pv.uintVal != 0;
                    }
                    finally
                    {
                        PropVariantClear(ref pv);
                    }
                }

                if (TryGetFxProperty(flatConfig, deviceId, PKEY_LoudnessEqAlt, out var altPv))
                {
                    try
                    {
                        if (altPv.vt == VT_BOOL) return altPv.boolVal != 0;
                        if (altPv.vt == VT_UI4) return altPv.uintVal != 0;
                    }
                    finally
                    {
                        PropVariantClear(ref altPv);
                    }
                }
            }
        }

        return false;
    }

    public int SetLoudnessEqualization(string deviceId, bool enable)
    {
        if (!IsValidEndpointId(deviceId))
            return -1;

        bool anyUpdated = false;
        bool accessDenied = false;

        if (_disposed) return -1;
        IMMDeviceEnumerator? localEnumerator = null;
        var localClient = new PolicyConfigClient();
        try
        {
            // 1. Запись в плоский FxProperties (Windows 10 / Realtek APO)
            if (localClient is IPolicyConfig config)
            {
                var keyMain = PKEY_LoudnessEq;
                var mainPv = new PROPVARIANT { vt = VT_BOOL, boolVal = enable ? (short)-1 : (short)0 };
                int hrFlat = config.SetPropertyValue(deviceId, 1, ref keyMain, ref mainPv);
                if (hrFlat == 0)
                    anyUpdated = true;
                else if (hrFlat == E_ACCESSDENIED)
                    accessDenied = true;

                if (enable && hrFlat == 0)
                {
                    uint releaseVal = 4;
                    if (TryGetFxProperty(config, deviceId, PKEY_LoudnessReleaseTime, out var relPv))
                    {
                        if (relPv.vt == VT_UI4 && relPv.uintVal is >= 2 and <= 7)
                            releaseVal = relPv.uintVal;
                        PropVariantClear(ref relPv);
                    }

                    var keyRel = PKEY_LoudnessReleaseTime;
                    var writeRel = new PROPVARIANT { vt = VT_UI4, uintVal = releaseVal };
                    config.SetPropertyValue(deviceId, 1, ref keyRel, ref writeRel);
                }

                if (TryGetFxProperty(config, deviceId, PKEY_LoudnessEqAlt, out var altExisting))
                {
                    ushort altType = altExisting.vt;
                    PropVariantClear(ref altExisting);

                    var keyAlt = PKEY_LoudnessEqAlt;
                    var altPv = altType == VT_UI4
                        ? new PROPVARIANT { vt = VT_UI4, uintVal = enable ? 1u : 0u }
                        : new PROPVARIANT { vt = VT_BOOL, boolVal = enable ? (short)-1 : (short)0 };
                    int hrAlt = config.SetPropertyValue(deviceId, 1, ref keyAlt, ref altPv);
                    if (hrAlt == 0) anyUpdated = true;
                    else if (hrAlt == E_ACCESSDENIED) accessDenied = true;
                }
            }

            // 2. Windows 11: запись в User PropertyStore
            localEnumerator = (IMMDeviceEnumerator)new MMDeviceEnumerator();
            if (localEnumerator.GetDevice(deviceId, out var device) == 0 && device != null)
            {
                try
                {
                    foreach (var contextGuid in GetFxContextGuidsCached(deviceId))
                    {
                        int hrUser = WriteUserFxLoudness(device, contextGuid, enable);
                        if (hrUser == 0)
                            anyUpdated = true;
                        else if (hrUser == E_ACCESSDENIED)
                            accessDenied = true;
                    }
                }
                finally
                {
                    ReleaseAcquired(device);
                }
            }

            // 3. Мягкий перезапуск цепочки APO через PKEY_DisableSysFx (без SetDeviceFormat, чтобы не отваливался TeamSpeak)
            if (anyUpdated && localClient is IPolicyConfig reloadConfig)
                ForceReloadAudioEffectsSoft(reloadConfig, deviceId);
        }
        finally
        {
            ReleaseAcquired(localEnumerator);
            ReleaseAcquired(localClient);
        }

        if (accessDenied && !anyUpdated)
            return E_ACCESSDENIED;

        return anyUpdated ? 0 : (accessDenied ? E_ACCESSDENIED : -1);
    }

    private static void ForceReloadAudioEffectsSoft(IPolicyConfig config, string deviceId)
    {
        try
        {
            var keyDisable = PKEY_DisableSysFx;
            var offPv = new PROPVARIANT { vt = VT_UI4, uintVal = 1 };
            var onPv = new PROPVARIANT { vt = VT_UI4, uintVal = 0 };

            if (config.SetPropertyValue(deviceId, 1, ref keyDisable, ref offPv) == 0)
            {
                Thread.Sleep(20);
                config.SetPropertyValue(deviceId, 1, ref keyDisable, ref onPv);
            }
        }
        catch { }
    }

    private List<Guid> GetFxContextGuidsCached(string deviceId)
    {
        lock (_cacheLock)
        {
            if (_fxGuidCache.TryGetValue(deviceId, out var cached))
                return cached;
        }

        var loaded = ReadFxContextGuidsFromRegistry(deviceId);

        lock (_cacheLock)
        {
            StoreBounded(_fxGuidCache, deviceId, loaded, MaxFxGuidCacheEntries);
        }

        return loaded;
    }

    private static List<Guid> ReadFxContextGuidsFromRegistry(string deviceId)
    {
        var result = new List<Guid>();
        var seen = new HashSet<Guid>();

        int dot = deviceId.LastIndexOf('.');
        string rawEndpoint = dot >= 0 ? deviceId[(dot + 1)..] : deviceId;
        if (!Guid.TryParse(rawEndpoint, out Guid endpointGuid))
            return result;

        string regPath = $@"SOFTWARE\Microsoft\Windows\CurrentVersion\MMDevices\Audio\Render\{endpointGuid:B}\FxProperties";

        try
        {
            using var fxKey = Registry.LocalMachine.OpenSubKey(regPath, writable: false);
            if (fxKey != null)
            {
                foreach (string subName in fxKey.GetSubKeyNames())
                {
                    if (!Guid.TryParse(subName, out Guid g) || !seen.Add(g))
                        continue;

                    using var sub = fxKey.OpenSubKey(subName, writable: false);
                    using var userSub = sub?.OpenSubKey("User", writable: false);
                    if (userSub != null)
                        result.Insert(0, g);
                    else
                        result.Add(g);
                }

                foreach (string valName in fxKey.GetValueNames())
                {
                    if (!valName.StartsWith("{d04e05a6-594b-4fb6-a80d-01af5eed7d1d},", StringComparison.OrdinalIgnoreCase))
                        continue;

                    object? val = fxKey.GetValue(valName);
                    if (val is string s && Guid.TryParse(s, out Guid g) && seen.Add(g))
                        result.Add(g);
                    else if (val is string[] arr)
                    {
                        foreach (string item in arr)
                        {
                            if (Guid.TryParse(item, out Guid mg) && seen.Add(mg))
                                result.Add(mg);
                        }
                    }
                }
            }
        }
        catch { }

        if (result.Count == 0)
        {
            if (seen.Add(CLSID_WMALFX)) result.Add(CLSID_WMALFX);
            if (seen.Add(CLSID_WMAGFX)) result.Add(CLSID_WMAGFX);
        }

        return result;
    }

    private static bool TryReadUserFxLoudness(IMMDevice device, Guid contextGuid, out bool enabled)
    {
        enabled = false;
        if (ActivateEffectsPropertyStore(device, contextGuid, out var fxStore) != 0 || fxStore == null)
            return false;

        try
        {
            if (fxStore.OpenUserPropertyStore(STGM_READ, out var userStore) != 0 || userStore == null)
                return false;

            try
            {
                var key = PKEY_LoudnessEq;
                if (userStore.GetValue(ref key, out var pv) == 0)
                {
                    try
                    {
                        if (pv.vt == VT_BOOL) { enabled = pv.boolVal != 0; return true; }
                        if (pv.vt == VT_UI4) { enabled = pv.uintVal != 0; return true; }
                    }
                    finally
                    {
                        PropVariantClear(ref pv);
                    }
                }
            }
            finally
            {
                ReleaseAcquired(userStore);
            }
        }
        finally
        {
            ReleaseAcquired(fxStore);
        }

        return false;
    }

    private static int WriteUserFxLoudness(IMMDevice device, Guid contextGuid, bool enable)
    {
        int hrAct = ActivateEffectsPropertyStore(device, contextGuid, out var fxStore);
        if (hrAct != 0 || fxStore == null)
            return hrAct;

        try
        {
            int hrOpen = fxStore.OpenUserPropertyStore(STGM_READWRITE, out var userStore);
            if (hrOpen != 0 || userStore == null)
                return hrOpen;

            try
            {
                var key = PKEY_LoudnessEq;
                var pv = new PROPVARIANT { vt = VT_BOOL, boolVal = enable ? (short)-1 : (short)0 };
                int hrSet = userStore.SetValue(ref key, ref pv);
                if (hrSet != 0)
                    return hrSet;

                if (enable)
                {
                    var relKey = PKEY_LoudnessReleaseTime;
                    uint releaseVal = 4;
                    if (userStore.GetValue(ref relKey, out var existingRel) == 0)
                    {
                        if (existingRel.vt == VT_UI4 && existingRel.uintVal is >= 2 and <= 7)
                            releaseVal = existingRel.uintVal;
                        PropVariantClear(ref existingRel);
                    }

                    var relPv = new PROPVARIANT { vt = VT_UI4, uintVal = releaseVal };
                    userStore.SetValue(ref relKey, ref relPv);
                }

                return userStore.Commit();
            }
            finally
            {
                ReleaseAcquired(userStore);
            }
        }
        finally
        {
            ReleaseAcquired(fxStore);
        }
    }

    private static int ActivateEffectsPropertyStore(IMMDevice device, Guid contextGuid, out IAudioSystemEffectsPropertyStore? store)
    {
        store = null;
        IntPtr guidPtr = Marshal.AllocCoTaskMem(Marshal.SizeOf<Guid>());
        IntPtr pvPtr = IntPtr.Zero;

        try
        {
            Marshal.StructureToPtr(contextGuid, guidPtr, false);
            var param = new PROPVARIANT { vt = VT_CLSID, pwszVal = guidPtr };
            pvPtr = Marshal.AllocHGlobal(Marshal.SizeOf<PROPVARIANT>());
            Marshal.StructureToPtr(param, pvPtr, false);

            Guid iid = IID_IAudioSystemEffectsPropertyStore;
            int hr = device.Activate(ref iid, CLSCTX_ALL, pvPtr, out object obj);
            if (hr == 0 && obj is IAudioSystemEffectsPropertyStore typed)
            {
                store = typed;
                return 0;
            }
            if (obj != null)
                ReleaseAcquired(obj);
            return hr;
        }
        finally
        {
            if (pvPtr != IntPtr.Zero) Marshal.FreeHGlobal(pvPtr);
            Marshal.FreeCoTaskMem(guidPtr);
        }
    }

    private static bool TryGetFxProperty(IPolicyConfig config, string deviceId, PROPERTYKEY key, out PROPVARIANT pv)
    {
        pv = default;
        int hr = config.GetPropertyValue(deviceId, 1, ref key, out pv);
        if (hr != 0 || pv.vt == VT_EMPTY)
        {
            if (hr == 0) PropVariantClear(ref pv);
            pv = default;
            return false;
        }
        return true;
    }

    #endregion

    #region Master, Microphone Volume, Cached Live Peak Meters & Stereo Test Sound

    public MasterVolumeInfo GetMasterVolume(bool includeLoudness = false) =>
        GetEndpointVolume(EDataFlow.eRender, ERole.eConsole, Loc.Instance.NoActiveDeviceShort, includeLoudness);

    public MasterVolumeInfo GetDefaultCaptureVolume()
    {
        string? consoleId = GetDefaultDeviceId(EDataFlow.eCapture, ERole.eConsole);
        string? commsId = GetDefaultDeviceId(EDataFlow.eCapture, ERole.eCommunications);

        if (!string.IsNullOrEmpty(commsId)
            && !string.Equals(consoleId, commsId, StringComparison.OrdinalIgnoreCase)
            && HasActiveSession(commsId)
            && (string.IsNullOrEmpty(consoleId) || !HasActiveSession(consoleId)))
        {
            return GetEndpointVolumeById(commsId, EDataFlow.eCapture, Loc.Instance.NoActiveMicShort, includeLoudness: false);
        }

        return GetEndpointVolume(EDataFlow.eCapture, ERole.eConsole, Loc.Instance.NoActiveMicShort, includeLoudness: false);
    }

    public void SetMasterVolume(int percent) => SetEndpointVolumeByRole(EDataFlow.eRender, ERole.eConsole, percent);
    public void SetMasterMute(bool muted) => SetEndpointMuteByRole(EDataFlow.eRender, ERole.eConsole, muted);

    public void SetCaptureVolume(string? deviceId, int percent)
    {
        if (IsValidEndpointId(deviceId))
            SetEndpointVolumeById(deviceId!, percent);
        else
            SetEndpointVolumeByRole(EDataFlow.eCapture, ERole.eConsole, percent);
    }

    public void SetCaptureMute(string? deviceId, bool muted)
    {
        if (IsValidEndpointId(deviceId))
            SetEndpointMuteById(deviceId!, muted);
        else
            SetEndpointMuteByRole(EDataFlow.eCapture, ERole.eConsole, muted);
    }

    public float GetEndpointPeakLevel(EDataFlow flow, string? deviceId = null)
    {
        string cacheKey = IsValidEndpointId(deviceId) ? deviceId! : "__default__";

        lock (_meterLock)
        {
            if (_disposed) return 0f;

            ref IAudioMeterInformation? cachedMeter = ref (flow == EDataFlow.eCapture ? ref _captureEndpointMeter : ref _renderEndpointMeter);
            ref string? cachedKey = ref (flow == EDataFlow.eCapture ? ref _captureMeterKey : ref _renderMeterKey);

            if (cachedMeter == null || !string.Equals(cachedKey, cacheKey, StringComparison.OrdinalIgnoreCase))
            {
                ReleaseAcquired(cachedMeter);
                cachedMeter = AcquireEndpointMeter(flow, deviceId);
                cachedKey = cachedMeter != null ? cacheKey : null;
            }

            if (cachedMeter == null)
                return 0f;

            try
            {
                if (cachedMeter.GetPeakValue(out float peak) == 0)
                    return peak;
            }
            catch { }

            ReleaseAcquired(cachedMeter);
            cachedMeter = null;
            cachedKey = null;
            return 0f;
        }
    }

    private IAudioMeterInformation? AcquireEndpointMeter(EDataFlow flow, string? deviceId)
    {
        IMMDevice? device = null;
        if (IsValidEndpointId(deviceId))
        {
            if (_enumerator.GetDevice(deviceId!, out device) != 0)
                device = null;
        }

        if (device == null)
        {
            if (_enumerator.GetDefaultAudioEndpoint(flow, ERole.eConsole, out device) != 0 || device == null)
                return null;
        }

        try
        {
            Guid iid = IID_IAudioMeterInformation;
            if (device.Activate(ref iid, CLSCTX_ALL, IntPtr.Zero, out object obj) == 0 && obj is IAudioMeterInformation meter)
                return meter;
            ReleaseAcquired(obj);
            return null;
        }
        finally
        {
            ReleaseAcquired(device);
        }
    }

    private bool HasActiveSession(string deviceId)
    {
        if (_enumerator.GetDevice(deviceId, out var device) != 0 || device == null)
            return false;

        try
        {
            Guid iid = IID_IAudioSessionManager2;
            if (device.Activate(ref iid, CLSCTX_ALL, IntPtr.Zero, out object mgrObj) != 0 || mgrObj is not IAudioSessionManager2 mgr)
            {
                ReleaseAcquired(mgrObj);
                return false;
            }

            try
            {
                if (mgr.GetSessionEnumerator(out var enumerator) != 0 || enumerator == null)
                    return false;

                try
                {
                    enumerator.GetCount(out int count);
                    for (int i = 0; i < count; i++)
                    {
                        if (enumerator.GetSession(i, out var ctrl) != 0 || ctrl == null)
                            continue;
                        try
                        {
                            if (ctrl.GetState(out AudioSessionState state) == 0 && state == AudioSessionState.Active)
                                return true;
                        }
                        finally
                        {
                            ReleaseAcquired(ctrl);
                        }
                    }
                }
                finally
                {
                    ReleaseAcquired(enumerator);
                }
            }
            finally
            {
                ReleaseAcquired(mgr);
            }
        }
        finally
        {
            ReleaseAcquired(device);
        }

        return false;
    }

    private MasterVolumeInfo GetEndpointVolume(EDataFlow flow, ERole role, string emptyTitle, bool includeLoudness)
    {
        if (_enumerator.GetDefaultAudioEndpoint(flow, role, out var device) != 0 || device == null)
            return new MasterVolumeInfo(null, emptyTitle, 0, true, false, false);

        try
        {
            return ReadVolumeFromDevice(device, flow, includeLoudness);
        }
        finally
        {
            ReleaseAcquired(device);
        }
    }

    private MasterVolumeInfo GetEndpointVolumeById(string deviceId, EDataFlow flow, string emptyTitle, bool includeLoudness)
    {
        if (_enumerator.GetDevice(deviceId, out var device) != 0 || device == null)
            return new MasterVolumeInfo(null, emptyTitle, 0, true, false, false);

        try
        {
            return ReadVolumeFromDevice(device, flow, includeLoudness);
        }
        finally
        {
            ReleaseAcquired(device);
        }
    }

    private MasterVolumeInfo ReadVolumeFromDevice(IMMDevice device, EDataFlow flow, bool includeLoudness)
    {
        device.GetId(out string id);
        var (title, _) = SplitDeviceName(GetFriendlyName(device));
        bool loudnessOn = includeLoudness && flow == EDataFlow.eRender && GetLoudnessEqualization(device, id);

        Guid iid = IID_IAudioEndpointVolume;
        if (device.Activate(ref iid, CLSCTX_ALL, IntPtr.Zero, out object obj) == 0 && obj is IAudioEndpointVolume vol)
        {
            try
            {
                vol.GetMasterVolumeLevelScalar(out float scalar);
                vol.GetMute(out bool muted);
                return new MasterVolumeInfo(id, title, (int)Math.Round(scalar * 100f), muted, true, loudnessOn);
            }
            finally
            {
                ReleaseAcquired(vol);
            }
        }

        ReleaseAcquired(obj);
        return new MasterVolumeInfo(id, title, 0, false, false, loudnessOn);
    }

    private void SetEndpointVolumeByRole(EDataFlow flow, ERole role, int percent)
    {
        if (_enumerator.GetDefaultAudioEndpoint(flow, role, out var device) != 0 || device == null)
            return;

        try
        {
            ApplyVolumeToDevice(device, percent);
        }
        finally
        {
            ReleaseAcquired(device);
        }
    }

    private void SetEndpointVolumeById(string deviceId, int percent)
    {
        if (_enumerator.GetDevice(deviceId, out var device) != 0 || device == null)
            return;

        try
        {
            ApplyVolumeToDevice(device, percent);
        }
        finally
        {
            ReleaseAcquired(device);
        }
    }

    private static void ApplyVolumeToDevice(IMMDevice device, int percent)
    {
        Guid iid = IID_IAudioEndpointVolume;
        if (device.Activate(ref iid, CLSCTX_ALL, IntPtr.Zero, out object obj) != 0 || obj is not IAudioEndpointVolume vol)
        {
            ReleaseAcquired(obj);
            return;
        }

        try
        {
            WriteScalar(vol, percent);
        }
        finally
        {
            ReleaseAcquired(vol);
        }
    }

    private static void WriteScalar(IAudioEndpointVolume vol, int percent)
    {
        float scalar = Math.Clamp(percent, 0, 100) / 100f;
        Guid ctx = Guid.Empty;
        int hr = vol.SetMasterVolumeLevelScalar(scalar, ref ctx);

        bool mismatch = hr != 0
                        || (vol.GetMasterVolumeLevelScalar(out float actual) == 0 && Math.Abs(actual - scalar) > 0.025f);
        if (mismatch)
        {
            if (vol.GetChannelCount(out uint chCount) == 0 && chCount > 0)
            {
                for (uint ch = 0; ch < chCount; ch++)
                    vol.SetChannelVolumeLevelScalar(ch, scalar, ref ctx);
            }

            if (vol.GetMasterVolumeLevelScalar(out float afterCh) == 0 && Math.Abs(afterCh - scalar) > 0.025f
                && vol.GetVolumeRange(out float minDb, out float maxDb, out _) == 0 && maxDb > minDb)
            {
                vol.SetMasterVolumeLevel(minDb + (maxDb - minDb) * scalar, ref ctx);
            }
        }
    }

    private void SetEndpointMuteByRole(EDataFlow flow, ERole role, bool muted)
    {
        if (_enumerator.GetDefaultAudioEndpoint(flow, role, out var device) != 0 || device == null)
            return;

        try
        {
            ApplyMuteToDevice(device, muted);
        }
        finally
        {
            ReleaseAcquired(device);
        }
    }

    private void SetEndpointMuteById(string deviceId, bool muted)
    {
        if (_enumerator.GetDevice(deviceId, out var device) != 0 || device == null)
            return;

        try
        {
            ApplyMuteToDevice(device, muted);
        }
        finally
        {
            ReleaseAcquired(device);
        }
    }

    private static void ApplyMuteToDevice(IMMDevice device, bool muted)
    {
        Guid iid = IID_IAudioEndpointVolume;
        if (device.Activate(ref iid, CLSCTX_ALL, IntPtr.Zero, out object obj) != 0 || obj is not IAudioEndpointVolume vol)
        {
            ReleaseAcquired(obj);
            return;
        }

        try
        {
            Guid ctx = Guid.Empty;
            vol.SetMute(muted, ref ctx);
        }
        finally
        {
            ReleaseAcquired(vol);
        }
    }

    public int AdjustMasterVolume(int deltaPercent)
    {
        if (_enumerator.GetDefaultAudioEndpoint(EDataFlow.eRender, ERole.eConsole, out var device) != 0 || device == null)
            return 0;

        try
        {
            Guid iid = IID_IAudioEndpointVolume;
            if (device.Activate(ref iid, CLSCTX_ALL, IntPtr.Zero, out object obj) == 0 && obj is IAudioEndpointVolume vol)
            {
                try
                {
                    vol.GetMasterVolumeLevelScalar(out float scalar);
                    vol.GetMute(out bool muted);
                    int next = Math.Clamp((int)Math.Round(scalar * 100f) + deltaPercent, 0, 100);
                    Guid ctx = Guid.Empty;
                    vol.SetMasterVolumeLevelScalar(next / 100f, ref ctx);
                    if (muted && deltaPercent > 0 && next > 0)
                        vol.SetMute(false, ref ctx);
                    return next;
                }
                finally
                {
                    ReleaseAcquired(vol);
                }
            }
            ReleaseAcquired(obj);
        }
        finally
        {
            ReleaseAcquired(device);
        }

        return 0;
    }

    public static void PlayTestSound()
    {
        try
        {
            PlaySound(IntPtr.Zero, IntPtr.Zero, 0);
            PlaySound(TestChimeBuffer.Value.Pointer, IntPtr.Zero, SND_MEMORY | SND_ASYNC | SND_NODEFAULT);
        }
        catch { }
    }

    private static byte[] GenerateStereoChimeWav()
    {
        const int sampleRate = 44100;
        const int channels = 2;
        const int bitsPerSample = 16;
        const double durationSec = 0.72;
        int totalSamples = (int)(sampleRate * durationSec);
        int dataBytes = totalSamples * channels * (bitsPerSample / 8);

        using var ms = new MemoryStream(44 + dataBytes);
        using var bw = new BinaryWriter(ms, Encoding.ASCII, leaveOpen: true);

        bw.Write("RIFF".ToCharArray());
        bw.Write(36 + dataBytes);
        bw.Write("WAVE".ToCharArray());
        bw.Write("fmt ".ToCharArray());
        bw.Write(16);
        bw.Write((short)1);
        bw.Write((short)channels);
        bw.Write(sampleRate);
        bw.Write(sampleRate * channels * (bitsPerSample / 8));
        bw.Write((short)(channels * (bitsPerSample / 8)));
        bw.Write((short)bitsPerSample);
        bw.Write("data".ToCharArray());
        bw.Write(dataBytes);

        for (int i = 0; i < totalSamples; i++)
        {
            double t = (double)i / sampleRate;
            double left = 0.0;
            double right = 0.0;

            if (t <= 0.34)
            {
                double env = Math.Sin(Math.Min(1.0, t / 0.015) * Math.PI * 0.5) * Math.Exp(-t * 10.5);
                double tone = Math.Sin(2 * Math.PI * 523.25 * t) * 0.7 + Math.Sin(2 * Math.PI * 1046.5 * t) * 0.25;
                left += tone * env * 0.42;
                right += tone * env * 0.08;
            }

            if (t >= 0.16 && t <= 0.54)
            {
                double lt = t - 0.16;
                double env = Math.Sin(Math.Min(1.0, lt / 0.015) * Math.PI * 0.5) * Math.Exp(-lt * 10.0);
                double tone = Math.Sin(2 * Math.PI * 659.25 * lt) * 0.7 + Math.Sin(2 * Math.PI * 1318.5 * lt) * 0.25;
                left += tone * env * 0.08;
                right += tone * env * 0.42;
            }

            if (t >= 0.32)
            {
                double lt = t - 0.32;
                double env = Math.Sin(Math.Min(1.0, lt / 0.015) * Math.PI * 0.5) * Math.Exp(-lt * 8.5);
                double tone = Math.Sin(2 * Math.PI * 783.99 * lt) * 0.65 + Math.Sin(2 * Math.PI * 1567.98 * lt) * 0.2;
                left += tone * env * 0.32;
                right += tone * env * 0.32;
            }

            short sL = (short)(Math.Clamp(left, -1.0, 1.0) * short.MaxValue);
            short sR = (short)(Math.Clamp(right, -1.0, 1.0) * short.MaxValue);
            bw.Write(sL);
            bw.Write(sR);
        }

        return ms.ToArray();
    }

    private sealed class PinnedWavBuffer
    {
        private readonly GCHandle _handle;
        public IntPtr Pointer { get; }

        public PinnedWavBuffer(byte[] data)
        {
            _handle = GCHandle.Alloc(data, GCHandleType.Pinned);
            Pointer = _handle.AddrOfPinnedObject();
        }

        ~PinnedWavBuffer()
        {
            if (_handle.IsAllocated)
                _handle.Free();
        }
    }

    #endregion

    #region Per-App Volume, Favorite/Hidden Grouping, Cached Peak Meters & Routing

    public AppSessionGroups GetAppSessionGroups(
        IReadOnlyList<AudioDeviceInfo> activeOutputs,
        IReadOnlyCollection<string>? favoriteApps,
        IReadOnlyCollection<string>? hiddenApps,
        IReadOnlyList<string>? appOrder,
        bool cacheMeters = true)
    {
        var byPid = new Dictionary<uint, (string AppKey, string Name, float Volume, bool Muted, bool IsSystem, ImageSource? Icon, bool HasActiveStream, float Peak)>();
        var deviceNameMap = new Dictionary<string, string>(activeOutputs.Count, StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < activeOutputs.Count; i++)
            deviceNameMap[activeOutputs[i].Id] = activeOutputs[i].Title;

        var newMeters = cacheMeters ? new List<(uint Key, IAudioMeterInformation Meter)>(16) : null;

        try
        {
            if (_enumerator.EnumAudioEndpoints(EDataFlow.eRender, DEVICE_STATE_ACTIVE, out var collection) == 0 && collection != null)
            {
                try
                {
                    collection.GetCount(out uint devCount);
                    for (uint d = 0; d < devCount; d++)
                    {
                        if (collection.Item(d, out var device) != 0 || device == null)
                            continue;

                        try
                        {
                            Guid iid = IID_IAudioSessionManager2;
                            if (device.Activate(ref iid, CLSCTX_ALL, IntPtr.Zero, out object mgrObj) != 0 || mgrObj is not IAudioSessionManager2 mgr)
                            {
                                ReleaseAcquired(mgrObj);
                                continue;
                            }

                            try
                            {
                                if (mgr.GetSessionEnumerator(out var enumerator) != 0 || enumerator == null)
                                    continue;

                                try
                                {
                                    enumerator.GetCount(out int sessionCount);
                                    for (int s = 0; s < sessionCount; s++)
                                    {
                                        if (enumerator.GetSession(s, out var ctrl) != 0 || ctrl == null)
                                            continue;

                                        bool ownedByMeterCache = false;
                                        try
                                        {
                                            if (ctrl.GetState(out AudioSessionState state) != 0 || state == AudioSessionState.Expired)
                                                continue;

                                            if (ctrl is not IAudioSessionControl2 ctrl2 || ctrl is not ISimpleAudioVolume simpleVol)
                                                continue;

                                            bool isSystem = ctrl2.IsSystemSoundsSession() == 0;
                                            int pidResult = ctrl2.GetProcessId(out uint pid);

                                            if (!isSystem && (pidResult < 0 || pid == 0))
                                                continue;

                                            uint key = isSystem ? 0u : pid;
                                            if (simpleVol.GetMasterVolume(out float vol) != 0 || simpleVol.GetMute(out bool muted) != 0)
                                                continue;

                                            float peak = 0f;
                                            if (cacheMeters && ctrl is IAudioMeterInformation meter)
                                            {
                                                if (!muted && state == AudioSessionState.Active)
                                                    meter.GetPeakValue(out peak);

                                                // Держим RCW только для живых сессий, чтобы 65мс-таймер не пересоздавал COM-объекты
                                                if (newMeters != null && state == AudioSessionState.Active)
                                                {
                                                    newMeters.Add((key, meter));
                                                    ownedByMeterCache = true;
                                                }
                                            }

                                            if (byPid.TryGetValue(key, out var existing))
                                            {
                                                float maxPeak = Math.Max(existing.Peak, peak);
                                                if (!existing.HasActiveStream && state == AudioSessionState.Active)
                                                    byPid[key] = (existing.AppKey, existing.Name, vol, muted, isSystem, existing.Icon, true, maxPeak);
                                                else
                                                    byPid[key] = (existing.AppKey, existing.Name, existing.Volume, existing.Muted, isSystem, existing.Icon, existing.HasActiveStream, maxPeak);
                                                continue;
                                            }

                                            string appKey;
                                            string name;
                                            ImageSource? icon = null;

                                            if (isSystem)
                                            {
                                                appKey = SystemSoundsAppKey;
                                                name = Loc.Instance.SystemSounds;
                                            }
                                            else
                                            {
                                                ctrl2.GetDisplayName(out string displayName);
                                                (name, appKey, icon) = ResolveProcessInfoCached(pid, displayName);
                                            }

                                            byPid[key] = (appKey, name, vol, muted, isSystem, icon, state == AudioSessionState.Active, peak);
                                        }
                                        finally
                                        {
                                            if (!ownedByMeterCache)
                                                ReleaseAcquired(ctrl);
                                        }
                                    }
                                }
                                finally
                                {
                                    ReleaseAcquired(enumerator);
                                }
                            }
                            finally
                            {
                                ReleaseAcquired(mgr);
                            }
                        }
                        finally
                        {
                            ReleaseAcquired(device);
                        }
                    }
                }
                finally
                {
                    ReleaseAcquired(collection);
                }
            }

            if (newMeters != null)
            {
                lock (_meterLock)
                {
                    if (!_disposed) (_sessionMeters, newMeters) = (newMeters, _sessionMeters);
                }
            }
        }
        finally
        {
            // Replaced meters, or unpublished meters if enumeration failed.
            if (newMeters != null)
                foreach (var entry in newMeters) ReleaseAcquired(entry.Meter);
        }

        PruneProcessCache(byPid);

        var favSet = favoriteApps != null
            ? new HashSet<string>(favoriteApps, StringComparer.OrdinalIgnoreCase)
            : null;
        var hiddenSet = hiddenApps != null
            ? new HashSet<string>(hiddenApps, StringComparer.OrdinalIgnoreCase)
            : null;

        var orderLookup = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        if (appOrder != null)
        {
            for (int i = 0; i < appOrder.Count; i++)
                orderLookup.TryAdd(appOrder[i], i);
        }

        var visible = new List<AppSessionSnapshot>(byPid.Count);
        var hidden = new List<AppSessionSnapshot>();

        foreach (var (pid, item) in byPid)
        {
            string? routedId = item.IsSystem ? null : _audioPolicyConfig.GetPersistedRenderEndpoint(pid);
            string? routedName = null;
            if (!string.IsNullOrEmpty(routedId))
            {
                routedName = deviceNameMap.TryGetValue(routedId, out var friendly)
                    ? friendly
                    : Loc.Instance.DisconnectedRoute;
            }

            bool isFav = favSet?.Contains(item.AppKey) == true;
            bool isHidden = hiddenSet?.Contains(item.AppKey) == true;

            var snapshot = new AppSessionSnapshot(
                pid,
                item.AppKey,
                item.Name,
                (int)Math.Round(item.Volume * 100f),
                item.Muted,
                item.IsSystem,
                isFav,
                isHidden,
                item.Icon,
                routedId,
                routedName,
                item.Peak);

            if (isHidden)
                hidden.Add(snapshot);
            else
                visible.Add(snapshot);
        }

        visible = visible
            .OrderBy(a => orderLookup.TryGetValue(a.AppKey, out int idx) ? idx : int.MaxValue)
            .ThenByDescending(a => a.IsFavorite)
            .ThenBy(a => a.IsSystemSounds)
            .ThenBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase)
            .ToList();

        hidden = hidden
            .OrderBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase)
            .ToList();

        return new AppSessionGroups(visible, hidden);
    }

    public void GetSessionPeakLevels(Dictionary<uint, float> targetPeaks,HashSet<uint>? wanted=null)
    {
        targetPeaks.Clear();

        lock (_meterLock)
        {
            if (_disposed || _sessionMeters.Count == 0)
                return;

            for (int i = 0; i < _sessionMeters.Count; i++)
            {
                var (key, meter) = _sessionMeters[i];
                if (wanted!=null && !wanted.Contains(key)) continue;
                try
                {
                    if (meter.GetPeakValue(out float peak) != 0)
                    {
                        _sessionMeters.RemoveAt(i--);
                        ReleaseAcquired(meter);
                        continue;
                    }
                    if (peak <= 0.001f) continue;

                    if (targetPeaks.TryGetValue(key, out float existing))
                    {
                        if (peak > existing)
                            targetPeaks[key] = peak;
                    }
                    else
                    {
                        targetPeaks[key] = peak;
                    }
                }
                catch
                {
                    _sessionMeters.RemoveAt(i--);
                    ReleaseAcquired(meter);
                }
            }
        }
    }

    public void SetAppVolume(uint pid, bool isSystemSounds, int percent)
    {
        float scalar = Math.Clamp(percent, 0, 100) / 100f;
        ForEachMatchingSession(pid, isSystemSounds, vol =>
        {
            Guid ctx = Guid.Empty;
            vol.SetMasterVolume(scalar, ref ctx);
        });
    }

    public void SetAppMute(uint pid, bool isSystemSounds, bool muted)
    {
        ForEachMatchingSession(pid, isSystemSounds, vol =>
        {
            Guid ctx = Guid.Empty;
            vol.SetMute(muted, ref ctx);
        });
    }

    public void SetAppOutputDevice(uint pid, string? deviceId)
    {
        if (pid == 0) return;
        if (deviceId != null && !IsValidEndpointId(deviceId)) return;
        _audioPolicyConfig.SetPersistedRenderEndpoint(pid, deviceId);
    }

    private void ForEachMatchingSession(uint pid, bool isSystemSounds, Action<ISimpleAudioVolume> action) =>
        VisitSessions(_enumerator, pid, isSystemSounds, action, null);

    private static void VisitSessions(IMMDeviceEnumerator devices, uint pid, bool isSystemSounds,
        Action<ISimpleAudioVolume>? action, List<ISimpleAudioVolume>? retained,
        Action<uint,AudioSessionState,ISimpleAudioVolume>? inspect=null)
    {
        if (devices.EnumAudioEndpoints(EDataFlow.eRender, DEVICE_STATE_ACTIVE, out var collection) != 0 || collection == null)
            return;

        try
        {
            collection.GetCount(out uint devCount);
            for (uint d = 0; d < devCount; d++)
            {
                if (collection.Item(d, out var device) != 0 || device == null)
                    continue;

                try
                {
                    Guid iid = IID_IAudioSessionManager2;
                    if (device.Activate(ref iid, CLSCTX_ALL, IntPtr.Zero, out object mgrObj) != 0 || mgrObj is not IAudioSessionManager2 mgr)
                    {
                        ReleaseAcquired(mgrObj);
                        continue;
                    }

                    try
                    {
                        if (mgr.GetSessionEnumerator(out var enumerator) != 0 || enumerator == null)
                            continue;

                        try
                        {
                            enumerator.GetCount(out int sessionCount);
                            for (int s = 0; s < sessionCount; s++)
                            {
                                if (enumerator.GetSession(s, out var ctrl) != 0 || ctrl == null)
                                    continue;

                                bool transferred = false;
                                try
                                {
                                    if (ctrl is not IAudioSessionControl2 ctrl2 || ctrl is not ISimpleAudioVolume simpleVol)
                                        continue;

                                    if (ctrl.GetState(out AudioSessionState state) != 0 || state == AudioSessionState.Expired)
                                        continue;
                                    bool isSys = ctrl2.IsSystemSoundsSession() == 0;
                                    int pidResult = ctrl2.GetProcessId(out uint sessionPid);
                                    if (!isSys && (pidResult < 0 || sessionPid == 0))
                                        continue;

                                    if (inspect!=null)
                                    {
                                        if (!isSys && pidResult==0) inspect(sessionPid,state,simpleVol);
                                        continue;
                                    }
                                    if ((isSystemSounds && isSys) || (!isSystemSounds && !isSys && sessionPid == pid))
                                    {
                                        if (retained != null)
                                        {
                                            retained.Add(simpleVol);
                                            transferred = true;
                                        }
                                        else action?.Invoke(simpleVol);
                                    }
                                }
                                finally
                                {
                                    if (!transferred) ReleaseAcquired(ctrl);
                                }
                            }
                        }
                        finally
                        {
                            ReleaseAcquired(enumerator);
                        }
                    }
                    finally
                    {
                        ReleaseAcquired(mgr);
                    }
                }
                finally
                {
                    ReleaseAcquired(device);
                }
            }
        }
        finally
        {
            ReleaseAcquired(collection);
        }
    }

    // A burst of slider input uses its own enumerator and caches the current target.
    private sealed class SliderWriter : VolumeQueue.IWriter
    {
        private readonly IMMDeviceEnumerator _devices = (IMMDeviceEnumerator)new MMDeviceEnumerator();
        private readonly List<ISimpleAudioVolume> _sessions = new();
        private IAudioEndpointVolume? _endpoint;
        private VolumeTarget? _current;
        private long _openedAt;

        public void Write(VolumeTarget target, int percent)
        {
            if (_current != target || Environment.TickCount64 - _openedAt >= 850)
            {
                Reset();
                if (target.EndpointId is string id)
                {
                    if (_devices.GetDevice(id, out var device) != 0 || device == null) return;
                    try
                    {
                        var iid = IID_IAudioEndpointVolume;
                        if (device.Activate(ref iid, CLSCTX_ALL, IntPtr.Zero, out object obj) != 0
                            || obj is not IAudioEndpointVolume volume)
                        {
                            ReleaseAcquired(obj);
                            return;
                        }
                        _endpoint = volume;
                    }
                    finally { ReleaseAcquired(device); }
                }
                else
                {
                    if (target.MediaSource!=null && !MatchesSource(target.ProcessId,target.MediaSource,out _)) return;
                    VisitSessions(_devices, target.ProcessId, target.SystemSounds, null, _sessions);
                    if (_sessions.Count == 0) return;
                }
                _current = target;
                _openedAt = Environment.TickCount64;
            }

            if (_endpoint != null)
            {
                WriteScalar(_endpoint, percent);
                // A disconnected endpoint must not remain cached for the next write.
                if (_endpoint.GetMasterVolumeLevelScalar(out _) < 0) Reset();
            }
            Guid context = Guid.Empty;
            foreach (var session in _sessions)
                if (session.SetMasterVolume(percent / 100f, ref context) < 0) _current = null;
        }

        private void Reset()
        {
            _current = null;
            ReleaseAcquired(_endpoint);
            _endpoint = null;
            foreach (var session in _sessions) ReleaseAcquired(session);
            _sessions.Clear();
        }

        public void Dispose()
        {
            Reset();
            ReleaseAcquired(_devices);
        }
    }

    #endregion

    #region Helpers & Cache Management

    private readonly record struct CachedProcessInfo(string Name, string AppKey, ImageSource? Icon);

    // Caller holds _cacheLock. Evict one entry only; no ordering guarantee is required.
    private static void StoreBounded<TKey, TValue>(Dictionary<TKey, TValue> cache,
        TKey key, TValue value, int capacity) where TKey : notnull
    {
        if (!cache.ContainsKey(key) && cache.Count >= capacity)
        {
            TKey victim = cache.Keys.First();
            cache.Remove(victim);
        }
        cache[key] = value;
    }


    private static bool IsSafeLocalPath(string? path) =>
        !string.IsNullOrWhiteSpace(path)
        && Path.IsPathFullyQualified(path)
        && !path.StartsWith(@"\\", StringComparison.Ordinal);

    private (string Name, string AppKey, ImageSource? Icon) ResolveProcessInfoCached(uint pid, string? sessionDisplayName)
    {
        lock (_cacheLock)
        {
            if (_processCache.TryGetValue(pid, out var cached))
                return (cached.Name, cached.AppKey, cached.Icon);
        }

        string? exePath = TryGetProcessPath(pid);
        bool localPath = IsSafeLocalPath(exePath);
        ImageSource? icon = localPath ? GetCachedIcon(exePath!) : null;

        string? name = null;
        string? appKey = localPath ? Path.GetFileNameWithoutExtension(exePath) : null;

        if (!string.IsNullOrWhiteSpace(sessionDisplayName) && !sessionDisplayName.StartsWith('@'))
            name = sessionDisplayName.Trim();

        if (string.IsNullOrWhiteSpace(name) && localPath)
        {
            try
            {
                var info = FileVersionInfo.GetVersionInfo(exePath!);
                if (!string.IsNullOrWhiteSpace(info.FileDescription))
                    name = info.FileDescription.Trim();
                else if (!string.IsNullOrWhiteSpace(info.ProductName))
                    name = info.ProductName.Trim();
            }
            catch { }

            if (string.IsNullOrWhiteSpace(name))
                name = appKey;
        }

        if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(appKey))
        {
            try
            {
                using var proc = Process.GetProcessById((int)pid);
                if (string.IsNullOrWhiteSpace(name)) name = proc.ProcessName;
                if (string.IsNullOrWhiteSpace(appKey)) appKey = proc.ProcessName;
            }
            catch
            {
                if (string.IsNullOrWhiteSpace(name)) name = $"{Loc.Instance.ProcessPrefix} {pid}";
            }
        }

        name ??= $"{Loc.Instance.ProcessPrefix} {pid}";
        if (name.Length > 1 && char.IsLower(name[0]))
            name = char.ToUpper(name[0]) + name[1..];

        string normalizedKey = (string.IsNullOrWhiteSpace(appKey) ? name : appKey).Trim().ToLowerInvariant();
        if (normalizedKey.Length > 96)
            normalizedKey = normalizedKey[..96];

        lock (_cacheLock)
        {
            StoreBounded(_processCache, pid, new CachedProcessInfo(name, normalizedKey, icon), MaxProcessCacheEntries);
        }

        return (name, normalizedKey, icon);
    }

    private void PruneProcessCache<TValue>(Dictionary<uint, TValue> activePids)
    {
        lock (_cacheLock)
        {
            if (_processCache.Count == 0) return;

            List<uint>? toRemove = null;
            foreach (uint pid in _processCache.Keys)
            {
                if (!activePids.ContainsKey(pid))
                {
                    toRemove ??= new List<uint>();
                    toRemove.Add(pid);
                }
            }

            if (toRemove != null)
            {
                for (int i = 0; i < toRemove.Count; i++)
                    _processCache.Remove(toRemove[i]);
            }
        }
    }

    private ImageSource? GetCachedIcon(string exePath)
    {
        lock (_cacheLock)
        {
            if (_iconCache.TryGetValue(exePath, out var cached))
                return cached;
        }

        ImageSource? icon = null;
        try
        {
            var shfi = new SHFILEINFO();
            IntPtr res = SHGetFileInfo(exePath, 0, ref shfi, (uint)Marshal.SizeOf(shfi), SHGFI_ICON | SHGFI_SMALLICON);
            if (res != IntPtr.Zero && shfi.hIcon != IntPtr.Zero)
            {
                try
                {
                    var bmp = Imaging.CreateBitmapSourceFromHIcon(
                        shfi.hIcon,
                        Int32Rect.Empty,
                        BitmapSizeOptions.FromWidthAndHeight(16, 16));
                    bmp.Freeze();
                    icon = bmp;
                }
                finally
                {
                    DestroyIcon(shfi.hIcon);
                }
            }
        }
        catch { }

        lock (_cacheLock)
        {
            StoreBounded(_iconCache, exePath, icon, MaxIconCacheEntries);
        }

        return icon;
    }

    private static string? TryGetProcessPath(uint pid)
    {
        IntPtr handle = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
        if (handle == IntPtr.Zero) return null;

        try
        {
            var sb = new StringBuilder(1024);
            int size = sb.Capacity;
            return QueryFullProcessImageName(handle, 0, sb, ref size) ? sb.ToString() : null;
        }
        finally
        {
            CloseHandle(handle);
        }
    }

    private string? GetDefaultDeviceId(EDataFlow flow, ERole role)
    {
        if (_enumerator.GetDefaultAudioEndpoint(flow, role, out var device) != 0 || device == null)
            return null;

        try
        {
            device.GetId(out string id);
            return id;
        }
        finally
        {
            ReleaseAcquired(device);
        }
    }

    private static string GetFriendlyName(IMMDevice device)
    {
        if (device.OpenPropertyStore(STGM_READ, out var store) != 0 || store == null)
            return Loc.Instance.UnknownDevice;

        try
        {
            var key = PKEY_Device_FriendlyName;
            if (store.GetValue(ref key, out var pv) != 0)
                return Loc.Instance.UnknownDevice;

            try
            {
                return pv.vt == VT_LPWSTR && pv.pwszVal != IntPtr.Zero
                    ? Marshal.PtrToStringUni(pv.pwszVal) ?? Loc.Instance.UnknownDevice
                    : Loc.Instance.UnknownDevice;
            }
            finally
            {
                PropVariantClear(ref pv);
            }
        }
        finally
        {
            ReleaseAcquired(store);
        }
    }

    private static (string Title, string Subtitle) SplitDeviceName(string fullName)
    {
        int open = fullName.LastIndexOf('(');
        int close = fullName.LastIndexOf(')');
        if (open > 0 && close == fullName.Length - 1 && close > open + 1)
            return (fullName[..open].Trim(), fullName[(open + 1)..close].Trim());

        return (fullName, string.Empty);
    }

    // Balance a single COM acquisition. Multiple queries can return the same RCW.
    private static void ReleaseAcquired(object? comObj)
    {
        if (comObj == null) return;
        try
        {
            if (Marshal.IsComObject(comObj))
                Marshal.ReleaseComObject(comObj);
        }
        catch { }
    }

    public void Dispose()
    {
        lock (_policyLock)
        {
            if (_disposed) return;
            _disposed = true;

            try { _enumerator.UnregisterEndpointNotificationCallback(_notificationClient); } catch { }
            ReleaseAcquired(_policyConfigCom);
            ReleaseAcquired(_enumerator);
        }

        _volume.Dispose();
        ReleaseMeterCache();
        _audioPolicyConfig.Dispose();

        lock (_cacheLock)
        {
            _iconCache.Clear();
            _processCache.Clear();
            _fxGuidCache.Clear();
        }
    }

    #endregion

    private sealed class NotificationClient(Action onChange) : IMMNotificationClient
    {
        public void OnDeviceStateChanged(string deviceId, uint newState) => onChange();
        public void OnDeviceAdded(string pwstrDeviceId) => onChange();
        public void OnDeviceRemoved(string deviceId) => onChange();
        public void OnDefaultDeviceChanged(EDataFlow flow, ERole role, string defaultDeviceId) => onChange();
        public void OnPropertyValueChanged(string pwstrDeviceId, PROPERTYKEY key) => onChange();
    }

    #region Win32 P/Invoke

    private const uint PROCESS_QUERY_LIMITED_INFORMATION = 0x1000;
    private const uint SHGFI_ICON = 0x000000100;
    private const uint SHGFI_SMALLICON = 0x000000001;
    private const uint SND_ASYNC = 0x0001;
    private const uint SND_NODEFAULT = 0x0002;
    private const uint SND_MEMORY = 0x0004;

    [DllImport("winmm.dll", SetLastError = true)]
    private static extern bool PlaySound(IntPtr pszSound, IntPtr hmod, uint fdwSound);

    [DllImport("ole32.dll")]
    private static extern int PropVariantClear(ref PROPVARIANT pvar);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr OpenProcess(uint dwDesiredAccess, bool bInheritHandle, uint dwProcessId);

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool QueryFullProcessImageName(IntPtr hProcess, int dwFlags, StringBuilder lpExeName, ref int lpdwSize);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool CloseHandle(IntPtr hObject);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr SHGetFileInfo(string pszPath, uint dwFileAttributes, ref SHFILEINFO psfi, uint cbSizeFileInfo, uint uFlags);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool DestroyIcon(IntPtr hIcon);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct SHFILEINFO
    {
        public IntPtr hIcon;
        public int iIcon;
        public uint dwAttributes;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)]
        public string szDisplayName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 80)]
        public string szTypeName;
    }

    #endregion
}

#region Per-App Audio Routing (IAudioPolicyConfigFactory)

internal sealed class AudioPolicyConfigClient : IDisposable
{
    private const string ClassName = "Windows.Media.Internal.AudioPolicyConfig";
    private const string DevInterfaceAudioRender = "{e6327cad-dcec-4949-ae8a-991e976a79d2}";

    private static readonly Guid IID_21H2 = new("ab3d4648-e242-459f-b02f-541c70306324");
    private static readonly Guid IID_Downlevel = new("2a59116d-6c4f-45e0-a74f-707e3fef9258");

    private IAudioPolicyConfigFactory21H2? _factory21H2;
    private IAudioPolicyConfigFactoryDownlevel? _factoryDownlevel;

    public AudioPolicyConfigClient()
    {
        if (WindowsCreateString(ClassName, (uint)ClassName.Length, out IntPtr hClass) != 0)
            return;

        try
        {
            Guid iid = IID_21H2;
            if (RoGetActivationFactory(hClass, ref iid, out IntPtr ptr) == 0 && ptr != IntPtr.Zero)
            {
                object obj;
                try { obj = Marshal.GetObjectForIUnknown(ptr); }
                finally { Marshal.Release(ptr); }
                _factory21H2 = obj as IAudioPolicyConfigFactory21H2;
                return;
            }

            iid = IID_Downlevel;
            if (RoGetActivationFactory(hClass, ref iid, out ptr) == 0 && ptr != IntPtr.Zero)
            {
                object obj;
                try { obj = Marshal.GetObjectForIUnknown(ptr); }
                finally { Marshal.Release(ptr); }
                _factoryDownlevel = obj as IAudioPolicyConfigFactoryDownlevel;
            }
        }
        catch { }
        finally
        {
            WindowsDeleteString(hClass);
        }
    }

    public string? GetPersistedRenderEndpoint(uint processId)
    {
        IntPtr hstr = IntPtr.Zero;
        int hr = -1;

        if (_factory21H2 != null)
            hr = _factory21H2.GetPersistedDefaultAudioEndpoint(processId, EDataFlow.eRender, ERole.eMultimedia, out hstr);
        else if (_factoryDownlevel != null)
            hr = _factoryDownlevel.GetPersistedDefaultAudioEndpoint(processId, EDataFlow.eRender, ERole.eMultimedia, out hstr);

        if (hr != 0 || hstr == IntPtr.Zero)
        {
            if (hstr != IntPtr.Zero) WindowsDeleteString(hstr);
            return null;
        }

        try
        {
            IntPtr rawPtr = WindowsGetStringRawBuffer(hstr, out uint length);
            if (rawPtr == IntPtr.Zero || length == 0)
                return null;

            string packed = Marshal.PtrToStringUni(rawPtr, (int)length);
            return UnpackDeviceId(packed);
        }
        finally
        {
            WindowsDeleteString(hstr);
        }
    }

    public void SetPersistedRenderEndpoint(uint processId, string? deviceId)
    {
        IntPtr hstr = IntPtr.Zero;
        try
        {
            if (!string.IsNullOrEmpty(deviceId))
            {
                string packed = PackDeviceId(deviceId);
                if (WindowsCreateString(packed, (uint)packed.Length, out hstr) != 0)
                    return;
            }

            if (_factory21H2 != null)
            {
                _factory21H2.SetPersistedDefaultAudioEndpoint(processId, EDataFlow.eRender, ERole.eMultimedia, hstr);
                _factory21H2.SetPersistedDefaultAudioEndpoint(processId, EDataFlow.eRender, ERole.eConsole, hstr);
                _factory21H2.SetPersistedDefaultAudioEndpoint(processId, EDataFlow.eRender, ERole.eCommunications, hstr);
            }
            else if (_factoryDownlevel != null)
            {
                _factoryDownlevel.SetPersistedDefaultAudioEndpoint(processId, EDataFlow.eRender, ERole.eMultimedia, hstr);
                _factoryDownlevel.SetPersistedDefaultAudioEndpoint(processId, EDataFlow.eRender, ERole.eConsole, hstr);
                _factoryDownlevel.SetPersistedDefaultAudioEndpoint(processId, EDataFlow.eRender, ERole.eCommunications, hstr);
            }
        }
        finally
        {
            if (hstr != IntPtr.Zero)
                WindowsDeleteString(hstr);
        }
    }

    private static string PackDeviceId(string deviceId) => $"\\\\?\\SWD#MMDEVAPI#{deviceId}#{DevInterfaceAudioRender}";

    private static string? UnpackDeviceId(string packed)
    {
        var parts = packed.Split('#');
        return parts.Length >= 3 && !string.IsNullOrWhiteSpace(parts[2]) ? parts[2] : null;
    }

    public void Dispose()
    {
        if (_factory21H2 != null) { try { Marshal.ReleaseComObject(_factory21H2); } catch { } }
        if (_factoryDownlevel != null) { try { Marshal.ReleaseComObject(_factoryDownlevel); } catch { } }
        _factory21H2 = null;
        _factoryDownlevel = null;
    }

    [DllImport("combase.dll", PreserveSig = true)]
    private static extern int RoGetActivationFactory(IntPtr activatableClassId, ref Guid iid, out IntPtr factory);

    [DllImport("combase.dll", PreserveSig = true)]
    private static extern int WindowsCreateString([MarshalAs(UnmanagedType.LPWStr)] string sourceString, uint length, out IntPtr hstring);

    [DllImport("combase.dll", PreserveSig = true)]
    private static extern int WindowsDeleteString(IntPtr hstring);

    [DllImport("combase.dll", PreserveSig = true)]
    private static extern IntPtr WindowsGetStringRawBuffer(IntPtr hstring, out uint length);
}

#endregion

#region COM Interfaces

[StructLayout(LayoutKind.Sequential)]
internal struct PROPERTYKEY
{
    public Guid fmtid;
    public uint pid;
}

[StructLayout(LayoutKind.Explicit, Size = 24)]
internal struct PROPVARIANT
{
    [FieldOffset(0)] public ushort vt;
    [FieldOffset(2)] public ushort wReserved1;
    [FieldOffset(4)] public ushort wReserved2;
    [FieldOffset(6)] public ushort wReserved3;
    [FieldOffset(8)] public IntPtr pwszVal;
    [FieldOffset(8)] public short boolVal;
    [FieldOffset(8)] public uint uintVal;
    [FieldOffset(16)] public long padding;
}

[ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")]
internal class MMDeviceEnumerator { }

[ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6")]
[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IMMDeviceEnumerator
{
    [PreserveSig] int EnumAudioEndpoints(EDataFlow dataFlow, uint dwStateMask, out IMMDeviceCollection ppDevices);
    [PreserveSig] int GetDefaultAudioEndpoint(EDataFlow dataFlow, ERole role, out IMMDevice ppEndpoint);
    [PreserveSig] int GetDevice([MarshalAs(UnmanagedType.LPWStr)] string pwstrId, out IMMDevice ppDevice);
    [PreserveSig] int RegisterEndpointNotificationCallback(IMMNotificationClient pClient);
    [PreserveSig] int UnregisterEndpointNotificationCallback(IMMNotificationClient pClient);
}

[ComImport, Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E")]
[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IMMDeviceCollection
{
    [PreserveSig] int GetCount(out uint pcDevices);
    [PreserveSig] int Item(uint nDevice, out IMMDevice ppDevice);
}

[ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F")]
[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IMMDevice
{
    [PreserveSig] int Activate(ref Guid iid, uint dwClsCtx, IntPtr pActivationParams, [MarshalAs(UnmanagedType.IUnknown)] out object ppInterface);
    [PreserveSig] int OpenPropertyStore(uint stgmAccess, out IPropertyStore ppProperties);
    [PreserveSig] int GetId([MarshalAs(UnmanagedType.LPWStr)] out string ppstrId);
    [PreserveSig] int GetState(out uint pdwState);
}

[ComImport, Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99")]
[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IPropertyStore
{
    [PreserveSig] int GetCount(out uint cProps);
    [PreserveSig] int GetAt(uint iProp, out PROPERTYKEY pkey);
    [PreserveSig] int GetValue(ref PROPERTYKEY key, out PROPVARIANT pv);
    [PreserveSig] int SetValue(ref PROPERTYKEY key, ref PROPVARIANT pv);
    [PreserveSig] int Commit();
}

[ComImport, Guid("302ae7f9-d7e0-43e4-971b-1f8293613d2a")]
[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IAudioSystemEffectsPropertyStore
{
    [PreserveSig] int OpenDefaultPropertyStore(uint stgmAccess, out IPropertyStore propStore);
    [PreserveSig] int OpenUserPropertyStore(uint stgmAccess, out IPropertyStore propStore);
    [PreserveSig] int OpenVolatilePropertyStore(uint stgmAccess, out IPropertyStore propStore);
    [PreserveSig] int ResetUserPropertyStore();
    [PreserveSig] int ResetVolatilePropertyStore();
    [PreserveSig] int RegisterPropertyChangeNotification(IntPtr callback);
    [PreserveSig] int UnregisterPropertyChangeNotification(IntPtr callback);
}

[ComImport, Guid("7991EEC9-7E89-4D85-8390-6C703CEC60C0")]
[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IMMNotificationClient
{
    void OnDeviceStateChanged([MarshalAs(UnmanagedType.LPWStr)] string deviceId, uint newState);
    void OnDeviceAdded([MarshalAs(UnmanagedType.LPWStr)] string pwstrDeviceId);
    void OnDeviceRemoved([MarshalAs(UnmanagedType.LPWStr)] string deviceId);
    void OnDefaultDeviceChanged(EDataFlow flow, ERole role, [MarshalAs(UnmanagedType.LPWStr)] string defaultDeviceId);
    void OnPropertyValueChanged([MarshalAs(UnmanagedType.LPWStr)] string pwstrDeviceId, PROPERTYKEY key);
}

[ComImport, Guid("870af99c-171d-4f9e-af0d-e63df40c2bc9")]
internal class PolicyConfigClient { }

[ComImport, Guid("f8679f50-850a-41cf-9c72-430f290290c8")]
[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IPolicyConfig
{
    [PreserveSig] int GetMixFormat([MarshalAs(UnmanagedType.LPWStr)] string pszDeviceName, out IntPtr ppFormat);
    [PreserveSig] int GetDeviceFormat([MarshalAs(UnmanagedType.LPWStr)] string pszDeviceName, int bDefault, out IntPtr ppFormat);
    [PreserveSig] int ResetDeviceFormat([MarshalAs(UnmanagedType.LPWStr)] string pszDeviceName);
    [PreserveSig] int SetDeviceFormat([MarshalAs(UnmanagedType.LPWStr)] string pszDeviceName, IntPtr pEndpointFormat, IntPtr mixFormat);
    [PreserveSig] int GetProcessingPeriod([MarshalAs(UnmanagedType.LPWStr)] string pszDeviceName, int bDefault, out long pmftDefaultPeriod, out long pmftMinimumPeriod);
    [PreserveSig] int SetProcessingPeriod([MarshalAs(UnmanagedType.LPWStr)] string pszDeviceName, ref long pmftPeriod);
    [PreserveSig] int GetShareMode([MarshalAs(UnmanagedType.LPWStr)] string pszDeviceName, out IntPtr pMode);
    [PreserveSig] int SetShareMode([MarshalAs(UnmanagedType.LPWStr)] string pszDeviceName, IntPtr mode);
    [PreserveSig] int GetPropertyValue([MarshalAs(UnmanagedType.LPWStr)] string pszDeviceName, int bFxStore, ref PROPERTYKEY key, out PROPVARIANT pv);
    [PreserveSig] int SetPropertyValue([MarshalAs(UnmanagedType.LPWStr)] string pszDeviceName, int bFxStore, ref PROPERTYKEY key, ref PROPVARIANT pv);
    [PreserveSig] int SetDefaultEndpoint([MarshalAs(UnmanagedType.LPWStr)] string pszDeviceName, ERole role);
    [PreserveSig] int SetEndpointVisibility([MarshalAs(UnmanagedType.LPWStr)] string pszDeviceName, int bVisible);
}

[ComImport, Guid("568b9108-44bf-40b4-9006-86afe5b5a620")]
[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IPolicyConfigVista
{
    [PreserveSig] int GetMixFormat([MarshalAs(UnmanagedType.LPWStr)] string pszDeviceName, out IntPtr ppFormat);
    [PreserveSig] int GetDeviceFormat([MarshalAs(UnmanagedType.LPWStr)] string pszDeviceName, int bDefault, out IntPtr ppFormat);
    [PreserveSig] int SetDeviceFormat([MarshalAs(UnmanagedType.LPWStr)] string pszDeviceName, IntPtr pEndpointFormat, IntPtr mixFormat);
    [PreserveSig] int GetProcessingPeriod([MarshalAs(UnmanagedType.LPWStr)] string pszDeviceName, int bDefault, out long pmftDefaultPeriod, out long pmftMinimumPeriod);
    [PreserveSig] int SetProcessingPeriod([MarshalAs(UnmanagedType.LPWStr)] string pszDeviceName, ref long pmftPeriod);
    [PreserveSig] int GetShareMode([MarshalAs(UnmanagedType.LPWStr)] string pszDeviceName, out IntPtr pMode);
    [PreserveSig] int SetShareMode([MarshalAs(UnmanagedType.LPWStr)] string pszDeviceName, IntPtr mode);
    [PreserveSig] int GetPropertyValue([MarshalAs(UnmanagedType.LPWStr)] string pszDeviceName, ref PROPERTYKEY key, out PROPVARIANT pv);
    [PreserveSig] int SetPropertyValue([MarshalAs(UnmanagedType.LPWStr)] string pszDeviceName, ref PROPERTYKEY key, ref PROPVARIANT pv);
    [PreserveSig] int SetDefaultEndpoint([MarshalAs(UnmanagedType.LPWStr)] string pszDeviceName, ERole role);
    [PreserveSig] int SetEndpointVisibility([MarshalAs(UnmanagedType.LPWStr)] string pszDeviceName, int bVisible);
}

[ComImport, Guid("5CDF2C82-841E-4546-9722-0CF74078229A")]
[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IAudioEndpointVolume
{
    [PreserveSig] int RegisterControlChangeNotify(IntPtr pNotify);
    [PreserveSig] int UnregisterControlChangeNotify(IntPtr pNotify);
    [PreserveSig] int GetChannelCount(out uint pnChannelCount);
    [PreserveSig] int SetMasterVolumeLevel(float fLevelDB, ref Guid pguidEventContext);
    [PreserveSig] int SetMasterVolumeLevelScalar(float fLevel, ref Guid pguidEventContext);
    [PreserveSig] int GetMasterVolumeLevel(out float pfLevelDB);
    [PreserveSig] int GetMasterVolumeLevelScalar(out float pfLevel);
    [PreserveSig] int SetChannelVolumeLevel(uint nChannel, float fLevelDB, ref Guid pguidEventContext);
    [PreserveSig] int SetChannelVolumeLevelScalar(uint nChannel, float fLevel, ref Guid pguidEventContext);
    [PreserveSig] int GetChannelVolumeLevel(uint nChannel, out float pfLevelDB);
    [PreserveSig] int GetChannelVolumeLevelScalar(uint nChannel, out float pfLevel);
    [PreserveSig] int SetMute([MarshalAs(UnmanagedType.Bool)] bool bMute, ref Guid pguidEventContext);
    [PreserveSig] int GetMute([MarshalAs(UnmanagedType.Bool)] out bool pbMute);
    [PreserveSig] int GetVolumeStepInfo(out uint pnStep, out uint pnStepCount);
    [PreserveSig] int VolumeStepUp(ref Guid pguidEventContext);
    [PreserveSig] int VolumeStepDown(ref Guid pguidEventContext);
    [PreserveSig] int QueryHardwareSupport(out uint pdwHardwareSupportMask);
    [PreserveSig] int GetVolumeRange(out float pflVolumeMindB, out float pflVolumeMaxdB, out float pflVolumeIncrementdB);
}

[ComImport, Guid("C02216F6-8C67-4B5B-9D00-D008E73E0064")]
[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IAudioMeterInformation
{
    [PreserveSig] int GetPeakValue(out float pfPeak);
    [PreserveSig] int GetMeteringChannelCount(out uint pnChannelCount);
    [PreserveSig] int GetChannelsPeakValues(uint u32ChannelCount, [Out, MarshalAs(UnmanagedType.LPArray, SizeParamIndex = 0)] float[] afPeakValues);
    [PreserveSig] int QueryHardwareSupport(out uint pdwHardwareSupportMask);
}

[ComImport, Guid("77AA99A0-1BD6-484F-8BC7-2C654C9A9B6F")]
[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IAudioSessionManager2
{
    [PreserveSig] int GetAudioSessionControl(IntPtr audioSessionGuid, uint streamFlags, out IntPtr sessionControl);
    [PreserveSig] int GetSimpleAudioVolume(IntPtr audioSessionGuid, uint streamFlags, out ISimpleAudioVolume audioVolume);
    [PreserveSig] int GetSessionEnumerator(out IAudioSessionEnumerator sessionEnum);
    [PreserveSig] int RegisterSessionNotification(IntPtr sessionNotification);
    [PreserveSig] int UnregisterSessionNotification(IntPtr sessionNotification);
    [PreserveSig] int RegisterDuckNotification([MarshalAs(UnmanagedType.LPWStr)] string sessionId, IntPtr duckNotification);
    [PreserveSig] int UnregisterDuckNotification(IntPtr duckNotification);
}

[ComImport, Guid("E2F5BB11-0570-40CA-ACDD-3AA01277DEE8")]
[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IAudioSessionEnumerator
{
    [PreserveSig] int GetCount(out int sessionCount);
    [PreserveSig] int GetSession(int sessionCount, out IAudioSessionControl session);
}

[ComImport, Guid("F4B1A599-7266-4319-A8CA-E70ACB11E8CD")]
[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IAudioSessionControl
{
    [PreserveSig] int GetState(out AudioSessionState pRetVal);
    [PreserveSig] int GetDisplayName([MarshalAs(UnmanagedType.LPWStr)] out string pRetVal);
    [PreserveSig] int SetDisplayName([MarshalAs(UnmanagedType.LPWStr)] string value, ref Guid eventContext);
    [PreserveSig] int GetIconPath([MarshalAs(UnmanagedType.LPWStr)] out string pRetVal);
    [PreserveSig] int SetIconPath([MarshalAs(UnmanagedType.LPWStr)] string value, ref Guid eventContext);
    [PreserveSig] int GetGroupingParam(out Guid pRetVal);
    [PreserveSig] int SetGroupingParam(ref Guid @override, ref Guid eventContext);
    [PreserveSig] int RegisterAudioSessionNotification(IntPtr newNotifications);
    [PreserveSig] int UnregisterAudioSessionNotification(IntPtr newNotifications);
}

[ComImport, Guid("BFB7FF88-7239-4FC9-8FA2-07C950BE9C6D")]
[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IAudioSessionControl2
{
    [PreserveSig] int GetState(out AudioSessionState pRetVal);
    [PreserveSig] int GetDisplayName([MarshalAs(UnmanagedType.LPWStr)] out string pRetVal);
    [PreserveSig] int SetDisplayName([MarshalAs(UnmanagedType.LPWStr)] string value, ref Guid eventContext);
    [PreserveSig] int GetIconPath([MarshalAs(UnmanagedType.LPWStr)] out string pRetVal);
    [PreserveSig] int SetIconPath([MarshalAs(UnmanagedType.LPWStr)] string value, ref Guid eventContext);
    [PreserveSig] int GetGroupingParam(out Guid pRetVal);
    [PreserveSig] int SetGroupingParam(ref Guid @override, ref Guid eventContext);
    [PreserveSig] int RegisterAudioSessionNotification(IntPtr newNotifications);
    [PreserveSig] int UnregisterAudioSessionNotification(IntPtr newNotifications);
    [PreserveSig] int GetSessionIdentifier([MarshalAs(UnmanagedType.LPWStr)] out string pRetVal);
    [PreserveSig] int GetSessionInstanceIdentifier([MarshalAs(UnmanagedType.LPWStr)] out string pRetVal);
    [PreserveSig] int GetProcessId(out uint pRetVal);
    [PreserveSig] int IsSystemSoundsSession();
    [PreserveSig] int SetDuckingPreference([MarshalAs(UnmanagedType.Bool)] bool optOut);
}

[ComImport, Guid("87CE5498-68D6-44E5-9215-6DA47EF883D8")]
[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface ISimpleAudioVolume
{
    [PreserveSig] int SetMasterVolume(float fLevel, ref Guid eventContext);
    [PreserveSig] int GetMasterVolume(out float pfLevel);
    [PreserveSig] int SetMute([MarshalAs(UnmanagedType.Bool)] bool bMute, ref Guid eventContext);
    [PreserveSig] int GetMute([MarshalAs(UnmanagedType.Bool)] out bool pbMute);
}

[ComImport, Guid("ab3d4648-e242-459f-b02f-541c70306324")]
[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IAudioPolicyConfigFactory21H2
{
    [PreserveSig] int GetIids(out uint iidCount, out IntPtr iids);
    [PreserveSig] int GetRuntimeClassName(out IntPtr className);
    [PreserveSig] int GetTrustLevel(out int trustLevel);
    [PreserveSig] int __incomplete__01();
    [PreserveSig] int __incomplete__02();
    [PreserveSig] int __incomplete__03();
    [PreserveSig] int __incomplete__04();
    [PreserveSig] int __incomplete__05();
    [PreserveSig] int __incomplete__06();
    [PreserveSig] int __incomplete__07();
    [PreserveSig] int __incomplete__08();
    [PreserveSig] int __incomplete__09();
    [PreserveSig] int __incomplete__10();
    [PreserveSig] int __incomplete__11();
    [PreserveSig] int __incomplete__12();
    [PreserveSig] int __incomplete__13();
    [PreserveSig] int __incomplete__14();
    [PreserveSig] int __incomplete__15();
    [PreserveSig] int __incomplete__16();
    [PreserveSig] int __incomplete__17();
    [PreserveSig] int __incomplete__18();
    [PreserveSig] int __incomplete__19();
    [PreserveSig] int SetPersistedDefaultAudioEndpoint(uint processId, EDataFlow flow, ERole role, IntPtr deviceId);
    [PreserveSig] int GetPersistedDefaultAudioEndpoint(uint processId, EDataFlow flow, ERole role, out IntPtr deviceId);
    [PreserveSig] int ClearAllPersistedApplicationDefaultEndpoints();
}

[ComImport, Guid("2a59116d-6c4f-45e0-a74f-707e3fef9258")]
[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IAudioPolicyConfigFactoryDownlevel
{
    [PreserveSig] int GetIids(out uint iidCount, out IntPtr iids);
    [PreserveSig] int GetRuntimeClassName(out IntPtr className);
    [PreserveSig] int GetTrustLevel(out int trustLevel);
    [PreserveSig] int __incomplete__01();
    [PreserveSig] int __incomplete__02();
    [PreserveSig] int __incomplete__03();
    [PreserveSig] int __incomplete__04();
    [PreserveSig] int __incomplete__05();
    [PreserveSig] int __incomplete__06();
    [PreserveSig] int __incomplete__07();
    [PreserveSig] int __incomplete__08();
    [PreserveSig] int __incomplete__09();
    [PreserveSig] int __incomplete__10();
    [PreserveSig] int __incomplete__11();
    [PreserveSig] int __incomplete__12();
    [PreserveSig] int __incomplete__13();
    [PreserveSig] int __incomplete__14();
    [PreserveSig] int __incomplete__15();
    [PreserveSig] int __incomplete__16();
    [PreserveSig] int __incomplete__17();
    [PreserveSig] int __incomplete__18();
    [PreserveSig] int __incomplete__19();
    [PreserveSig] int SetPersistedDefaultAudioEndpoint(uint processId, EDataFlow flow, ERole role, IntPtr deviceId);
    [PreserveSig] int GetPersistedDefaultAudioEndpoint(uint processId, EDataFlow flow, ERole role, out IntPtr deviceId);
    [PreserveSig] int ClearAllPersistedApplicationDefaultEndpoints();
}

#endregion