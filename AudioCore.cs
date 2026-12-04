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

public enum EDataFlow { eRender = 0, eCapture = 1, eAll = 2 }
public enum ERole { eConsole = 0, eMultimedia = 1, eCommunications = 2 }
public enum AudioSessionState { Inactive = 0, Active = 1, Expired = 2 }

public enum DeviceStatus
{
    Active,
    Disabled,
    Unplugged,
    NotPresent
}

public sealed class AudioDeviceInfo
{
    public required string Id { get; init; }
    public required string Title { get; init; }
    public required string Subtitle { get; init; }
    public bool IsDefault { get; init; }
    public bool IsDefaultCommunications { get; init; }
    public bool IsFavorite { get; init; }
    public DeviceStatus Status { get; init; }
    public bool SupportsLoudnessEq { get; init; }
    public bool IsLoudnessEqEnabled { get; init; }

    public bool IsActive => Status == DeviceStatus.Active;
    public bool CanEnable => Status == DeviceStatus.Disabled;
    public bool HasSubtitle => !string.IsNullOrEmpty(Subtitle);
    public string LoudnessTooltip => IsLoudnessEqEnabled
        ? Loc.Instance.LoudnessOnTooltip
        : Loc.Instance.LoudnessOffTooltip;
    public string CommsTooltip => Loc.Instance.CommsDeviceTooltip;
    public string DisableTooltip => Loc.Instance.DisableDeviceTooltip;
    public string EnableTooltip => Loc.Instance.EnableDeviceTooltip;
    public string FavoriteTooltip => Loc.Instance.FavoriteTooltip;
    public string StatusBadge => Status switch
    {
        DeviceStatus.Disabled => Loc.Instance.StatusDisabled,
        DeviceStatus.Unplugged => Loc.Instance.StatusOffline,
        DeviceStatus.NotPresent => Loc.Instance.StatusOffline,
        _ => string.Empty
    };
}

public sealed record DeviceGroups(
    List<AudioDeviceInfo> Active,
    List<AudioDeviceInfo> OfflineFavorites,
    List<AudioDeviceInfo> OtherDisabled);

public sealed record MasterVolumeInfo(
    string? DeviceId,
    string DeviceTitle,
    int VolumePercent,
    bool IsMuted,
    bool HasDevice);

public sealed record AppSessionSnapshot(
    uint ProcessId,
    string Name,
    int VolumePercent,
    bool IsMuted,
    bool IsSystemSounds,
    ImageSource? Icon,
    string? RoutedDeviceId,
    string? RoutedDeviceName);

public sealed class AudioManager : IDisposable
{
    public const int E_ACCESSDENIED = unchecked((int)0x80070005);

    private const uint DEVICE_STATE_ACTIVE = 0x00000001;
    private const uint DEVICE_STATE_DISABLED = 0x00000002;
    private const uint DEVICE_STATE_UNPLUGGED = 0x00000008;
    private const uint DEVICE_STATE_VISIBLE = DEVICE_STATE_ACTIVE | DEVICE_STATE_DISABLED | DEVICE_STATE_UNPLUGGED;

    private const uint STGM_READ = 0x00000000;
    private const uint STGM_READWRITE = 0x00000002;
    private const uint CLSCTX_ALL = 23;
    private const int MaxIconCacheEntries = 200;

    private const ushort VT_EMPTY = 0;
    private const ushort VT_BOOL = 11;
    private const ushort VT_UI4 = 19;
    private const ushort VT_LPWSTR = 31;
    private const ushort VT_CLSID = 72;

    private static readonly Regex EndpointIdRegex = new(
        @"^\{[0-9a-fA-F]{1,8}\.[0-9a-fA-F]{1,8}\.[0-9a-fA-F]{1,8}\.[0-9a-fA-F]{8}\}\.\{[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}\}$",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static readonly Guid IID_IAudioEndpointVolume = new("5CDF2C82-841E-4546-9722-0CF74078229A");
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

    private readonly IMMDeviceEnumerator _enumerator;
    private readonly NotificationClient _notificationClient;
    private readonly AudioPolicyConfigClient _policyConfig;
    private readonly Dictionary<string, ImageSource?> _iconCache = new(StringComparer.OrdinalIgnoreCase);
    private bool _disposed;

    public event Action? DevicesChanged;

    public AudioManager()
    {
        _enumerator = (IMMDeviceEnumerator)new MMDeviceEnumerator();
        _notificationClient = new NotificationClient(() => DevicesChanged?.Invoke());
        _enumerator.RegisterEndpointNotificationCallback(_notificationClient);
        _policyConfig = new AudioPolicyConfigClient();
    }

    public static bool IsValidEndpointId(string? deviceId) =>
        !string.IsNullOrEmpty(deviceId) && EndpointIdRegex.IsMatch(deviceId);

    #region Devices, Switching, Communications, Power & Immediate Loudness Equalization

    public DeviceGroups GetDeviceGroups(
        EDataFlow flow,
        IDictionary<string, FavoriteEntry> favorites,
        IReadOnlyList<string>? customOrder = null)
    {
        var active = new List<AudioDeviceInfo>();
        var offlineFavorites = new List<AudioDeviceInfo>();
        var otherDisabled = new List<AudioDeviceInfo>();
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
                            SupportsLoudnessEq = supportsLoudness,
                            IsLoudnessEqEnabled = loudnessOn
                        };

                        seenIds.Add(id);

                        if (status == DeviceStatus.Active)
                            active.Add(info);
                        else if (isFav)
                            offlineFavorites.Add(info);
                        else
                            otherDisabled.Add(info);
                    }
                    finally
                    {
                        Marshal.ReleaseComObject(device);
                    }
                }
            }
            finally
            {
                Marshal.ReleaseComObject(collection);
            }
        }

        foreach (var (id, entry) in favorites)
        {
            if (entry.Flow != flow || seenIds.Contains(id))
                continue;

            offlineFavorites.Add(new AudioDeviceInfo
            {
                Id = id,
                Title = string.IsNullOrEmpty(entry.Title) ? Loc.Instance.DeviceFallback : entry.Title,
                Subtitle = entry.Subtitle,
                IsDefault = false,
                IsDefaultCommunications = false,
                IsFavorite = true,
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

        offlineFavorites = offlineFavorites
            .OrderBy(d => d.Title, StringComparer.CurrentCultureIgnoreCase)
            .ToList();

        otherDisabled = otherDisabled
            .OrderBy(d => d.Title, StringComparer.CurrentCultureIgnoreCase)
            .ToList();

        return new DeviceGroups(active, offlineFavorites, otherDisabled);
    }

    public List<AudioDeviceInfo> GetActiveRenderDevices(IReadOnlyList<string>? customOrder = null)
    {
        var result = new List<AudioDeviceInfo>();
        string? defaultId = GetDefaultDeviceId(EDataFlow.eRender, ERole.eConsole);
        string? commsId = GetDefaultDeviceId(EDataFlow.eRender, ERole.eCommunications);

        if (_enumerator.EnumAudioEndpoints(EDataFlow.eRender, DEVICE_STATE_ACTIVE, out var collection) != 0 || collection == null)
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
                    Marshal.ReleaseComObject(device);
                }
            }
        }
        finally
        {
            Marshal.ReleaseComObject(collection);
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

        var client = new PolicyConfigClient();
        try
        {
            if (client is IPolicyConfig config)
            {
                config.SetDefaultEndpoint(deviceId, ERole.eConsole);
                config.SetDefaultEndpoint(deviceId, ERole.eMultimedia);
            }
            else if (client is IPolicyConfigVista vistaConfig)
            {
                vistaConfig.SetDefaultEndpoint(deviceId, ERole.eConsole);
                vistaConfig.SetDefaultEndpoint(deviceId, ERole.eMultimedia);
            }
        }
        finally
        {
            Marshal.ReleaseComObject(client);
        }
    }

    public void SetDefaultCommunicationsDevice(string deviceId)
    {
        if (!IsValidEndpointId(deviceId)) return;

        var client = new PolicyConfigClient();
        try
        {
            if (client is IPolicyConfig config)
                config.SetDefaultEndpoint(deviceId, ERole.eCommunications);
            else if (client is IPolicyConfigVista vistaConfig)
                vistaConfig.SetDefaultEndpoint(deviceId, ERole.eCommunications);
        }
        finally
        {
            Marshal.ReleaseComObject(client);
        }
    }

    public int SetDeviceEnabled(string deviceId, bool enabled)
    {
        if (!IsValidEndpointId(deviceId)) return -1;

        var client = new PolicyConfigClient();
        try
        {
            int visible = enabled ? 1 : 0;
            if (client is IPolicyConfig config)
                return config.SetEndpointVisibility(deviceId, visible);
            if (client is IPolicyConfigVista vistaConfig)
                return vistaConfig.SetEndpointVisibility(deviceId, visible);
            return -1;
        }
        finally
        {
            Marshal.ReleaseComObject(client);
        }
    }

    private bool GetLoudnessEqualization(IMMDevice device, string deviceId)
    {
        if (!IsValidEndpointId(deviceId))
            return false;

        var client = new PolicyConfigClient();
        try
        {
            if (client is IPolicyConfig config)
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

            foreach (var contextGuid in GetFxContextGuids(deviceId))
            {
                if (TryReadUserFxLoudness(device, contextGuid, out bool enabledInUserStore))
                    return enabledInUserStore;
            }

            if (client is IPolicyConfig flatConfig)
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

            return false;
        }
        finally
        {
            Marshal.ReleaseComObject(client);
        }
    }

    public int SetLoudnessEqualization(string deviceId, bool enable)
    {
        if (!IsValidEndpointId(deviceId))
            return -1;

        bool anyUpdated = false;
        bool accessDenied = false;

        var client = new PolicyConfigClient();
        try
        {
            // 1. Запись в плоский FxProperties (Windows 10 / Realtek APO)
            if (client is IPolicyConfig config)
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
                    bool hasRelease = TryGetFxProperty(config, deviceId, PKEY_LoudnessReleaseTime, out var relPv);
                    if (hasRelease) PropVariantClear(ref relPv);
                    if (!hasRelease)
                    {
                        var keyRel = PKEY_LoudnessReleaseTime;
                        var defaultRel = new PROPVARIANT { vt = VT_UI4, uintVal = 4 };
                        config.SetPropertyValue(deviceId, 1, ref keyRel, ref defaultRel);
                    }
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

            // 2. Windows 11: запись в FxProperties\{instance-guid}\User через IAudioSystemEffectsPropertyStore
            if (_enumerator.GetDevice(deviceId, out var device) == 0 && device != null)
            {
                try
                {
                    foreach (var contextGuid in GetFxContextGuids(deviceId))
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
                    Marshal.ReleaseComObject(device);
                }
            }

            // 3. Немедленный перезапуск APO-графа на текущем устройстве без смены выхода
            if (anyUpdated && client is IPolicyConfig reloadConfig)
                ForceReloadAudioEffects(reloadConfig, deviceId);
        }
        finally
        {
            Marshal.ReleaseComObject(client);
        }

        if (accessDenied && !anyUpdated)
            return E_ACCESSDENIED;

        return anyUpdated ? 0 : (accessDenied ? E_ACCESSDENIED : -1);
    }

    private static void ForceReloadAudioEffects(IPolicyConfig config, string deviceId)
    {
        // Переключение PKEY_DisableSysFx 1 -> 0 заставляет AudioSrv пересобрать цепочку APO сразу
        try
        {
            var keyDisable = PKEY_DisableSysFx;
            var offPv = new PROPVARIANT { vt = VT_UI4, uintVal = 1 };
            var onPv = new PROPVARIANT { vt = VT_UI4, uintVal = 0 };

            if (config.SetPropertyValue(deviceId, 1, ref keyDisable, ref offPv) == 0)
            {
                Thread.Sleep(25);
                config.SetPropertyValue(deviceId, 1, ref keyDisable, ref onPv);
            }
        }
        catch { }

        // Повторное применение текущего формата обновляет активный аудиопоток без переключения устройства
        IntPtr devFormat = IntPtr.Zero;
        IntPtr mixFormat = IntPtr.Zero;
        try
        {
            if (config.GetDeviceFormat(deviceId, 0, out devFormat) == 0 && devFormat != IntPtr.Zero)
            {
                config.GetMixFormat(deviceId, out mixFormat);
                config.SetDeviceFormat(deviceId, devFormat, mixFormat);
            }
        }
        catch { }
        finally
        {
            if (devFormat != IntPtr.Zero) Marshal.FreeCoTaskMem(devFormat);
            if (mixFormat != IntPtr.Zero) Marshal.FreeCoTaskMem(mixFormat);
        }
    }

    private static List<Guid> GetFxContextGuids(string deviceId)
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
                    bool hasUser = sub?.OpenSubKey("User", writable: false) != null;
                    if (hasUser)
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
                Marshal.ReleaseComObject(userStore);
            }
        }
        finally
        {
            Marshal.ReleaseComObject(fxStore);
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
                    if (userStore.GetValue(ref relKey, out var existingRel) == 0)
                    {
                        bool empty = existingRel.vt == VT_EMPTY;
                        PropVariantClear(ref existingRel);
                        if (empty)
                        {
                            var relPv = new PROPVARIANT { vt = VT_UI4, uintVal = 4 };
                            userStore.SetValue(ref relKey, ref relPv);
                        }
                    }
                }

                return userStore.Commit();
            }
            finally
            {
                Marshal.ReleaseComObject(userStore);
            }
        }
        finally
        {
            Marshal.ReleaseComObject(fxStore);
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
                Marshal.ReleaseComObject(obj);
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

    #region Master Volume & Stereo Test Sound

    public MasterVolumeInfo GetMasterVolume()
    {
        if (_enumerator.GetDefaultAudioEndpoint(EDataFlow.eRender, ERole.eConsole, out var device) != 0 || device == null)
            return new MasterVolumeInfo(null, Loc.Instance.NoActiveDeviceShort, 0, true, false);

        try
        {
            device.GetId(out string id);
            var (title, _) = SplitDeviceName(GetFriendlyName(device));
            Guid iid = IID_IAudioEndpointVolume;
            if (device.Activate(ref iid, CLSCTX_ALL, IntPtr.Zero, out object obj) == 0 && obj is IAudioEndpointVolume vol)
            {
                try
                {
                    vol.GetMasterVolumeLevelScalar(out float scalar);
                    vol.GetMute(out bool muted);
                    return new MasterVolumeInfo(id, title, (int)Math.Round(scalar * 100f), muted, true);
                }
                finally
                {
                    Marshal.ReleaseComObject(vol);
                }
            }

            return new MasterVolumeInfo(id, title, 0, false, false);
        }
        finally
        {
            Marshal.ReleaseComObject(device);
        }
    }

    public void SetMasterVolume(int percent)
    {
        if (_enumerator.GetDefaultAudioEndpoint(EDataFlow.eRender, ERole.eConsole, out var device) != 0 || device == null)
            return;

        try
        {
            Guid iid = IID_IAudioEndpointVolume;
            if (device.Activate(ref iid, CLSCTX_ALL, IntPtr.Zero, out object obj) == 0 && obj is IAudioEndpointVolume vol)
            {
                try
                {
                    Guid ctx = Guid.Empty;
                    vol.SetMasterVolumeLevelScalar(Math.Clamp(percent, 0, 100) / 100f, ref ctx);
                }
                finally
                {
                    Marshal.ReleaseComObject(vol);
                }
            }
        }
        finally
        {
            Marshal.ReleaseComObject(device);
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
                    Marshal.ReleaseComObject(vol);
                }
            }
        }
        finally
        {
            Marshal.ReleaseComObject(device);
        }

        return 0;
    }

    public void SetMasterMute(bool muted)
    {
        if (_enumerator.GetDefaultAudioEndpoint(EDataFlow.eRender, ERole.eConsole, out var device) != 0 || device == null)
            return;

        try
        {
            Guid iid = IID_IAudioEndpointVolume;
            if (device.Activate(ref iid, CLSCTX_ALL, IntPtr.Zero, out object obj) == 0 && obj is IAudioEndpointVolume vol)
            {
                try
                {
                    Guid ctx = Guid.Empty;
                    vol.SetMute(muted, ref ctx);
                }
                finally
                {
                    Marshal.ReleaseComObject(vol);
                }
            }
        }
        finally
        {
            Marshal.ReleaseComObject(device);
        }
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

        // Мягкий стерео-сигнал: левый канал (C5) -> правый канал (E5) -> центр (G5)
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

    #region Per-App Volume & Routing

    public List<AppSessionSnapshot> GetAppSessions(IReadOnlyList<AudioDeviceInfo> activeOutputs)
    {
        var byPid = new Dictionary<uint, (string Name, float Volume, bool Muted, bool IsSystem, ImageSource? Icon, bool HasActiveStream)>();
        var deviceNameMap = activeOutputs.ToDictionary(d => d.Id, d => d.Title, StringComparer.OrdinalIgnoreCase);

        if (_enumerator.EnumAudioEndpoints(EDataFlow.eRender, DEVICE_STATE_ACTIVE, out var collection) != 0 || collection == null)
            return new List<AppSessionSnapshot>();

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
                        continue;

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

                                try
                                {
                                    ctrl.GetState(out AudioSessionState state);
                                    if (state == AudioSessionState.Expired)
                                        continue;

                                    if (ctrl is not IAudioSessionControl2 ctrl2 || ctrl is not ISimpleAudioVolume simpleVol)
                                        continue;

                                    bool isSystem = ctrl2.IsSystemSoundsSession() == 0;
                                    ctrl2.GetProcessId(out uint pid);

                                    if (!isSystem && pid == 0)
                                        continue;

                                    uint key = isSystem ? 0u : pid;
                                    simpleVol.GetMasterVolume(out float vol);
                                    simpleVol.GetMute(out bool muted);

                                    if (byPid.TryGetValue(key, out var existing))
                                    {
                                        if (!existing.HasActiveStream && state == AudioSessionState.Active)
                                            byPid[key] = (existing.Name, vol, muted, isSystem, existing.Icon, true);
                                        continue;
                                    }

                                    string name;
                                    ImageSource? icon = null;

                                    if (isSystem)
                                    {
                                        name = Loc.Instance.SystemSounds;
                                    }
                                    else
                                    {
                                        ctrl2.GetDisplayName(out string displayName);
                                        (name, icon) = ResolveProcessInfo(pid, displayName);
                                    }

                                    byPid[key] = (name, vol, muted, isSystem, icon, state == AudioSessionState.Active);
                                }
                                finally
                                {
                                    Marshal.ReleaseComObject(ctrl);
                                }
                            }
                        }
                        finally
                        {
                            Marshal.ReleaseComObject(enumerator);
                        }
                    }
                    finally
                    {
                        Marshal.ReleaseComObject(mgr);
                    }
                }
                finally
                {
                    Marshal.ReleaseComObject(device);
                }
            }
        }
        finally
        {
            Marshal.ReleaseComObject(collection);
        }

        var list = new List<AppSessionSnapshot>(byPid.Count);
        foreach (var (pid, item) in byPid)
        {
            string? routedId = item.IsSystem ? null : _policyConfig.GetPersistedRenderEndpoint(pid);
            string? routedName = null;
            if (!string.IsNullOrEmpty(routedId))
            {
                routedName = deviceNameMap.TryGetValue(routedId, out var friendly)
                    ? friendly
                    : Loc.Instance.DisconnectedRoute;
            }

            list.Add(new AppSessionSnapshot(
                pid,
                item.Name,
                (int)Math.Round(item.Volume * 100f),
                item.Muted,
                item.IsSystem,
                item.Icon,
                routedId,
                routedName));
        }

        return list
            .OrderBy(a => a.IsSystemSounds)
            .ThenBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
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
        _policyConfig.SetPersistedRenderEndpoint(pid, deviceId);
    }

    private void ForEachMatchingSession(uint pid, bool isSystemSounds, Action<ISimpleAudioVolume> action)
    {
        if (_enumerator.EnumAudioEndpoints(EDataFlow.eRender, DEVICE_STATE_ACTIVE, out var collection) != 0 || collection == null)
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
                        continue;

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

                                try
                                {
                                    if (ctrl is not IAudioSessionControl2 ctrl2 || ctrl is not ISimpleAudioVolume simpleVol)
                                        continue;

                                    bool isSys = ctrl2.IsSystemSoundsSession() == 0;
                                    ctrl2.GetProcessId(out uint sessionPid);

                                    if ((isSystemSounds && isSys) || (!isSystemSounds && !isSys && sessionPid == pid))
                                        action(simpleVol);
                                }
                                finally
                                {
                                    Marshal.ReleaseComObject(ctrl);
                                }
                            }
                        }
                        finally
                        {
                            Marshal.ReleaseComObject(enumerator);
                        }
                    }
                    finally
                    {
                        Marshal.ReleaseComObject(mgr);
                    }
                }
                finally
                {
                    Marshal.ReleaseComObject(device);
                }
            }
        }
        finally
        {
            Marshal.ReleaseComObject(collection);
        }
    }

    #endregion

    #region Helpers

    private static bool IsSafeLocalPath(string? path) =>
        !string.IsNullOrWhiteSpace(path)
        && Path.IsPathFullyQualified(path)
        && !path.StartsWith(@"\\", StringComparison.Ordinal);

    private (string Name, ImageSource? Icon) ResolveProcessInfo(uint pid, string? sessionDisplayName)
    {
        string? exePath = TryGetProcessPath(pid);
        bool localPath = IsSafeLocalPath(exePath);
        ImageSource? icon = localPath ? GetCachedIcon(exePath!) : null;

        string? name = null;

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
                name = Path.GetFileNameWithoutExtension(exePath);
        }

        if (string.IsNullOrWhiteSpace(name))
        {
            try
            {
                using var proc = Process.GetProcessById((int)pid);
                name = proc.ProcessName;
            }
            catch
            {
                name = $"{Loc.Instance.ProcessPrefix} {pid}";
            }
        }

        if (name.Length > 1 && char.IsLower(name[0]))
            name = char.ToUpper(name[0]) + name[1..];

        return (name, icon);
    }

    private ImageSource? GetCachedIcon(string exePath)
    {
        if (_iconCache.TryGetValue(exePath, out var cached))
            return cached;

        if (_iconCache.Count >= MaxIconCacheEntries)
            _iconCache.Clear();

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

        _iconCache[exePath] = icon;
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
            Marshal.ReleaseComObject(device);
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
            Marshal.ReleaseComObject(store);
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

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        try { _enumerator.UnregisterEndpointNotificationCallback(_notificationClient); } catch { }
        try { Marshal.ReleaseComObject(_enumerator); } catch { }
        _policyConfig.Dispose();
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
                object obj = Marshal.GetObjectForIUnknown(ptr);
                Marshal.Release(ptr);
                _factory21H2 = obj as IAudioPolicyConfigFactory21H2;
                return;
            }

            iid = IID_Downlevel;
            if (RoGetActivationFactory(hClass, ref iid, out ptr) == 0 && ptr != IntPtr.Zero)
            {
                object obj = Marshal.GetObjectForIUnknown(ptr);
                Marshal.Release(ptr);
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
            return null;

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