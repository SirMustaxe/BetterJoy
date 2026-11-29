using System;
using System.Reflection;
using System.Runtime.InteropServices;
using BetterJoyForCemu;

namespace BetterJoy.Tests;

/// <summary>HID path parsing, MAC formatting and native API binding (prelink) for bthprops.cpl / hidapi.dll.</summary>
public static class DeviceTests
{
    private const string BtProPath =
        @"\\?\hid#{00001124-0000-1000-8000-00805f9b34fb}_vid&0002057e_pid&2009#9&2f4b1c4a&0&0000#{4d1e55b2-f16f-11cf-88cb-001111000030}";
    private const string UsbProPath =
        @"\\?\hid#vid_057e&pid_2009#7&35c399e5&0&0000#{4d1e55b2-f16f-11cf-88cb-001111000030}";

    [Test]
    public static void IsBluetoothPath_DetectsTransport()
    {
        Assert.True(HIDapi.IsBluetoothPath(BtProPath), "BT path");
        Assert.False(HIDapi.IsBluetoothPath(UsbProPath), "USB path");
        Assert.False(HIDapi.IsBluetoothPath(null), "null");
    }

    [Test]
    public static void ExtractMacOrSerial_NormalisesMacSerial()
    {
        Assert.Equal("0123456789ab", HIDapi.ExtractMacOrSerial("01:23:45:67:89:AB", ""));
        Assert.Equal("000000000001", HIDapi.ExtractMacOrSerial("000000000001", ""));
        Assert.Equal("ABC", HIDapi.ExtractMacOrSerial(" ABC ", ""));
    }

    [Test]
    public static void HidPathToInstanceId_ConvertsForHidHide()
    {
        Assert.Equal(@"HID\VID_057E&PID_2009\7&35C399E5&0&0000", HidHideHelper.HidPathToInstanceId(UsbProPath));
        Assert.Equal(string.Empty, HidHideHelper.HidPathToInstanceId(""));
    }

    [Test]
    public static void FormatMac_BigEndianColonSeparated()
    {
        ulong addr = 0x0123456789AB;
        Assert.Equal("01:23:45:67:89:AB", BluetoothManager.FormatMac(addr));
        Assert.Equal("0123456789ab", BluetoothManager.FormatCompactMac(addr));
        Assert.Equal("00:00:00:00:00:00", BluetoothManager.FormatMac(0));
    }

    [Test]
    public static void IsLikelyControllerDevice_ByNameOrClass()
    {
        Assert.True(BluetoothManager.IsLikelyControllerDevice("Pro Controller", 0));
        Assert.True(BluetoothManager.IsLikelyControllerDevice("Joy-Con (L)", 0));
        Assert.True(BluetoothManager.IsLikelyControllerDevice("", 0x000508), "peripheral/gamepad class");
        Assert.False(BluetoothManager.IsLikelyControllerDevice("Headphones", 0x240404));
    }

    /// <summary>
    /// Binds every [DllImport] of BluetoothManager. A wrong DLL or entry point (e.g. BluetoothAuthenticateDeviceEx
    /// imported from BluetoothAPIs.dll, which does not export it) fails here instead of at pairing time.
    /// </summary>
    [Test]
    public static void Prelink_BluetoothNativeApis()
    {
        foreach (MethodInfo m in typeof(BluetoothManager).GetMethods(BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Static))
        {
            if (m.GetCustomAttribute<DllImportAttribute>() == null) continue;
            try
            {
                Marshal.Prelink(m);
            }
            catch (Exception ex) when (ex is EntryPointNotFoundException or DllNotFoundException)
            {
                throw new AssertionException($"{m.Name}: {ex.Message}");
            }
        }
    }

    [Test]
    public static void Prelink_HidApi()
    {
        HIDapi.EnsureLoaded();
        foreach (MethodInfo m in typeof(HIDapi).GetMethods(BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Static))
        {
            if (m.GetCustomAttribute<DllImportAttribute>() == null) continue;
            try
            {
                Marshal.Prelink(m);
            }
            catch (Exception ex) when (ex is EntryPointNotFoundException or DllNotFoundException)
            {
                throw new AssertionException($"{m.Name}: {ex.Message}");
            }
        }
    }
}
