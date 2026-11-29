using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;
using BetterJoyForCemu.Controller;
using BetterJoyForCemu.Properties;

namespace BetterJoyForCemu;

/// <summary>Profile bar: dropdown, editor, save/import and switches coming from controllers or auto-profiles.</summary>
public partial class MainForm
{
    private void PopulateProfilesDropdown()
    {
        _suppressProfileEvent = true;
        try
        {
            _cmbProfiles.Items.Clear();
            foreach (var p in ProfileManager.GetAllProfiles())
            {
                _cmbProfiles.Items.Add(p);
                if (ProfileManager.ActiveProfile != null && p.Id == ProfileManager.ActiveProfile.Id)
                {
                    _cmbProfiles.SelectedItem = p;
                }
            }
            if (_cmbProfiles.SelectedItem is ControllerProfile active)
            {
                _lblProfileDesc.Text = active.Description;
            }
        }
        finally
        {
            _suppressProfileEvent = false;
        }
    }

    /// <summary>Activates a profile chosen outside the dropdown (controller combo, auto-profiles) and syncs the UI.</summary>
    public void ActivateProfileFromController(ControllerProfile profile, bool persist = true)
    {
        if (profile == null) return;
        ProfileManager.SelectProfile(profile, persist);
        RefreshProfilesUi();
    }

    /// <summary>Reloads the profile dropdown (after edits, imports or external switches).</summary>
    public void RefreshProfilesUi()
    {
        PopulateProfilesDropdown();
        _lblProfileDesc.Text = ProfileManager.ActiveProfile?.Description ?? "";
    }

    private void OnProfileSelected()
    {
        if (_suppressProfileEvent) return;
        if (_cmbProfiles.SelectedItem is ControllerProfile selected)
        {
            ProfileManager.SelectProfile(selected);
            _lblProfileDesc.Text = selected.Description;
            AppendTextBox(Loc.Pick($"Perfil carregado: {selected.Name} ({selected.OutputMode})\r\n", $"Profile loaded: {selected.Name} ({selected.OutputMode})\r\n"));
        }
    }

    private void EditSelectedProfile()
    {
        var selected = _cmbProfiles.SelectedItem as ControllerProfile ?? ProfileManager.ActiveProfile;
        using var editor = new ProfileEditorForm(selected);
        if (editor.ShowDialog(this) != DialogResult.OK || editor.Result == null) return;

        // Saving under a new name creates a new profile: make it the active one.
        if (selected == null || editor.Result.Id != selected.Id || ProfileManager.ActiveProfile?.Id == editor.Result.Id)
        {
            ProfileManager.SelectProfile(editor.Result);
        }
        RefreshProfilesUi();
        AppendTextBox(Loc.Pick($"Perfil guardado: {editor.Result.Name}\r\n", $"Profile saved: {editor.Result.Name}\r\n"));
    }

    private void SaveCurrentAsCustomProfile()
    {
        string name = PromptText(Loc.Pick("Guardar Perfil Personalizado", "Save Custom Profile"), Loc.Pick("Nome do novo perfil:", "New profile name:"), Loc.Pick("Meu Perfil", "My Profile"));
        if (string.IsNullOrWhiteSpace(name)) return;

        ControllerProfile baseProf = ProfileManager.ActiveProfile ?? new ControllerProfile();
        ControllerProfile saved = ProfileManager.SaveCustomProfile(name, baseProf);
        PopulateProfilesDropdown();
        AppendTextBox(Loc.Pick($"Perfil personalizado guardado: {saved.Name}\r\n", $"Saved custom profile: {saved.Name}\r\n"));
    }

    private void ImportProfileFromFile()
    {
        using var ofd = new OpenFileDialog
        {
            Filter = "BetterJoy Profile (*.json)|*.json",
            Title = Loc.Pick("Carregar Perfil de Comando", "Load Controller Profile")
        };
        if (ofd.ShowDialog(this) != DialogResult.OK) return;

        try
        {
            ControllerProfile imported = ProfileManager.ImportProfile(ofd.FileName);
            ProfileManager.SelectProfile(imported);
            PopulateProfilesDropdown();
            AppendTextBox(Loc.Pick($"Perfil importado e ativado: {imported.Name}\r\n", $"Imported & activated profile: {imported.Name}\r\n"));
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, Loc.Pick("Erro ao importar perfil", "Error importing profile"), MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private static string PromptText(string title, string labelText, string defaultValue)
    {
        using var dlg = new Form
        {
            Text = title,
            ClientSize = new Size(340, 118),
            FormBorderStyle = FormBorderStyle.FixedDialog,
            MaximizeBox = false,
            MinimizeBox = false,
            StartPosition = FormStartPosition.CenterParent
        };
        var lbl = new Label { Text = labelText, Location = new Point(12, 12), AutoSize = true };
        var tb = new TextBox { Text = defaultValue, Location = new Point(12, 36), Size = new Size(314, 24) };
        var ok = new Button { Text = "OK", DialogResult = DialogResult.OK, Location = new Point(164, 76), Size = new Size(78, 28) };
        var cancel = new Button { Text = Loc.Pick("Cancelar", "Cancel"), DialogResult = DialogResult.Cancel, Location = new Point(248, 76), Size = new Size(78, 28) };
        dlg.Controls.AddRange(new Control[] { lbl, tb, ok, cancel });
        dlg.AcceptButton = ok;
        dlg.CancelButton = cancel;
        return dlg.ShowDialog() == DialogResult.OK ? tb.Text.Trim() : null;
    }
}
