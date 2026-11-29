using System;
using System.Collections.Generic;
using System.Drawing;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Microsoft.Win32;

namespace BetterJoyForCemu;

public enum AppTheme
{
    Auto,
    Light,
    Dark
}

/// <summary>
/// Light/dark theme for every BetterJoy window. Original colours are remembered per control, so switching back
/// to light restores the hand-tuned light palette exactly. New windows are themed as they open (Application.Idle).
/// Accent buttons (coloured background + white text, e.g. Bluetooth / Power off) keep their colours.
/// </summary>
public static class ThemeManager
{
    private const string SettingKey = "Theme";
    private const int DWMWA_USE_IMMERSIVE_DARK_MODE = 20;

    private static readonly Color DarkSurface = Color.FromArgb(32, 33, 36);
    private static readonly Color DarkPanel = Color.FromArgb(43, 45, 49);
    private static readonly Color DarkInput = Color.FromArgb(54, 57, 63);
    private static readonly Color DarkText = Color.FromArgb(232, 234, 237);
    private static readonly Color DarkMutedText = Color.FromArgb(170, 176, 186);

    private sealed record OriginalColors(Color Back, Color Fore, bool UseVisualStyleBackColor, FlatStyle? FlatStyle);

    private static readonly ConditionalWeakTable<Control, OriginalColors> Originals = new();
    private static readonly HashSet<IntPtr> ThemedWindows = new();
    private static bool _hooked;

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

    public static AppTheme Setting
    {
        get => Enum.TryParse(AppSettings.GetString(SettingKey, "Auto"), true, out AppTheme t) ? t : AppTheme.Auto;
        set
        {
            AppSettings.SetAndSave(SettingKey, value.ToString());
            ApplyToAllOpenForms();
        }
    }

    public static bool IsDark => Setting switch
    {
        AppTheme.Dark => true,
        AppTheme.Light => false,
        _ => WindowsPrefersDark()
    };

    /// <summary>Starts theming every form as it opens. Call once from the main form.</summary>
    public static void Install()
    {
        if (_hooked) return;
        _hooked = true;
        Application.Idle += (_, _) => ThemeNewForms();
        SystemEvents.UserPreferenceChanged += (_, e) =>
        {
            if (e.Category == UserPreferenceCategory.General && Setting == AppTheme.Auto) ApplyToAllOpenForms();
        };
    }

    private static bool WindowsPrefersDark()
    {
        try
        {
            using RegistryKey key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            return key?.GetValue("AppsUseLightTheme") is int light && light == 0;
        }
        catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private static void ThemeNewForms()
    {
        foreach (Form form in Application.OpenForms)
        {
            if (!form.IsHandleCreated || ThemedWindows.Contains(form.Handle)) continue;
            IntPtr handle = form.Handle;
            ThemedWindows.Add(handle);
            form.HandleDestroyed += (_, _) => ThemedWindows.Remove(handle);
            Apply(form);
        }
    }

    public static void ApplyToAllOpenForms()
    {
        foreach (Form form in Application.OpenForms) Apply(form);
    }

    public static void Apply(Form form)
    {
        if (form == null || form.IsDisposed) return;
        bool dark = IsDark;
        SetDarkTitleBar(form, dark);
        form.SuspendLayout();
        ApplyRecursive(form, dark);
        form.ResumeLayout();
        form.Invalidate(true);
    }

    private static void SetDarkTitleBar(Form form, bool dark)
    {
        if (!form.IsHandleCreated) return;
        int value = dark ? 1 : 0;
        DwmSetWindowAttribute(form.Handle, DWMWA_USE_IMMERSIVE_DARK_MODE, ref value, sizeof(int));
    }

    private static void ApplyRecursive(Control control, bool dark)
    {
        OriginalColors original = Originals.GetValue(control, c => new OriginalColors(
            c.BackColor, c.ForeColor,
            c is ButtonBase b && b.UseVisualStyleBackColor,
            (c as ButtonBase)?.FlatStyle));

        if (dark) ApplyDark(control, original);
        else RestoreLight(control, original);

        foreach (Control child in control.Controls) ApplyRecursive(child, dark);
    }

    private static bool IsAccentButton(Control c, OriginalColors o) =>
        c is Button && !o.UseVisualStyleBackColor && o.Fore.ToArgb() == Color.White.ToArgb();

    private static void ApplyDark(Control c, OriginalColors o)
    {
        if (IsAccentButton(c, o)) return;

        switch (c)
        {
            case TextBoxBase or ComboBox or ListBox or ListView or NumericUpDown:
                c.BackColor = DarkInput;
                c.ForeColor = DarkText;
                break;
            case ButtonBase button:
                button.UseVisualStyleBackColor = false;
                if (button is Button) button.FlatStyle = FlatStyle.Flat;
                button.BackColor = button is Button ? DarkInput : Color.Transparent;
                button.ForeColor = DarkText;
                if (button is Button b) b.FlatAppearance.BorderColor = Color.FromArgb(80, 84, 92);
                break;
            case Form:
                c.BackColor = DarkSurface;
                c.ForeColor = DarkText;
                break;
            case Panel or GroupBox or TableLayoutPanel or FlowLayoutPanel or TabPage:
                c.BackColor = IsLight(o.Back) ? DarkPanel : o.Back;
                c.ForeColor = DarkText;
                break;
            case PictureBox:
                break; // drawn content (sticks) keeps its own colours
            case Label:
                if (IsLight(o.Back) && o.Back != Color.Transparent) c.BackColor = DarkPanel;
                c.ForeColor = ForDarkBackground(o.Fore);
                break;
            default:
                if (IsLight(o.Back)) c.BackColor = DarkPanel;
                c.ForeColor = ForDarkBackground(o.Fore);
                break;
        }
    }

    private static void RestoreLight(Control c, OriginalColors o)
    {
        c.BackColor = o.Back;
        c.ForeColor = o.Fore;
        if (c is ButtonBase button)
        {
            if (o.FlatStyle.HasValue) button.FlatStyle = o.FlatStyle.Value;
            button.UseVisualStyleBackColor = o.UseVisualStyleBackColor;
        }
    }

    private static bool IsLight(Color color) => color.A > 0 && color.GetBrightness() > 0.75f;

    /// <summary>Dark *neutral* text (black/grey). Coloured status text (green OK, red error...) keeps its colour.</summary>
    private static bool IsDarkText(Color color) => color.GetBrightness() < 0.5f && color.GetSaturation() < 0.35f;

    private static bool IsMuted(Color color) => color.GetBrightness() > 0.25f;

    /// <summary>For colours set at runtime (status labels): returns a variant readable in the current theme.</summary>
    public static Color Readable(Color color) => IsDark ? ForDarkBackground(color) : color;

    /// <summary>Neutral dark text becomes light grey; dim coloured text is lightened so it stays readable.</summary>
    private static Color ForDarkBackground(Color fore)
    {
        if (IsDarkText(fore)) return IsMuted(fore) ? DarkMutedText : DarkText;
        if (fore.GetBrightness() >= 0.5f) return fore;
        const float mix = 0.55f; // blend 55% towards white
        return Color.FromArgb(fore.A,
            (int)(fore.R + (255 - fore.R) * mix),
            (int)(fore.G + (255 - fore.G) * mix),
            (int)(fore.B + (255 - fore.B) * mix));
    }
}
