// BtPairHelper - native WinRT Bluetooth pairing helper for BetterJoy.
//
// Built by build.ps1 with the .NET Framework csc.exe that ships with Windows, which projects WinRT natively.
// This gives BetterJoy the same "custom pairing" (ConfirmOnly / Just Works) flow the Windows Settings wizard uses,
// without needing the Microsoft.Windows.SDK.NET NuGet package (the main build is offline).
//
// Usage:  BtPairHelper.exe pair <bluetooth-address-as-decimal> [timeoutSeconds]
// Output: one line, "OK:<status>" (exit 0) or "ERR:<reason>" (exit != 0).
using System;
using System.Threading.Tasks;
using Windows.Devices.Bluetooth;
using Windows.Devices.Enumeration;

internal static class BtPairHelper
{
    private const int ExitOk = 0;
    private const int ExitUsage = 1;
    private const int ExitNotFound = 2;
    private const int ExitFailed = 3;
    private const int DefaultTimeoutSeconds = 25;
    private const string NintendoDefaultPin = "0000";

    private static int Main(string[] args)
    {
        ulong address;
        if (args.Length < 2 || args[0] != "pair" || !ulong.TryParse(args[1], out address) || address == 0)
        {
            Console.WriteLine("ERR:Usage: BtPairHelper.exe pair <address-decimal> [timeoutSeconds]");
            return ExitUsage;
        }

        int timeoutSeconds;
        if (args.Length < 3 || !int.TryParse(args[2], out timeoutSeconds) || timeoutSeconds <= 0)
        {
            timeoutSeconds = DefaultTimeoutSeconds;
        }

        try
        {
            return Pair(address, TimeSpan.FromSeconds(timeoutSeconds));
        }
        catch (AggregateException ex)
        {
            Console.WriteLine("ERR:" + ex.GetBaseException().Message.Trim());
            return ExitFailed;
        }
        catch (Exception ex)
        {
            Console.WriteLine("ERR:" + ex.Message.Trim());
            return ExitFailed;
        }
    }

    private static int Pair(ulong address, TimeSpan timeout)
    {
        DeviceInformation info = FindDeviceInformation(address, timeout);
        if (info == null)
        {
            Console.WriteLine("ERR:Device not found (is it in Sync mode?)");
            return ExitNotFound;
        }

        if (info.Pairing.IsPaired)
        {
            Console.WriteLine("OK:AlreadyPaired");
            return ExitOk;
        }

        DeviceInformationCustomPairing custom = info.Pairing.Custom;
        custom.PairingRequested += OnPairingRequested;
        try
        {
            DevicePairingKinds kinds = DevicePairingKinds.ConfirmOnly
                                     | DevicePairingKinds.ConfirmPinMatch
                                     | DevicePairingKinds.ProvidePin;
            Task<DevicePairingResult> task = custom.PairAsync(kinds, DevicePairingProtectionLevel.None).AsTask();
            if (!task.Wait(timeout))
            {
                Console.WriteLine("ERR:Timeout");
                return ExitFailed;
            }

            DevicePairingResultStatus status = task.Result.Status;
            bool ok = status == DevicePairingResultStatus.Paired || status == DevicePairingResultStatus.AlreadyPaired;
            Console.WriteLine((ok ? "OK:" : "ERR:") + status);
            return ok ? ExitOk : ExitFailed;
        }
        finally
        {
            custom.PairingRequested -= OnPairingRequested;
        }
    }

    private static DeviceInformation FindDeviceInformation(ulong address, TimeSpan timeout)
    {
        Task<BluetoothDevice> classic = BluetoothDevice.FromBluetoothAddressAsync(address).AsTask();
        if (classic.Wait(timeout) && classic.Result != null)
        {
            return classic.Result.DeviceInformation;
        }

        Task<BluetoothLEDevice> le = BluetoothLEDevice.FromBluetoothAddressAsync(address).AsTask();
        if (le.Wait(timeout) && le.Result != null)
        {
            return le.Result.DeviceInformation;
        }
        return null;
    }

    private static void OnPairingRequested(DeviceInformationCustomPairing sender, DevicePairingRequestedEventArgs args)
    {
        // Nintendo controllers use "Just Works" (ConfirmOnly); legacy ones may ask for PIN 0000.
        if (args.PairingKind == DevicePairingKinds.ProvidePin)
        {
            args.Accept(NintendoDefaultPin);
        }
        else
        {
            args.Accept();
        }
    }
}
