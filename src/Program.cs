using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.NetworkInformation;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using BetterJoyForCemu.Collections;
using Nefarius.ViGEm.Client;
using Nefarius.ViGEm.Client.Exceptions;
using WindowsInput;
using WindowsInput.Events;
using WindowsInput.Events.Sources;

namespace BetterJoyForCemu;

internal static class Program
{
    public static PhysicalAddress btMAC = new(new byte[6]);
    public static UdpServer server;
    public static ViGEmClient emClient;
    public static JoyconManager mgr;
    public static SonyPadManager sony;
    internal static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(2) };

    private static string pid;
    private static MainForm form;

    public static bool useHIDG = AppSettings.GetBool("UseHIDG", false);
    public static readonly ConcurrentList<_3rdPartyControllers.SController> thirdPartyCons = new();

    private static IKeyboardEventSource keyboard;
    private static IMouseEventSource mouse;
    private const string appGuid = "1bf709e9-c133-41df-933a-c9ff3f664c7b";

    /// <summary>True when launched by "Start with Windows" (--tray): start hidden in the tray.</summary>
    public static bool StartedMinimized { get; private set; }

    [STAThread]
    private static void Main(string[] args)
    {
        StartedMinimized = Array.Exists(args, a => string.Equals(a, StartupManager.TrayArgument, StringComparison.OrdinalIgnoreCase));
        Elevation.WaitForPreviousInstance(args);
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
            LogCrash("AppDomain.UnhandledException", e.ExceptionObject as Exception);
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
        Application.ThreadException += (_, e) =>
            LogCrash("Application.ThreadException", e.Exception);

        // Preserve OS UI language before normalizing numeric parsing to InvariantCulture across ALL threads.
        Loc.Init(CultureInfo.CurrentUICulture);
        CultureInfo.DefaultThreadCurrentCulture = CultureInfo.InvariantCulture;
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;

        HIDapi.EnsureLoaded();
        SetupDllPath();

        using Mutex mutex = new(initiallyOwned: false, "Global\\" + appGuid);
        if (!mutex.WaitOne(0, exitContext: false))
        {
            MessageBox.Show(Loc.Pick("O BetterJoy já está aberto.", "BetterJoy is already running."), "BetterJoy");
            return;
        }

        Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        form = new MainForm();
        Application.Run(form);
    }

    private static void LogCrash(string source, Exception ex) => AppLog.Error(source, ex);

    public static void Start()
    {
        pid = Process.GetCurrentProcess().Id.ToString(CultureInfo.InvariantCulture);

        if (AppSettings.GetBool("UseHidHide", true) && HidHideHelper.IsInstalled())
        {
            if (HidHideHelper.EnsureAppWhitelisted(out string hhMsg))
            {
                form?.AppendTextBox(hhMsg + "\r\n");
            }
            int restored = HidHideHelper.RestoreStaleHiddenDevices();
            if (restored > 0)
            {
                form?.AppendTextBox(Loc.Pick($"HidHide: {restored} dispositivo(s) da sessão anterior voltaram a ficar visíveis.\r\n", $"HidHide: {restored} device(s) from the previous session are visible again.\r\n"));
            }
        }

        if (useHIDG)
        {
            form?.AppendTextBox(Loc.Pick("HidGuardian ativa.\r\n", "HidGuardian is enabled.\r\n"));
            try
            {
                using var scProc = Process.Start(new ProcessStartInfo("sc.exe", "start \"HidCerberus Service\"")
                {
                    UseShellExecute = false,
                    CreateNoWindow = true
                });
                scProc?.WaitForExit(3000);
            }
            catch
            {
                form?.AppendTextBox(Loc.Pick("Não foi possível iniciar a HidGuardian; a continuar sem ela.\r\n", "Unable to start HidGuardian - continuing without it.\r\n"));
                useHIDG = false;
            }

            if (useHIDG && AppSettings.GetBool("PurgeWhitelist", false))
            {
                try { using var _ = Http.GetAsync("http://localhost:26762/api/v1/hidguardian/whitelist/purge/").GetAwaiter().GetResult(); }
                catch { useHIDG = false; }
            }
            if (useHIDG)
            {
                try { using var _ = Http.GetAsync("http://localhost:26762/api/v1/hidguardian/whitelist/add/" + pid).GetAwaiter().GetResult(); }
                catch { useHIDG = false; }
            }
        }

        if (AppSettings.GetBool("ShowAsXInput", true) || AppSettings.GetBool("ShowAsDS4", false))
        {
            try
            {
                emClient = new ViGEmClient();
            }
            catch (VigemBusNotFoundException)
            {
                form?.AppendTextBox(Loc.Pick("Driver ViGEmBus não encontrado. Instale-o a partir da pasta Drivers.\r\n", "ViGEmBus driver not found. Install ViGEmBus from the Drivers folder.\r\n"));
            }
            catch (Exception ex)
            {
                form?.AppendTextBox(Loc.Pick($"Não foi possível iniciar o ViGEmBus: {ex.Message}\r\n", $"Could not initialize ViGEmBus: {ex.Message}\r\n"));
            }
        }

        // Resolve local Bluetooth MAC reliably across any Windows language (including Portuguese Windows).
        BluetoothRadioStatus radio = BluetoothManager.GetLocalRadioInfo();
        if (radio.Available)
        {
            btMAC = radio.MacAddress;
            form?.AppendTextBox(Loc.Pick($"Adaptador Bluetooth pronto: {radio.Name} ({radio.FormattedMac})\r\n", $"Bluetooth adapter ready: {radio.Name} ({radio.FormattedMac})\r\n"));
        }
        else
        {
            foreach (NetworkInterface ni in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (ni.NetworkInterfaceType != NetworkInterfaceType.FastEthernetFx &&
                    ni.NetworkInterfaceType != NetworkInterfaceType.Wireless80211 &&
                    (ni.Name.Contains("Bluetooth", StringComparison.OrdinalIgnoreCase) ||
                     ni.Description.Contains("Bluetooth", StringComparison.OrdinalIgnoreCase)))
                {
                    btMAC = ni.GetPhysicalAddress();
                    break;
                }
            }
        }

        using (var customForm = new _3rdPartyControllers())
        {
            customForm.CopyCustomControllers();
        }

        ProfileManager.Init();

        mgr = new JoyconManager { form = form };
        mgr.Awake();
        mgr.Start();
        System.Threading.Tasks.Task.Run(() => mgr.CheckForNewControllers());

        sony = new SonyPadManager(() => mgr.AllocatePadId());
        server = new UdpServer(AllMotionPads) { form = form };
        string ipStr = AppSettings.GetString("IP", "127.0.0.1");
        if (!IPAddress.TryParse(ipStr, out IPAddress ip)) ip = IPAddress.Loopback;
        int port = AppSettings.GetInt("Port", 26760);
        server.Start(ip, port);

        try
        {
            keyboard = Capture.Global.KeyboardAsync();
            keyboard.KeyEvent += Keyboard_KeyEvent;
            mouse = Capture.Global.MouseAsync();
            mouse.MouseEvent += Mouse_MouseEvent;
        }
        catch (Exception ex)
        {
            AppLog.Warn("Input", Loc.Pick("Captura global de teclado/rato indisponível: atalhos de teclado para botões não vão funcionar", "Global keyboard/mouse capture unavailable: keyboard shortcuts for buttons will not work"), ex);
        }

        form?.AppendTextBox(Loc.Pick("Tudo pronto.\r\n", "All systems go.\r\n"));
    }

    private static void Mouse_MouseEvent(object sender, EventSourceEventArgs<MouseEvent> e)
    {
        if (mgr == null) return;
        if (e.Data.ButtonDown != null)
        {
            string resetMouse = Config.Value("reset_mouse");
            if (resetMouse.StartsWith("mse_", StringComparison.Ordinal) &&
                int.TryParse(resetMouse.Substring(4), out int rBtn) &&
                e.Data.ButtonDown.Button == (ButtonCode)rBtn)
            {
                Simulate.Events().MoveTo(Screen.PrimaryScreen.Bounds.Width / 2, Screen.PrimaryScreen.Bounds.Height / 2).Invoke();
            }

            string activeGyro = Config.Value("active_gyro");
            if (activeGyro.StartsWith("mse_", StringComparison.Ordinal) &&
                int.TryParse(activeGyro.Substring(4), out int aBtn) &&
                e.Data.ButtonDown.Button == (ButtonCode)aBtn)
            {
                foreach (Joycon item in mgr.j.ToArray()) item.active_gyro = true;
            }
        }

        if (e.Data.ButtonUp != null)
        {
            string activeGyro = Config.Value("active_gyro");
            if (activeGyro.StartsWith("mse_", StringComparison.Ordinal) &&
                int.TryParse(activeGyro.Substring(4), out int aBtn) &&
                e.Data.ButtonUp.Button == (ButtonCode)aBtn)
            {
                foreach (Joycon item in mgr.j.ToArray()) item.active_gyro = false;
            }
        }
    }

    private static void Keyboard_KeyEvent(object sender, EventSourceEventArgs<KeyboardEvent> e)
    {
        if (mgr == null) return;
        if (e.Data.KeyDown != null)
        {
            string resetMouse = Config.Value("reset_mouse");
            if (resetMouse.StartsWith("key_", StringComparison.Ordinal) &&
                int.TryParse(resetMouse.Substring(4), out int rKey) &&
                (int)e.Data.KeyDown.Key == rKey)
            {
                Simulate.Events().MoveTo(Screen.PrimaryScreen.Bounds.Width / 2, Screen.PrimaryScreen.Bounds.Height / 2).Invoke();
            }

            string activeGyro = Config.Value("active_gyro");
            if (activeGyro.StartsWith("key_", StringComparison.Ordinal) &&
                int.TryParse(activeGyro.Substring(4), out int aKey) &&
                (int)e.Data.KeyDown.Key == aKey)
            {
                foreach (Joycon item in mgr.j.ToArray()) item.active_gyro = true;
            }
        }

        if (e.Data.KeyUp != null)
        {
            string activeGyro = Config.Value("active_gyro");
            if (activeGyro.StartsWith("key_", StringComparison.Ordinal) &&
                int.TryParse(activeGyro.Substring(4), out int aKey) &&
                (int)e.Data.KeyUp.Key == aKey)
            {
                foreach (Joycon item in mgr.j.ToArray()) item.active_gyro = false;
            }
        }
    }

    /// <summary>Every controller that can feed the DSU motion server (Nintendo + PlayStation).</summary>
    private static IReadOnlyList<BetterJoyForCemu.Controller.IMotionPad> AllMotionPads()
    {
        var pads = new List<BetterJoyForCemu.Controller.IMotionPad>();
        if (mgr?.j != null) pads.AddRange(mgr.j.ToArray());
        if (sony != null) pads.AddRange(sony.Pads);
        return pads;
    }

    public static void Stop()
    {
        if (useHIDG)
        {
            try { using var _ = Http.GetAsync("http://localhost:26762/api/v1/hidguardian/whitelist/remove/" + pid).GetAwaiter().GetResult(); }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
            {
                AppLog.Warn("HidGuardian", "Não foi possível remover o BetterJoy da whitelist da HidGuardian", ex, toUi: false);
            }

            if (AppSettings.GetBool("PurgeAffectedDevices", false))
            {
                try { using var _ = Http.GetAsync("http://localhost:26762/api/v1/hidguardian/affected/purge/").GetAwaiter().GetResult(); }
                catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
                {
                    AppLog.Warn("HidGuardian", "Não foi possível limpar a lista de dispositivos da HidGuardian", ex, toUi: false);
                }
            }
        }

        keyboard?.Dispose();
        mouse?.Dispose();
        server?.Stop();
        sony?.Dispose();
        mgr?.OnApplicationQuit();
        emClient?.Dispose();
    }

    private static void SetupDllPath()
    {
        string dir = Path.Combine(AppContext.BaseDirectory, Environment.Is64BitProcess ? "x64" : "x86");
        string path = Environment.GetEnvironmentVariable("PATH") ?? string.Empty;
        Environment.SetEnvironmentVariable("PATH", dir + ";" + path);
    }
}
