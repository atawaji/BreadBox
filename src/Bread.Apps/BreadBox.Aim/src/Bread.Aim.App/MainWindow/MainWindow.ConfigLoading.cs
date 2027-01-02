using System.IO;
using System.Windows;
using Bread.Aim.Config;
using Bread.Aim.Core;
using Bread.Aim.Localization;
using Bread.Aim.UI.Visuality;
using Nextended.Core;
using Nextended.Core.Extensions;
using SaveFileDialog = Microsoft.Win32.SaveFileDialog;

namespace Bread.Aim;

public partial class MainWindow
{
    // Re-entry guard so ConfigLoaded → CreateUI cannot nest another LoadConfig mid-rebuild.
    private bool _configLoadInProgress;

    /// <param name="model">Run this model with the config instead of the one the config names.</param>
    internal void LoadConfig(string path = AppConfig.DefaultConfigPath, string? model = null)
    {
        if (path == AppConfig.Current.Path)
            return;
        if (_configLoadInProgress)
            return;

        _configLoadInProgress = true;
        try
        {
            AppConfig.Current.Save();
            Console.WriteLine(Locale.LoadingConfigMessage + path);
            Config = AppConfig.Load(path);
            OnPropertyChanged(nameof(Config));

            // Model reload after UI is stable — deferred one dispatcher tick so CreateUI finishes first.
            Dispatcher.BeginInvoke(new Action(async () =>
            {
                try { LoadModel(model ?? await ConfigModelAsync()); }
                catch (Exception ex)
                {
                    new NoticeBar(string.Format(Locale.ErrorFormat, ex.Message), 5000).Show();
                }
            }), System.Windows.Threading.DispatcherPriority.Background);
        }
        catch (Exception ex)
        {
            new NoticeBar(string.Format(Locale.ErrorFormat, ex.Message), 6000).Show();
            System.Diagnostics.Debug.WriteLine("[LoadConfig] " + ex);
        }
        finally
        {
            _configLoadInProgress = false;
        }
    }

    private static Task<string?> ConfigModelAsync()
    {
        var model = AppConfig.Current.LastLoadedModel;
        return Task.FromResult<string?>(string.IsNullOrWhiteSpace(model) || model == "N/A" ? null : model);
    }

    private void LoadAntiRecoilConfig(string path = Constants.AntiRecoilConfigBasePath + "\\Default.cfg",
        bool loading_outside_startup = false)
    {
        if (!string.IsNullOrEmpty(path))
        {
            AppConfig.Current.AntiRecoilSettings.Load<AntiRecoilSettings>(path);
            if (loading_outside_startup)
                CreateUI();
        }
    }

    private void MenuItem_OnClick(object sender, RoutedEventArgs e)
    {
        new ConfigSaver { Owner = this }.ShowDialog();
    }

    private void MenuItemSaveAs_OnClick(object sender, RoutedEventArgs e)
    {
        var dlg = new SaveFileDialog() { Filter = Locale.FilterConfig };
        if (dlg.ShowDialog() == true)
            AppConfig.Current.Save(dlg.FileName);
    }

    private void OpenConfig_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new Microsoft.Win32.OpenFileDialog() { Filter = Locale.FilterConfig };
        if (dlg.ShowDialog() == true)
            LoadConfig(dlg.FileName);
    }

    internal void DeleteConfig(string cfg, bool confirmed = false)
    {
        var path = Path.Combine(Path.GetDirectoryName(AppConfig.DefaultConfigPath)!, cfg);
        if (File.Exists(path))
        {
            if (!confirmed)
            {
                var res = MessageDialog.Show(
                    Locale.ConfirmConfigDelete.FormatWith(cfg), Locale.DeleteConfig,
                    MessageDialog.DialogButtons.YesNo,
                    MessageDialog.DialogIcon.Question,
                    owner: this,
                    defaultResult: MessageDialog.DialogResult.No);
                if (res == MessageDialog.DialogResult.No)
                    return;
            }
            File.Delete(path);
        }
    }
}
