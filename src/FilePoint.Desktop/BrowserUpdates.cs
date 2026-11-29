using System;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;

namespace FilePoint.Desktop;

internal partial class BrowserWindow
{
    private readonly UpdatePreferences updatePreferences = new();
    private readonly DispatcherTimer updateTimer = new() { Interval = TimeSpan.FromHours(6) };
    private GitHubUpdate? availableUpdate;
    private bool checkingUpdate, showingUpdates;

    private void StartUpdates()
    {
        updateTimer.Tick += async (_, _) => await CheckUpdates();
        if (updatePreferences.AutomaticChecks) { updateTimer.Start(); _ = CheckUpdates(); }
    }

    private async Task CheckUpdates()
    {
        if (checkingUpdate || closed) return;
        checkingUpdate = true;
        try
        {
            using var github = new GitHubUpdates();
            var update = await github.CheckAsync(GitHubUpdates.CurrentVersion, CancellationToken.None);
            if (!closed) SetUpdate(update);
        }
        catch (Exception) { /* Background checks never interrupt browsing. Manual checks show errors. */ }
        finally { checkingUpdate = false; }
    }

    private void SetUpdate(GitHubUpdate? update)
    {
        updatePreferences.Checked();
        availableUpdate = update;
        SettingsButton.ToolTip = update is null ? "Settings and updates" : $"FilePoint Desktop {update.Version} available";
        UpdateButton.Visibility = update is null ? Visibility.Collapsed : Visibility.Visible;
        UpdateButton.Content = update is null ? "Update" : $"Update {update.Version}";
    }

    private void OpenSettings(object sender, RoutedEventArgs args) => ShowSettings();

    private async void ShowSettings()
    {
        if (closed || showingUpdates) return;
        if (operation is not null) { SetStatus("Finish or cancel the transfer before updating FilePoint Desktop."); return; }
        var window = new UpdateWindow(this, availableUpdate, SetUpdate, updatePreferences, enabled =>
        {
            updatePreferences.Configure(enabled);
            if (enabled) { updateTimer.Start(); _ = CheckUpdates(); }
            else updateTimer.Stop();
        }, CustomiseHome, () =>
        {
            string? section = HomeEditorWindow.PickSection(this, homeLayout);
            if (section is not null) PinLocalHomeFolder(section);
        });
        showingUpdates = true;
        try
        {
            if (window.ShowDialog() != true || window.InstallerPath is not { } installer) return;
            await RenewRememberedSession();
            if (closed) return;
            UpdateInstall.Start(installer);
            Close();
        }
        catch (Exception error) { MessageBox.Show(this, error.Message, "FilePoint Desktop update", MessageBoxButton.OK, MessageBoxImage.Error); }
        finally { showingUpdates = false; }
    }
}
