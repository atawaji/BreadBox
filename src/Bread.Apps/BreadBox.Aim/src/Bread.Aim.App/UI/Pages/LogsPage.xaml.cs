using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using Bread.Aim.Other;
using Bread.Aim.UI.Visuality;

namespace Bread.Aim.UI.Pages;

public partial class LogsPage : UserControl, IPageRefresh, IDisposable
{
    private const int MaxDisplayLength = 400_000;

    public LogsPage()
    {
        InitializeComponent();
        Loaded += (_, _) => ReloadSnapshot();
        ConsoleLog.LineAdded += OnLineAdded;
    }

    public void RefreshUi()
    {
    }

    public void OnNavigatedTo() => ReloadSnapshot();

    public void Dispose()
    {
        ConsoleLog.LineAdded -= OnLineAdded;
    }

    private void ReloadSnapshot()
    {
        LogBox.Text = ConsoleLog.Snapshot();
        LogBox.ScrollToEnd();
    }

    private void OnLineAdded(string line)
    {
        Dispatcher.BeginInvoke(new Action(() =>
        {
            if (LogBox.Text.Length > MaxDisplayLength)
                LogBox.Text = ConsoleLog.Snapshot();
            else
                LogBox.AppendText(line + Environment.NewLine);
            LogBox.ScrollToEnd();
        }));
    }

    private void Clear_Click(object sender, RoutedEventArgs e)
    {
        ConsoleLog.Clear();
        LogBox.Clear();
    }

    private void DebugPanel_Click(object sender, RoutedEventArgs e)
    {
        DebugLogPanel.ShowSingleton(MainWindow.Instance);
    }

    private void OpenFolder_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            Directory.CreateDirectory(AppDebugLog.LogDirectory);
            Process.Start(new ProcessStartInfo
            {
                FileName = AppDebugLog.LogDirectory,
                UseShellExecute = true,
            });
        }
        catch (Exception ex)
        {
            Console.WriteLine("[Logs] open folder failed: " + ex.Message);
        }
    }
}
