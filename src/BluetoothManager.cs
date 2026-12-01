using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;

namespace BetterJoyForCemu;

public sealed class BluetoothRadioStatus
{
    public bool Available { get; init; }
    public string Name { get; init; } = string.Empty;
    public ulong Address { get; init; }
    public PhysicalAddress MacAddress { get; init; } = new(new byte[6]);
    public bool IsConnectable { get; init; }
    public bool IsDiscoverable { get; init; }
    public string FormattedMac => BluetoothManager.FormatMac(Address);
}

public sealed class BluetoothDeviceEntry
{
    public string Name { get; init; } = string.Empty;
    public ulong Address { get; init; }
    public uint ClassOfDevice { get; init; }
    public bool Connected { get; init; }
    public bool Remembered { get; init; }
    public bool Authenticated { get; init; }
    public bool IsController { get; init; }
    public bool IsBle { get; init; }
    public string FormattedMac => BluetoothManager.FormatMac(Address);
    public string CompactMac => BluetoothManager.FormatCompactMac(Address);
}

/// <summary>
/// Native Win32 Bluetooth stack wrapper using BluetoothAPIs.dll for radio discovery,
/// pairing, HID service wake/reconnect, and pairing cache cleanup.
/// </summary>
public static class BluetoothManager
{
    private static readonly Guid HumanInterfaceDeviceServiceClassUuid = new("00001124-0000-1000-8000-00805F9B34FB");
    private const uint BLUETOOTH_SERVICE_DISABLE = 0x00;
    private const uint BLUETOOTH_SERVICE_ENABLE = 0x01;
    private const int BLUETOOTH_MAX_NAME_SIZE = 248;

    private enum BLUETOOTH_AUTHENTICATION_METHOD
    {
        LEGACY = 1,
        OOB = 2,
        NUMERIC_COMPARISON = 3,
        PASSKEY_NOTIFICATION = 4,
        PASSKEY = 5
    }

    private enum BLUETOOTH_AUTHENTICATION_REQUIREMENTS : uint
    {
        MITMProtectionNotRequired = 0x00,
        MITMProtectionRequired = 0x01,
        MITMProtectionNotRequiredBonding = 0x02,
        MITMProtectionRequiredBonding = 0x03,
        MITMProtectionNotRequiredGeneralBonding = 0x04,
        MITMProtectionRequiredGeneralBonding = 0x05,
        MITMProtectionNotDefined = 0xFF
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct SYSTEMTIME
    {
        public ushort wYear, wMonth, wDayOfWeek, wDay, wHour, wMinute, wSecond, wMilliseconds;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BLUETOOTH_FIND_RADIO_PARAMS
    {
        public uint dwSize;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct BLUETOOTH_RADIO_INFO
    {
        public uint dwSize;
        public ulong address;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = BLUETOOTH_MAX_NAME_SIZE)]
        public string szName;
        public uint ulClassofDevice;
        public ushort lmpSubversion;
        public ushort manufacturer;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct BLUETOOTH_DEVICE_INFO
    {
        public uint dwSize;
        public ulong Address;
        public uint ulClassofDevice;
        [MarshalAs(UnmanagedType.Bool)] public bool fConnected;
        [MarshalAs(UnmanagedType.Bool)] public bool fRemembered;
        [MarshalAs(UnmanagedType.Bool)] public bool fAuthenticated;
        public SYSTEMTIME stLastSeen;
        public SYSTEMTIME stLastUsed;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = BLUETOOTH_MAX_NAME_SIZE)]
        public string szName;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BLUETOOTH_DEVICE_SEARCH_PARAMS
    {
        public uint dwSize;
        [MarshalAs(UnmanagedType.Bool)] public bool fReturnAuthenticated;
        [MarshalAs(UnmanagedType.Bool)] public bool fReturnRemembered;
        [MarshalAs(UnmanagedType.Bool)] public bool fReturnUnknown;
        [MarshalAs(UnmanagedType.Bool)] public bool fReturnConnected;
        [MarshalAs(UnmanagedType.Bool)] public bool fIssueInquiry;
        public byte cTimeoutMultiplier;
        public IntPtr hRadio;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BLUETOOTH_AUTHENTICATION_CALLBACK_PARAMS
    {
        public BLUETOOTH_DEVICE_INFO deviceInfo;
        public int authenticationMethod;
        public int ioCapability;
        public int authenticationRequirements;
        public uint Numeric_Value;
    }

    [StructLayout(LayoutKind.Explicit, Size = 48)]
    private unsafe struct BLUETOOTH_AUTHENTICATE_RESPONSE
    {
        [FieldOffset(0)] public ulong bthAddressRemote;
        [FieldOffset(8)] public int authMethod;
        [FieldOffset(12)] public uint numericCompInfo;
        [FieldOffset(12)] public fixed byte pin[16];
        [FieldOffset(28)] public byte pinLength;
        [FieldOffset(44)] public byte negativeResponse;
    }

    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    private delegate bool PfnAuthenticationCallbackEx(IntPtr pvParam, ref BLUETOOTH_AUTHENTICATION_CALLBACK_PARAMS pAuthCallbackParams);

    [DllImport("bthprops.cpl", SetLastError = true)]
    private static extern IntPtr BluetoothFindFirstRadio(ref BLUETOOTH_FIND_RADIO_PARAMS pbtfrp, out IntPtr phRadio);

    [DllImport("bthprops.cpl", SetLastError = true)]
    private static extern bool BluetoothFindNextRadio(IntPtr hFind, out IntPtr phRadio);

    [DllImport("bthprops.cpl", SetLastError = true)]
    private static extern bool BluetoothFindRadioClose(IntPtr hFind);

    [DllImport("bthprops.cpl", SetLastError = true)]
    private static extern uint BluetoothGetRadioInfo(IntPtr hRadio, ref BLUETOOTH_RADIO_INFO pRadioInfo);

    [DllImport("bthprops.cpl", SetLastError = true)]
    private static extern bool BluetoothIsConnectable(IntPtr hRadio);

    [DllImport("bthprops.cpl", SetLastError = true)]
    private static extern bool BluetoothIsDiscoverable(IntPtr hRadio);

    [DllImport("bthprops.cpl", SetLastError = true)]
    private static extern IntPtr BluetoothFindFirstDevice(ref BLUETOOTH_DEVICE_SEARCH_PARAMS pbtsp, ref BLUETOOTH_DEVICE_INFO pbtdi);

    [DllImport("bthprops.cpl", SetLastError = true)]
    private static extern bool BluetoothFindNextDevice(IntPtr hFind, ref BLUETOOTH_DEVICE_INFO pbtdi);

    [DllImport("bthprops.cpl", SetLastError = true)]
    private static extern bool BluetoothFindDeviceClose(IntPtr hFind);

    [DllImport("bthprops.cpl", SetLastError = true)]
    private static extern uint BluetoothGetDeviceInfo(IntPtr hRadio, ref BLUETOOTH_DEVICE_INFO pbtdi);

    [DllImport("bthprops.cpl", SetLastError = true)]
    private static extern uint BluetoothRegisterForAuthenticationEx(
        ref BLUETOOTH_DEVICE_INFO pbtdiIn,
        out IntPtr phRegHandleOut,
        PfnAuthenticationCallbackEx pfnCallbackIn,
        IntPtr pvParam);

    [DllImport("bthprops.cpl", SetLastError = true)]
    private static extern bool BluetoothUnregisterAuthentication(IntPtr hRegHandle);

    [DllImport("bthprops.cpl", SetLastError = true)]
    private static extern uint BluetoothAuthenticateDeviceEx(
        IntPtr hwndParentIn,
        IntPtr hRadioIn,
        ref BLUETOOTH_DEVICE_INFO pbtdiInout,
        IntPtr pbtOobData,
        BLUETOOTH_AUTHENTICATION_REQUIREMENTS authenticationRequirement);

    [DllImport("bthprops.cpl", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern uint BluetoothAuthenticateDevice(
        IntPtr hwndParent,
        IntPtr hRadio,
        ref BLUETOOTH_DEVICE_INFO pbtbi,
        string pszPasskey,
        uint ulPasskeyLength);

    [DllImport("bthprops.cpl", SetLastError = true)]
    private static extern uint BluetoothSendAuthenticationResponseEx(
        IntPtr hRadioIn,
        ref BLUETOOTH_AUTHENTICATE_RESPONSE pauthResponse);

    [DllImport("bthprops.cpl", SetLastError = true)]
    private static extern uint BluetoothSetServiceState(
        IntPtr hRadio,
        ref BLUETOOTH_DEVICE_INFO pbtdi,
        ref Guid pGuidService,
        uint dwServiceFlags);

    [DllImport("bthprops.cpl", SetLastError = true)]
    private static extern uint BluetoothRemoveDevice(ref ulong pAddress);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool CloseHandle(IntPtr hObject);

    public static string FormatMac(ulong address)
    {
        if (address == 0) return "00:00:00:00:00:00";
        byte[] bytes = AddressToBytesBigEndian(address);
        return $"{bytes[0]:X2}:{bytes[1]:X2}:{bytes[2]:X2}:{bytes[3]:X2}:{bytes[4]:X2}:{bytes[5]:X2}";
    }

    public static string FormatCompactMac(ulong address)
    {
        byte[] bytes = AddressToBytesBigEndian(address);
        return $"{bytes[0]:x2}{bytes[1]:x2}{bytes[2]:x2}{bytes[3]:x2}{bytes[4]:x2}{bytes[5]:x2}";
    }

    public static byte[] AddressToBytesBigEndian(ulong address)
    {
        return new byte[]
        {
            (byte)((address >> 40) & 0xFF),
            (byte)((address >> 32) & 0xFF),
            (byte)((address >> 24) & 0xFF),
            (byte)((address >> 16) & 0xFF),
            (byte)((address >> 8) & 0xFF),
            (byte)(address & 0xFF)
        };
    }

    public static BluetoothRadioStatus GetLocalRadioInfo()
    {
        IntPtr hRadio = OpenPrimaryRadio(out BLUETOOTH_RADIO_INFO info);
        if (hRadio == IntPtr.Zero)
        {
            return new BluetoothRadioStatus { Available = false };
        }

        try
        {
            return new BluetoothRadioStatus
            {
                Available = true,
                Name = info.szName ?? "Bluetooth",
                Address = info.address,
                MacAddress = new PhysicalAddress(AddressToBytesBigEndian(info.address)),
                IsConnectable = BluetoothIsConnectable(hRadio),
                IsDiscoverable = BluetoothIsDiscoverable(hRadio)
            };
        }
        finally
        {
            CloseHandle(hRadio);
        }
    }

    public static bool IsLikelyControllerDevice(string name, uint classOfDevice)
    {
        string n = (name ?? string.Empty).ToLowerInvariant();
        if (n.Contains("pro controller") || n.Contains("joy-con") || n.Contains("joycon")
            || n.Contains("snes controller") || n.Contains("nes controller")
            || n.Contains("n64 controller") || n.Contains("genesis") || n.Contains("nintendo")
            || n.Contains("8bitdo") || n.Contains("gamepad") || n.Contains("controller")
            || n.Contains("gulikit") || n.Contains("flydigi") || n.Contains("mobapad")
            || n.Contains("nyxi") || n.Contains("binbok") || n.Contains("horipad")
            || n.Contains("powera") || n.Contains("lic pro"))
        {
            return true;
        }

        // Major class: Peripheral (0x0500), Minor class: Gamepad (0x08) or Joystick (0x04)
        uint major = (classOfDevice >> 8) & 0x1F;
        uint minor = classOfDevice & 0xFC;
        return major == 0x05 && (minor == 0x08 || minor == 0x04 || minor == 0x0C);
    }

    public static List<BluetoothDeviceEntry> GetBluetoothDevices(bool issueInquiry = false, byte timeoutMultiplier = 4, bool includeBle = true)
    {
        var results = new List<BluetoothDeviceEntry>();
        IntPtr hRadio = OpenPrimaryRadio(out _);
        try
        {
            var search = new BLUETOOTH_DEVICE_SEARCH_PARAMS
            {
                dwSize = (uint)Marshal.SizeOf<BLUETOOTH_DEVICE_SEARCH_PARAMS>(),
                fReturnAuthenticated = true,
                fReturnRemembered = true,
                fReturnConnected = true,
                fReturnUnknown = issueInquiry,
                fIssueInquiry = issueInquiry,
                cTimeoutMultiplier = Math.Clamp(timeoutMultiplier, (byte)1, (byte)10),
                hRadio = hRadio
            };

            var devInfo = new BLUETOOTH_DEVICE_INFO
            {
                dwSize = (uint)Marshal.SizeOf<BLUETOOTH_DEVICE_INFO>()
            };

            IntPtr hFind = BluetoothFindFirstDevice(ref search, ref devInfo);
            if (hFind == IntPtr.Zero)
            {
                return results;
            }

            try
            {
                var seen = new HashSet<ulong>();
                do
                {
                    if (devInfo.Address != 0 && seen.Add(devInfo.Address))
                    {
                        results.Add(new BluetoothDeviceEntry
                        {
                            Name = string.IsNullOrWhiteSpace(devInfo.szName) ? FormatMac(devInfo.Address) : devInfo.szName.Trim(),
                            Address = devInfo.Address,
                            ClassOfDevice = devInfo.ulClassofDevice,
                            Connected = devInfo.fConnected,
                            Remembered = devInfo.fRemembered,
                            Authenticated = devInfo.fAuthenticated,
                            IsController = IsLikelyControllerDevice(devInfo.szName, devInfo.ulClassofDevice)
                        });
                    }
                }
                while (BluetoothFindNextDevice(hFind, ref devInfo));
            }
            finally
            {
                BluetoothFindDeviceClose(hFind);
            }
        }
        finally
        {
            if (hRadio != IntPtr.Zero) CloseHandle(hRadio);
        }

        results.Sort((a, b) =>
        {
            int c = b.IsController.CompareTo(a.IsController);
            if (c != 0) return c;
            c = b.Connected.CompareTo(a.Connected);
            if (c != 0) return c;
            return string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase);
        });

        // Merge BLE devices via WinRT when available (spawns PowerShell: skipped by the background Sync watcher)
        if (includeBle)
        {
            try
            {
                var existingMacs = new HashSet<ulong>();
                foreach (var r in results) existingMacs.Add(r.Address);

                foreach (var ble in DiscoverBleDevicesViaWinRt(pairedOnly: !issueInquiry))
                {
                    if (ble.Address != 0 && existingMacs.Add(ble.Address))
                    {
                        results.Add(ble);
                    }
                }
                results.Sort((a, b) =>
                {
                    int c = b.IsController.CompareTo(a.IsController);
                    if (c != 0) return c;
                    c = b.Connected.CompareTo(a.Connected);
                    if (c != 0) return c;
                    return string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase);
                });
            }
            catch (Exception ex) when (ex is ExternalException or InvalidOperationException or ArgumentException)
            {
                AppLog.Warn("Bluetooth", Loc.Pick("Falha a listar dispositivos Bluetooth; a lista pode estar incompleta", "Listing Bluetooth devices failed; the list may be incomplete"), ex);
            }
        }

        return results;
    }

    private const uint ERROR_SERVICE_NOT_ACTIVE = 1062;
    private const uint ERROR_ALREADY_INITIALIZED = 1247;
    private const uint ERROR_BUSY = 170;
    private const int AuthBusyMaxAttempts = 5;
    private const int AuthBusyRetryDelayMs = 1500;
    private const int ConnectTimeoutMs = 7000;
    private const int ConnectPollIntervalMs = 350;
    private const int StaleEntryRemovalDelayMs = 600;
    private const int HidServiceCycleDelayMs = 400;

    /// <summary>
    /// Pairs the controller (if needed), enables its HID service and waits until it is really connected.
    /// When Windows holds an old link key the controller has forgotten (e.g. it was re-paired with a Switch),
    /// the stale pairing is removed and a fresh one is made. The controller must be in Sync mode for that.
    /// </summary>
    public static (bool Success, string Message) PairAndConnect(ulong address, IntPtr ownerHwnd)
    {
        IntPtr hRadio = OpenPrimaryRadio(out _);
        if (hRadio == IntPtr.Zero)
        {
            return (false, Loc.Pick("Nenhum adaptador Bluetooth encontrado.", "No Bluetooth radio found."));
        }

        try
        {
            BLUETOOTH_DEVICE_INFO devInfo = ReadDeviceInfo(hRadio, address);
            bool wasAlreadyPaired = devInfo.fAuthenticated;

            // Remembered but not authenticated = broken half-pairing that Windows refuses to authenticate again.
            if (devInfo.fRemembered && !devInfo.fAuthenticated)
            {
                devInfo = RemoveStaleEntry(hRadio, address);
            }

            if (!devInfo.fAuthenticated)
            {
                var auth = Authenticate(hRadio, address);
                if (!auth.Success) return auth;
            }

            var connect = EnableHidAndWaitForConnection(hRadio, address);
            if (connect.Success || !wasAlreadyPaired)
            {
                return connect;
            }

            // Old pairing never comes up: the controller no longer knows this PC. Pair from scratch.
            RemoveStaleEntry(hRadio, address);
            var repair = Authenticate(hRadio, address);
            if (!repair.Success)
            {
                return (false, Loc.Pick($"Emparelhamento antigo removido, mas o novo falhou: {repair.Message} ", $"Old pairing removed, but re-pairing failed: {repair.Message} ") +
                               Loc.Pick("Mantenha premido o botão Sync do comando até as luzes correrem e tente de novo.", "Hold the Sync button on the controller until the LEDs run and try again."));
            }
            return EnableHidAndWaitForConnection(hRadio, address);
        }
        catch (Exception ex)
        {
            return (false, Loc.Pick($"Erro no emparelhamento: {ex.Message}", $"Pair exception: {ex.Message}"));
        }
        finally
        {
            CloseHandle(hRadio);
        }
    }

    private static BLUETOOTH_DEVICE_INFO ReadDeviceInfo(IntPtr hRadio, ulong address)
    {
        var devInfo = new BLUETOOTH_DEVICE_INFO
        {
            dwSize = (uint)Marshal.SizeOf<BLUETOOTH_DEVICE_INFO>(),
            Address = address
        };
        BluetoothGetDeviceInfo(hRadio, ref devInfo);
        return devInfo;
    }

    private static BLUETOOTH_DEVICE_INFO RemoveStaleEntry(IntPtr hRadio, ulong address)
    {
        UnpairDevice(address);
        System.Threading.Thread.Sleep(StaleEntryRemovalDelayMs);
        return ReadDeviceInfo(hRadio, address);
    }

    private static bool IsBenignResult(uint err) =>
        err == 0 || err == ERROR_SERVICE_NOT_ACTIVE || err == ERROR_ALREADY_INITIALIZED;

    private static bool WaitForConnection(IntPtr hRadio, ulong address, int timeoutMs)
    {
        var sw = Stopwatch.StartNew();
        while (sw.ElapsedMilliseconds < timeoutMs)
        {
            if (ReadDeviceInfo(hRadio, address).fConnected) return true;
            System.Threading.Thread.Sleep(ConnectPollIntervalMs);
        }
        return ReadDeviceInfo(hRadio, address).fConnected;
    }

    private static (bool Success, string Message) EnableHidAndWaitForConnection(IntPtr hRadio, ulong address)
    {
        BLUETOOTH_DEVICE_INFO devInfo = ReadDeviceInfo(hRadio, address);
        Guid hidGuid = HumanInterfaceDeviceServiceClassUuid;
        uint svcErr = BluetoothSetServiceState(hRadio, ref devInfo, ref hidGuid, BLUETOOTH_SERVICE_ENABLE);
        if (!IsBenignResult(svcErr))
        {
            return (false, Loc.Pick($"Não foi possível ativar o serviço HID (Win32 {svcErr}).", $"BluetoothSetServiceState(ENABLE) failed (Win32 {svcErr})."));
        }

        if (WaitForConnection(hRadio, address, ConnectTimeoutMs))
        {
            return (true, Loc.Pick("Emparelhado e ligado.", "Paired & connected."));
        }

        // Windows sometimes registers the HID service without opening the channels; cycle it once.
        BluetoothSetServiceState(hRadio, ref devInfo, ref hidGuid, BLUETOOTH_SERVICE_DISABLE);
        System.Threading.Thread.Sleep(HidServiceCycleDelayMs);
        BluetoothSetServiceState(hRadio, ref devInfo, ref hidGuid, BLUETOOTH_SERVICE_ENABLE);
        if (WaitForConnection(hRadio, address, ConnectTimeoutMs))
        {
            return (true, Loc.Pick("Emparelhado e ligado (após reiniciar o serviço HID).", "Paired & connected (after HID service restart)."));
        }

        return (false, Loc.Pick("Emparelhado, mas o comando não ligou. Prima um botão do comando, ", "Paired, but the controller did not connect. Press any button on it, ") +
                       Loc.Pick("ou mantenha o Sync premido até as luzes correrem e use 'Reparar'.", "or hold Sync until the LEDs run and use 'Repair'."));
    }

    /// <summary>
    /// Headless Win32 authentication (no parent window); the registered callback answers "Just Works" / PIN 0000.
    /// Tries General Bonding, then Dedicated Bonding, then the legacy API. Returns the last Win32 error.
    /// </summary>
    private static uint TryWin32Authenticate(IntPtr hRadio, ref BLUETOOTH_DEVICE_INFO devInfo)
    {
        uint err = BluetoothAuthenticateDeviceEx(
            IntPtr.Zero, hRadio, ref devInfo, IntPtr.Zero,
            BLUETOOTH_AUTHENTICATION_REQUIREMENTS.MITMProtectionNotRequiredGeneralBonding);
        if (IsBenignResult(err) || err == ERROR_BUSY) return err;

        err = BluetoothAuthenticateDeviceEx(
            IntPtr.Zero, hRadio, ref devInfo, IntPtr.Zero,
            BLUETOOTH_AUTHENTICATION_REQUIREMENTS.MITMProtectionNotRequiredBonding);
        if (IsBenignResult(err) || err == ERROR_BUSY) return err;

        return BluetoothAuthenticateDevice(IntPtr.Zero, hRadio, ref devInfo, null, 0);
    }

    /// <summary>
    /// WinRT custom pairing first (same "Just Works" flow as the Windows Settings wizard; works on adapters where
    /// Win32 authentication fails, e.g. Intel returning error 31), then Win32 authentication as a fallback.
    /// </summary>
    private static (bool Success, string Message) Authenticate(IntPtr hRadio, ulong address)
    {
        var winrt = TryPairViaWinRt(address);
        if (winrt.Success)
        {
            return (true, Loc.Pick($"Emparelhado via WinRT ({winrt.Message}).", $"Paired via WinRT ({winrt.Message})."));
        }

        var win32 = AuthenticateWin32(hRadio, address);
        return win32.Success
            ? win32
            : (false, $"WinRT: {winrt.Message}; {win32.Message}");
    }

    private static unsafe (bool Success, string Message) AuthenticateWin32(IntPtr hRadio, ulong address)
    {
        BLUETOOTH_DEVICE_INFO devInfo = ReadDeviceInfo(hRadio, address);
        IntPtr hReg = IntPtr.Zero;
        PfnAuthenticationCallbackEx callback = null;
        try
        {
            callback = (IntPtr _, ref BLUETOOTH_AUTHENTICATION_CALLBACK_PARAMS p) =>
            {
                var rsp = new BLUETOOTH_AUTHENTICATE_RESPONSE
                {
                    bthAddressRemote = p.deviceInfo.Address,
                    authMethod = p.authenticationMethod,
                    negativeResponse = 0
                };

                if (p.authenticationMethod == (int)BLUETOOTH_AUTHENTICATION_METHOD.LEGACY)
                {
                    rsp.pin[0] = (byte)'0';
                    rsp.pin[1] = (byte)'0';
                    rsp.pin[2] = (byte)'0';
                    rsp.pin[3] = (byte)'0';
                    rsp.pinLength = 4;
                }
                else
                {
                    rsp.numericCompInfo = p.Numeric_Value;
                }

                BluetoothSendAuthenticationResponseEx(hRadio, ref rsp);
                return true;
            };

            BluetoothRegisterForAuthenticationEx(ref devInfo, out hReg, callback, IntPtr.Zero);

            uint authErr = 0;
            for (int attempt = 1; attempt <= AuthBusyMaxAttempts; attempt++)
            {
                authErr = TryWin32Authenticate(hRadio, ref devInfo);
                if (IsBenignResult(authErr) || ReadDeviceInfo(hRadio, address).fAuthenticated)
                {
                    return (true, attempt == 1 ? Loc.Pick("Autenticado.", "Authenticated.") : Loc.Pick($"Autenticado (tentativa {attempt}).", $"Authenticated (attempt {attempt})."));
                }
                // ERROR_BUSY: Windows itself is mid-way through an auth/connect with this device. Wait and retry.
                if (authErr != ERROR_BUSY) break;
                System.Threading.Thread.Sleep(AuthBusyRetryDelayMs);
                devInfo = ReadDeviceInfo(hRadio, address);
            }

            return (false, Loc.Pick($"Autenticação Win32 falhou ({authErr}).", $"Win32 auth failed ({authErr})."));
        }
        finally
        {
            if (hReg != IntPtr.Zero) BluetoothUnregisterAuthentication(hReg);
            // The native stack may call back until unregistered; keep the delegate alive until then.
            GC.KeepAlive(callback);
        }
    }

    public static (bool Success, string Message) RepairDeviceConnection(ulong address, IntPtr ownerHwnd)
    {
        UnpairDevice(address);
        System.Threading.Thread.Sleep(500);
        return PairAndConnect(address, ownerHwnd);
    }

    private static List<BluetoothDeviceEntry> DiscoverBleDevicesViaWinRt(bool pairedOnly)
    {
        var list = new List<BluetoothDeviceEntry>();
        if (GetLocalRadioInfo().Available == false) return list;

        string selector = pairedOnly
            ? "[Windows.Devices.Bluetooth.BluetoothLEDevice]::GetDeviceSelectorFromPairingState($true)"
            : "[Windows.Devices.Bluetooth.BluetoothLEDevice]::GetDeviceSelectorFromPairingState($false)";

        string script = $@"
$ErrorActionPreference = 'SilentlyContinue'
Add-Type -AssemblyName System.Runtime.WindowsRuntime
$asTaskGeneric = ([System.WindowsRuntimeSystemExtensions].GetMethods() | Where-Object {{ $_.Name -eq 'AsTask' -and $_.GetParameters().Count -eq 1 -and $_.GetParameters()[0].ParameterType.Name -eq 'IAsyncOperation`1' }})[0]
function Await($op, $type) {{
    $m = $asTaskGeneric.MakeGenericMethod($type)
    $t = $m.Invoke($null, @($op))
    $t.Wait(3500) | Out-Null
    if ($t.IsCompleted -and -not $t.IsFaulted) {{ return $t.Result }}
    return $null
}}
$null = [Windows.Devices.Bluetooth.BluetoothLEDevice, Windows.Devices.Bluetooth, ContentType=WindowsRuntime]
$null = [Windows.Devices.Enumeration.DeviceInformation, Windows.Devices.Enumeration, ContentType=WindowsRuntime]
$null = [Windows.Devices.Enumeration.DeviceInformationCollection, Windows.Devices.Enumeration, ContentType=WindowsRuntime]
$devs = Await ([Windows.Devices.Enumeration.DeviceInformation]::FindAllAsync({selector})) ([Windows.Devices.Enumeration.DeviceInformationCollection])
if ($devs) {{
    foreach ($d in $devs) {{
        $le = Await ([Windows.Devices.Bluetooth.BluetoothLEDevice]::FromIdAsync($d.Id)) ([Windows.Devices.Bluetooth.BluetoothLEDevice])
        if ($le -and $le.BluetoothAddress -gt 0) {{
            $conn = ($le.ConnectionStatus -eq 'Connected')
            Write-Output ($le.BluetoothAddress.ToString() + '|' + ($d.Name -replace '\|',' ') + '|' + $d.Pairing.IsPaired + '|' + $conn)
        }}
    }}
}}";
        string output = RunWinRtPowerShell(script, 5000);
        if (string.IsNullOrWhiteSpace(output)) return list;

        foreach (string line in output.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
        {
            string[] parts = line.Split('|');
            if (parts.Length < 4 || !ulong.TryParse(parts[0], out ulong addr) || addr == 0) continue;
            string name = string.IsNullOrWhiteSpace(parts[1]) ? FormatMac(addr) : parts[1].Trim();
            bool paired = bool.TryParse(parts[2], out bool p) && p;
            bool conn = bool.TryParse(parts[3], out bool c) && c;
            list.Add(new BluetoothDeviceEntry
            {
                Name = name,
                Address = addr,
                Connected = conn,
                Remembered = paired,
                Authenticated = paired,
                IsController = IsLikelyControllerDevice(name, 0),
                IsBle = true
            });
        }
        return list;
    }

    private const string PairHelperExe = "BtPairHelper.exe";
    private const int PairHelperTimeoutSeconds = 25;

    public static (bool Success, string Message) TryPairViaWinRt(ulong address)
    {
        if (!GetLocalRadioInfo().Available)
        {
            return (false, Loc.Pick("Nenhum adaptador Bluetooth disponível.", "No Bluetooth radio available."));
        }

        string helper = Path.Combine(AppContext.BaseDirectory, PairHelperExe);
        return File.Exists(helper)
            ? RunPairHelper(helper, address)
            : TryPairViaWinRtPowerShell(address);
    }

    /// <summary>
    /// Runs the native WinRT custom-pairing helper (see Tools/BtPairHelper.cs). It answers the
    /// PairingRequested event, which Windows PowerShell cannot subscribe to.
    /// </summary>
    private static (bool Success, string Message) RunPairHelper(string helperPath, ulong address)
    {
        try
        {
            using var proc = new Process
            {
                StartInfo = new ProcessStartInfo
                {
                    FileName = helperPath,
                    Arguments = $"pair {address} {PairHelperTimeoutSeconds}",
                    UseShellExecute = false,
                    RedirectStandardOutput = true,
                    CreateNoWindow = true
                }
            };
            proc.Start();
            string output = proc.StandardOutput.ReadToEnd().Trim();
            if (!proc.WaitForExit((PairHelperTimeoutSeconds + 10) * 1000))
            {
                try { proc.Kill(); } catch (InvalidOperationException) { }
                return (false, Loc.Pick("O emparelhamento excedeu o tempo limite.", "Pair helper timed out."));
            }
            bool ok = proc.ExitCode == 0 && output.StartsWith("OK:", StringComparison.Ordinal);
            return (ok, string.IsNullOrEmpty(output) ? $"Pair helper exit {proc.ExitCode}" : output);
        }
        catch (Exception ex)
        {
            return (false, Loc.Pick($"Falha no assistente de emparelhamento: {ex.Message}", $"Pair helper failed: {ex.Message}"));
        }
    }

    private static (bool Success, string Message) TryPairViaWinRtPowerShell(ulong address)
    {
        string script = $@"
$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'
Add-Type -AssemblyName System.Runtime.WindowsRuntime
$asTaskGeneric = ([System.WindowsRuntimeSystemExtensions].GetMethods() | Where-Object {{ $_.Name -eq 'AsTask' -and $_.GetParameters().Count -eq 1 -and $_.GetParameters()[0].ParameterType.Name -eq 'IAsyncOperation`1' }})[0]
function Await($op, $type) {{
    $m = $asTaskGeneric.MakeGenericMethod($type)
    $t = $m.Invoke($null, @($op))
    $t.Wait(12000) | Out-Null
    if (-not $t.IsCompleted) {{ throw 'Timeout waiting for WinRT operation' }}
    if ($t.IsFaulted) {{ throw $t.Exception.InnerException }}
    return $t.Result
}}
$null = [Windows.Devices.Bluetooth.BluetoothDevice, Windows.Devices.Bluetooth, ContentType=WindowsRuntime]
$null = [Windows.Devices.Bluetooth.BluetoothLEDevice, Windows.Devices.Bluetooth, ContentType=WindowsRuntime]
$null = [Windows.Devices.Enumeration.DevicePairingResult, Windows.Devices.Enumeration, ContentType=WindowsRuntime]
$null = [Windows.Devices.Enumeration.DevicePairingKinds, Windows.Devices.Enumeration, ContentType=WindowsRuntime]
$null = [Windows.Devices.Enumeration.DevicePairingProtectionLevel, Windows.Devices.Enumeration, ContentType=WindowsRuntime]
$dev = Await ([Windows.Devices.Bluetooth.BluetoothDevice]::FromBluetoothAddressAsync([uint64]{address})) ([Windows.Devices.Bluetooth.BluetoothDevice])
$di = if ($dev) {{ $dev.DeviceInformation }} else {{ $null }}
if (-not $di) {{
    $le = Await ([Windows.Devices.Bluetooth.BluetoothLEDevice]::FromBluetoothAddressAsync([uint64]{address})) ([Windows.Devices.Bluetooth.BluetoothLEDevice])
    if ($le) {{ $di = $le.DeviceInformation }}
}}
if (-not $di) {{ Write-Output 'ERR:Device not found via WinRT'; exit 1 }}
if ($di.Pairing.IsPaired) {{ Write-Output 'OK:AlreadyPaired'; exit 0 }}
# Basic pairing: Windows PowerShell cannot subscribe to WinRT events (Custom.PairingRequested),
# but the Pro Controller uses 'Just Works', which the basic API handles without a handler.
$res = Await ($di.Pairing.PairAsync([Windows.Devices.Enumeration.DevicePairingProtectionLevel]::None)) ([Windows.Devices.Enumeration.DevicePairingResult])
if ($res.Status -eq 'Paired' -or $res.Status -eq 'AlreadyPaired') {{
    Write-Output ('OK:' + $res.Status)
    exit 0
}}
Write-Output ('ERR:' + $res.Status)
exit 2";

        string output = RunWinRtPowerShell(script, 15000);
        if (output.Contains("OK:", StringComparison.Ordinal))
        {
            return (true, output.Trim());
        }
        return (false, string.IsNullOrWhiteSpace(output) ? "WinRT pairing failed or timed out." : output.Trim());
    }

    private static string RunWinRtPowerShell(string script, int timeoutMs)
    {
        try
        {
            byte[] utf16 = System.Text.Encoding.Unicode.GetBytes(script);
            string encoded = Convert.ToBase64String(utf16);
            using var proc = new Process
            {
                StartInfo = new ProcessStartInfo
                {
                    FileName = "powershell.exe",
                    Arguments = $"-NoProfile -NonInteractive -ExecutionPolicy Bypass -EncodedCommand {encoded}",
                    UseShellExecute = false,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    CreateNoWindow = true
                }
            };
            proc.Start();
            string stdout = proc.StandardOutput.ReadToEnd();
            string stderr = proc.StandardError.ReadToEnd();
            if (!proc.WaitForExit(timeoutMs))
            {
                try { proc.Kill(); } catch (InvalidOperationException) { /* already exited */ }
                return "Timeout";
            }
            return string.IsNullOrWhiteSpace(stdout) ? CleanPowerShellError(stderr) : stdout;
        }
        catch (Exception ex)
        {
            return ex.Message;
        }
    }

    /// <summary>
    /// Turns PowerShell's serialized CLIXML error stream into the first readable error line.
    /// </summary>
    private static string CleanPowerShellError(string stderr)
    {
        if (string.IsNullOrWhiteSpace(stderr) || !stderr.Contains("CLIXML", StringComparison.Ordinal))
        {
            return stderr;
        }

        var matches = System.Text.RegularExpressions.Regex.Matches(stderr, "<S S=\"Error\">(.*?)</S>");
        var text = new System.Text.StringBuilder();
        foreach (System.Text.RegularExpressions.Match m in matches)
        {
            text.Append(m.Groups[1].Value.Replace("_x000D__x000A_", " "));
        }
        string clean = System.Net.WebUtility.HtmlDecode(text.ToString()).Trim();
        int cut = clean.IndexOf(" At line:", StringComparison.Ordinal);
        if (cut > 0) clean = clean.Substring(0, cut);
        return clean.Length == 0 ? "PowerShell error (no details)." : clean;
    }

    private const int HidCycleDelayMs = 350;
    private const int DisconnectHoldMs = 2000;

    public static (bool Success, string Message) ReconnectHidService(ulong address) => CycleHidService(address, HidCycleDelayMs);

    /// <summary>
    /// Drops the Bluetooth HID link so the controller powers itself off (PlayStation pads have no power-off command),
    /// then re-enables the service after <see cref="DisconnectHoldMs"/> so the controller reconnects with its PS button.
    /// </summary>
    public static (bool Success, string Message) DisconnectHid(ulong address) => CycleHidService(address, DisconnectHoldMs);

    private static (bool Success, string Message) CycleHidService(ulong address, int offDelayMs)
    {
        IntPtr hRadio = OpenPrimaryRadio(out _);
        if (hRadio == IntPtr.Zero)
        {
            return (false, Loc.Pick("Nenhum adaptador Bluetooth encontrado.", "No Bluetooth radio found."));
        }

        try
        {
            var devInfo = new BLUETOOTH_DEVICE_INFO
            {
                dwSize = (uint)Marshal.SizeOf<BLUETOOTH_DEVICE_INFO>(),
                Address = address
            };
            uint getErr = BluetoothGetDeviceInfo(hRadio, ref devInfo);
            if (getErr != 0)
            {
                return (false, Loc.Pick($"Não foi possível ler o dispositivo (Win32 {getErr}).", $"BluetoothGetDeviceInfo failed (Win32 {getErr})."));
            }

            Guid hidGuid = HumanInterfaceDeviceServiceClassUuid;
            BluetoothSetServiceState(hRadio, ref devInfo, ref hidGuid, BLUETOOTH_SERVICE_DISABLE);
            System.Threading.Thread.Sleep(offDelayMs);
            uint enableErr = BluetoothSetServiceState(hRadio, ref devInfo, ref hidGuid, BLUETOOTH_SERVICE_ENABLE);
            if (enableErr != 0)
            {
                return (false, Loc.Pick($"Não foi possível ativar o serviço HID (Win32 {enableErr}).", $"BluetoothSetServiceState(ENABLE) failed (Win32 {enableErr})."));
            }

            return (true, Loc.Pick("Serviço HID reiniciado.", "HID service cycled cleanly."));
        }
        finally
        {
            CloseHandle(hRadio);
        }
    }

    public static (bool Success, string Message) UnpairDevice(ulong address)
    {
        ulong addr = address;
        uint err = BluetoothRemoveDevice(ref addr);
        return err == 0
            ? (true, Loc.Pick("Dispositivo removido do Bluetooth do Windows.", "Device removed from Windows Bluetooth cache."))
            : (false, Loc.Pick($"Não foi possível remover o dispositivo (Win32 {err}).", $"BluetoothRemoveDevice failed (Win32 {err})."));
    }

    public static void OpenWindowsBluetoothSettings()
    {
        try
        {
            Process.Start(new ProcessStartInfo("ms-settings:bluetooth") { UseShellExecute = true });
        }
        catch (System.ComponentModel.Win32Exception ex)
        {
            AppLog.Warn("Bluetooth", Loc.Pick("Não foi possível abrir as Definições de Bluetooth do Windows", "Could not open Windows Bluetooth settings"), ex);
        }
    }

    private static IntPtr OpenPrimaryRadio(out BLUETOOTH_RADIO_INFO radioInfo)
    {
        radioInfo = new BLUETOOTH_RADIO_INFO
        {
            dwSize = (uint)Marshal.SizeOf<BLUETOOTH_RADIO_INFO>()
        };

        var p = new BLUETOOTH_FIND_RADIO_PARAMS
        {
            dwSize = (uint)Marshal.SizeOf<BLUETOOTH_FIND_RADIO_PARAMS>()
        };

        IntPtr hFind = BluetoothFindFirstRadio(ref p, out IntPtr hRadio);
        if (hFind == IntPtr.Zero)
        {
            return IntPtr.Zero;
        }

        try
        {
            if (hRadio != IntPtr.Zero)
            {
                BluetoothGetRadioInfo(hRadio, ref radioInfo);
                return hRadio;
            }
            return IntPtr.Zero;
        }
        finally
        {
            BluetoothFindRadioClose(hFind);
        }
    }
}
