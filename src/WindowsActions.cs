using System;
using System.Collections.Generic;
using System.Globalization;
using WindowsInput;
using WindowsInput.Events;

namespace BetterJoyForCemu;

/// <summary>
/// A Windows action a controller button can trigger. <see cref="Code"/> uses BetterJoy's mapping syntax:
/// "0" (none / pass-through), "key_NN" (one virtual key), "combo_A+B+C" (hold A, B... then tap the last key).
/// </summary>
public sealed record WindowsAction(string Label, string Code)
{
    public override string ToString() => Label;
}

public static class WindowsActions
{
    public const string None = "0";
    private const string KeyPrefix = "key_";
    private const string ComboPrefix = "combo_";

    // Virtual-key codes (WinUser.h).
    private const int VK_TAB = 0x09, VK_SHIFT = 0x10, VK_MENU = 0x12, VK_SNAPSHOT = 0x2C, VK_LWIN = 0x5B;
    private const int VK_VOLUME_MUTE = 0xAD, VK_VOLUME_DOWN = 0xAE, VK_VOLUME_UP = 0xAF;
    private const int VK_MEDIA_NEXT = 0xB0, VK_MEDIA_PREV = 0xB1, VK_MEDIA_PLAY_PAUSE = 0xB3;
    private const int VK_D = 0x44, VK_G = 0x47, VK_S = 0x53, VK_R = 0x52, VK_ALT_F4 = 0x73;

    public static IReadOnlyList<WindowsAction> Catalog { get; } = new[]
    {
        new WindowsAction(Loc.Pick("Nenhuma (botão normal)", "None (normal button)"), None),
        new WindowsAction("PrintScreen", Key(VK_SNAPSHOT)),
        new WindowsAction(Loc.Pick("Recorte de ecrã (Win+Shift+S)", "Screen snip (Win+Shift+S)"), Combo(VK_LWIN, VK_SHIFT, VK_S)),
        new WindowsAction("Xbox Game Bar (Win+G)", Combo(VK_LWIN, VK_G)),
        new WindowsAction(Loc.Pick("Gravar últimos 30s (Win+Alt+G)", "Record last 30s (Win+Alt+G)"), Combo(VK_LWIN, VK_MENU, VK_G)),
        new WindowsAction(Loc.Pick("Gravar / parar (Win+Alt+R)", "Record / stop (Win+Alt+R)"), Combo(VK_LWIN, VK_MENU, VK_R)),
        new WindowsAction("Alt+Tab", Combo(VK_MENU, VK_TAB)),
        new WindowsAction(Loc.Pick("Ambiente de trabalho (Win+D)", "Desktop (Win+D)"), Combo(VK_LWIN, VK_D)),
        new WindowsAction(Loc.Pick("Fechar janela (Alt+F4)", "Close window (Alt+F4)"), Combo(VK_MENU, VK_ALT_F4)),
        new WindowsAction(Loc.Pick("Multimédia: Play/Pausa", "Media: Play/Pause"), Key(VK_MEDIA_PLAY_PAUSE)),
        new WindowsAction(Loc.Pick("Multimédia: Seguinte", "Media: Next"), Key(VK_MEDIA_NEXT)),
        new WindowsAction(Loc.Pick("Multimédia: Anterior", "Media: Previous"), Key(VK_MEDIA_PREV)),
        new WindowsAction("Volume +", Key(VK_VOLUME_UP)),
        new WindowsAction("Volume -", Key(VK_VOLUME_DOWN)),
        new WindowsAction(Loc.Pick("Silenciar", "Mute"), Key(VK_VOLUME_MUTE)),
    };

    private static string Key(int vk) => KeyPrefix + vk.ToString(CultureInfo.InvariantCulture);

    private static string Combo(params int[] vks) =>
        ComboPrefix + string.Join("+", Array.ConvertAll(vks, v => v.ToString(CultureInfo.InvariantCulture)));

    /// <summary>Finds the catalog entry for a mapping code, or a "Personalizado" entry for unknown codes.</summary>
    public static WindowsAction Find(string code)
    {
        string normalized = string.IsNullOrWhiteSpace(code) ? None : code.Trim();
        foreach (WindowsAction action in Catalog)
        {
            if (string.Equals(action.Code, normalized, StringComparison.OrdinalIgnoreCase)) return action;
        }
        return new WindowsAction(Loc.Pick($"Personalizado ({normalized})", $"Custom ({normalized})"), normalized);
    }

    /// <summary>Parses "combo_A+B+C" into virtual keys; returns false for anything else or invalid codes.</summary>
    public static bool TryParseCombo(string code, out KeyCode[] keys)
    {
        keys = Array.Empty<KeyCode>();
        if (string.IsNullOrEmpty(code) || !code.StartsWith(ComboPrefix, StringComparison.Ordinal)) return false;

        string[] parts = code.Substring(ComboPrefix.Length).Split('+', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0) return false;

        var parsed = new KeyCode[parts.Length];
        for (int i = 0; i < parts.Length; i++)
        {
            if (!int.TryParse(parts[i], NumberStyles.Integer, CultureInfo.InvariantCulture, out int vk) || vk <= 0 || vk > 0xFE)
            {
                return false;
            }
            parsed[i] = (KeyCode)vk;
        }
        keys = parsed;
        return true;
    }

    /// <summary>Runs a mapping code once (key press or shortcut). Used by controllers without their own Simulate.</summary>
    public static void Trigger(string code)
    {
        if (string.IsNullOrWhiteSpace(code) || code == None) return;
        if (TryParseCombo(code, out KeyCode[] keys))
        {
            SendCombo(keys);
            return;
        }
        if (code.StartsWith(KeyPrefix, StringComparison.Ordinal)
            && int.TryParse(code.AsSpan(KeyPrefix.Length), NumberStyles.Integer, CultureInfo.InvariantCulture, out int vk))
        {
            Simulate.Events().Click((KeyCode)vk).Invoke();
        }
    }

    /// <summary>Holds every modifier, taps the last key, then releases the modifiers in reverse order.</summary>
    public static void SendCombo(KeyCode[] keys)
    {
        if (keys == null || keys.Length == 0) return;
        var events = Simulate.Events();
        for (int i = 0; i < keys.Length - 1; i++) events = events.Hold(keys[i]);
        events = events.Click(keys[^1]);
        for (int i = keys.Length - 2; i >= 0; i--) events = events.Release(keys[i]);
        events.Invoke();
    }
}
