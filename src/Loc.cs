using System;
using System.Collections.Generic;
using System.Globalization;

namespace BetterJoyForCemu;

/// <summary>
/// Lightweight localization provider supporting Portuguese (pt) and English (en).
/// </summary>
public static class Loc
{
    public static bool IsPortuguese { get; private set; }

    /// <summary>Inline translation for one-off UI texts: returns <paramref name="pt"/> or <paramref name="en"/>.</summary>
    public static string Pick(string pt, string en) => IsPortuguese ? pt : en;

    public static void Init(CultureInfo osUiCulture)
    {
        string pref = AppSettings.GetString("Language", "auto").Trim().ToLowerInvariant();
        IsPortuguese = pref switch
        {
            "pt" => true,
            "en" => false,
            _ => osUiCulture.TwoLetterISOLanguageName.Equals("pt", StringComparison.OrdinalIgnoreCase)
        };
    }

    private static readonly Dictionary<string, (string Pt, string En)> _strings = new()
    {
        ["app_title"] = ("BetterJoy v8.0 • Edição Bluetooth & Perfis", "BetterJoy v8.0 • Bluetooth & Profiles Edition"),
        ["connected_controllers"] = ("Comandos Ligados", "Connected Controllers"),
        ["locate"] = ("Vibrar", "Locate"),
        ["info_short"] = ("Info", "Info"),
        ["poweroff_short"] = ("Desligar", "Off"),
        ["poweroff_all"] = ("Desligar Todos", "Power Off All"),
        ["bluetooth_btn"] = ("Bluetooth", "Bluetooth"),
        ["map_buttons"] = ("Botões", "Map Buttons"),
        ["add_controllers"] = ("3.ª Marca", "3rd Party"),
        ["calibrate"] = ("Calibrar", "Calibrate"),
        ["hidhide_btn"] = ("HidHide", "HidHide"),
        ["passive_scan"] = ("Procura Automática", "Passive Scan"),
        ["start_in_tray"] = ("Iniciar na Bandeja", "Start in Tray"),
        ["clear_log"] = ("Limpar", "Clear"),
        ["config_title"] = ("Definições", "Config"),
        ["apply_restart"] = ("Aplicar e Reiniciar", "Apply & Restart"),
        ["apply"] = ("Aplicar", "Apply"),
        ["close"] = ("Fechar", "Close"),
        ["okay"] = ("Guardar", "Okay"),
        ["exit"] = ("Sair", "Exit"),
        ["profile_lbl"] = ("Perfil:", "Profile:"),
        ["profile_save"] = ("Guardar...", "Save..."),
        ["profile_import"] = ("Carregar...", "Load..."),
        ["inactivity_lbl"] = ("Auto-Desligar:", "Auto-Off:"),
        ["inactivity_never"] = ("Nunca", "Never"),
        ["open_bt_tooltip"] = ("Abrir Gestor Bluetooth (parear, ligar e reparar comandos)", "Open Bluetooth Manager (pair, connect, and repair controllers)"),
        ["con_tooltip"] = ("Clique para juntar/separar Joy-Cons • Clique direito para mais opções", "Click to join/split Joy-Cons • Right-click for more options"),
        ["ctx_info"] = ("Ver Informações e Testar", "Controller Info & Live Test"),
        ["ctx_locate"] = ("Localizar (Vibrar)", "Locate (Rumble)"),
        ["ctx_split_join"] = ("Separar / Juntar Joy-Cons", "Split / Join Joy-Cons"),
        ["ctx_recenter_gyro"] = ("Recentrar Giroscópio", "Recenter Gyro"),
        ["ctx_calibrate"] = ("Calibrar Analógicos e Gyro...", "Calibrate Sticks & Gyro..."),
        ["ctx_poweroff"] = ("Desligar Comando (Poupar Bateria)", "Power Off Controller (Save Battery)"),
        ["tray_tip"] = ("Duplo clique no ícone da bandeja para restaurar!", "Double click the tray icon to restore!"),
        ["low_battery"] = ("Comando {0} ({1}) - bateria fraca ({2}%)!", "Controller {0} ({1}) - low battery ({2}%)!"),
        ["bt_status_ok"] = ("BT: Ativo ({0})", "BT: Ready ({0})"),
        ["bt_status_off"] = ("BT: Indisponível", "BT: Unavailable"),
        ["vigem_ok"] = ("ViGEm: OK", "ViGEm: OK"),
        ["vigem_missing"] = ("ViGEm: Em falta!", "ViGEm: Missing!"),
        ["hidhide_ok"] = ("HidHide: Ativo", "HidHide: Active"),
        ["hidhide_missing"] = ("HidHide: Não instalado", "HidHide: Not installed"),
        ["udp_on"] = ("UDP: {0}:{1}", "UDP: {0}:{1}"),
        ["udp_off"] = ("UDP: Desligado", "UDP: Off"),
        ["bt_mgr_title"] = ("Gestor Bluetooth — Comandos Switch", "Bluetooth Manager — Switch Controllers"),
        ["bt_adapter_lbl"] = ("Adaptador Bluetooth:", "Bluetooth Adapter:"),
        ["bt_instructions"] = ("Para emparelhar: mantenha premido o botão Sync (junto ao USB-C no Pro Controller ou no carril do Joy-Con) até as luzes piscarem, depois clique em 'Procurar Comandos'.",
                               "To pair: hold the small Sync button (next to USB-C on Pro Controller or on the Joy-Con rail) until the LEDs flash, then click 'Scan Controllers'."),
        ["bt_scan"] = ("Procurar Comandos (5s)", "Scan Controllers (5s)"),
        ["bt_scanning"] = ("A procurar por Bluetooth...", "Scanning via Bluetooth..."),
        ["bt_refresh"] = ("Atualizar Lista", "Refresh List"),
        ["bt_pair_connect"] = ("Emparelhar / Ligar", "Pair & Connect"),
        ["bt_reconnect_hid"] = ("Reconectar HID", "Reconnect HID"),
        ["bt_repair"] = ("Reparar Ligação", "Repair Pairing"),
        ["bt_unpair"] = ("Remover Emparelhamento", "Unpair / Clear Cache"),
        ["bt_win_settings"] = ("Definições BT do Windows", "Windows BT Settings"),
        ["bt_show_all"] = ("Mostrar todos os dispositivos Bluetooth", "Show all Bluetooth devices"),
        ["bt_col_name"] = ("Nome", "Name"),
        ["bt_col_mac"] = ("Endereço MAC", "MAC Address"),
        ["bt_col_state"] = ("Estado", "Status"),
        ["bt_col_type"] = ("Tipo", "Type"),
        ["bt_state_connected"] = ("Ligado", "Connected"),
        ["bt_state_paired"] = ("Emparelhado", "Paired"),
        ["bt_state_discovered"] = ("Descoberto", "Discovered"),
        ["bt_type_controller"] = ("Comando", "Controller"),
        ["bt_type_other"] = ("Outro", "Other"),
        ["profile_edit"] = ("Editar...", "Edit..."),
        ["start_with_win"] = ("Iniciar c/ Windows", "Start w/ Windows"),
        ["theme_lbl"] = ("Tema:", "Theme:"),
        ["add3_title"] = ("Adicionar Comandos de 3.ª Marca (USB e Bluetooth)", "Add 3rd-Party Controllers (USB & Bluetooth)"),
        ["add3_all"] = ("Todos os Dispositivos HID", "All HID Devices"),
        ["add3_saved"] = ("Comandos Configurados", "Configured Switch Controllers"),
        ["add3_type"] = ("Tipo", "Type"),
        ["add3_match_any"] = ("Aplicar a USB e Bluetooth (ignorar nº série)", "Match USB & Bluetooth (ignore serial)"),
        ["add3_show_all_hid"] = ("Mostrar todos HID (não só comandos)", "Show all HID devices (not just gamepads)"),
        ["add3_refresh"] = ("Atualizar", "Refresh"),
        ["reassign_title"] = ("Mapear Botões Especiais", "Map Special Buttons"),
        ["info_title"] = ("Informação e Diagnóstico do Comando", "Controller Telemetry & Live Test"),
        ["cal_title"] = ("Calibração Completa — Analógicos e Giroscópio", "Full Calibration — Analog Sticks & Gyroscope"),
        ["cal_need_one"] = ("Ligue pelo menos um comando para calibrar.", "Please connect at least one controller to calibrate."),
        ["cal_flat"] = ("Mantenha o comando imóvel numa superfície plana... {0}s", "Please keep the controller flat and still... {0}s"),
        ["cal_running"] = ("A recolher amostras do giroscópio e acelerómetro...", "Sampling gyroscope and accelerometer..."),
        ["cal_done"] = ("Calibração guardada e aplicada!", "Calibration saved and applied!")
    };

    public static string T(string key) =>
        _strings.TryGetValue(key, out var pair) ? (IsPortuguese ? pair.Pt : pair.En) : key;

    public static string F(string key, params object[] args) => string.Format(T(key), args);
}
