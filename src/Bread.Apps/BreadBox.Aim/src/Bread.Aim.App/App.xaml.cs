using System.IO;
using System.Windows;
using Bread.Aim.AI;
using Bread.Aim.Config;
using Bread.Aim.Input;
using Bread.Aim.Other;
using Bread.Aim.UI.Theme;

namespace Bread.Aim;

/// <summary>
/// Interaction logic for App.xaml
/// </summary>
public partial class App : System.Windows.Application
{
    internal static Stack<string> Logs = new();

    private void Log(string s)
    {
        Logs.Push(s);
    }

    /// <summary>Passed by "restart as admin": the new process starts while the old one is still closing.</summary>
    internal const string RestartArgument = "--restart";

    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern bool AllowSetForegroundWindow(int processId);

    private static EventWaitHandle? _instanceSignal;

    /// <summary>
    ///     One instance per install folder. A second start tells the running one to show its window (it may sit
    ///     in the tray) and ends before anything is initialised.
    /// </summary>
    private void EnsureSingleInstance(string[] args)
    {
        try
        {
            // Named after the install folder: another copy (a debug build next to the installed one) still runs.
            var name = Bread.Aim.Core.SingleInstance.EventName(AppContext.BaseDirectory);
            // The user's own SID gets access explicitly; otherwise a normal start could not signal an instance
            // that runs as admin.
            var security = new System.Security.AccessControl.EventWaitHandleSecurity();
            security.AddAccessRule(new System.Security.AccessControl.EventWaitHandleAccessRule(
                System.Security.Principal.WindowsIdentity.GetCurrent().User!,
                System.Security.AccessControl.EventWaitHandleRights.FullControl,
                System.Security.AccessControl.AccessControlType.Allow));
            var signal = _instanceSignal = EventWaitHandleAcl.Create(false, EventResetMode.AutoReset, name, out bool first, security);
            if (!first && !args.Contains(RestartArgument))
            {
                AllowSetForegroundWindow(-1); // this start has the user's focus; let the running instance take it
                signal.Set();
                Environment.Exit(0);
            }
            new Thread(() =>
            {
                while (signal.WaitOne())
                    Dispatcher.BeginInvoke(() => Bread.Aim.MainWindow.Instance?.ShowFromTray());
            }) { IsBackground = true }.Start();
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException or WaitHandleCannotBeOpenedException)
        {
            // Without the signal the app simply starts as before.
        }
    }

    protected override void OnStartup(StartupEventArgs e)
    {
        EnsureSingleInstance(e.Args);
        base.OnStartup(e);
        Log("Starting...");
        Bread.Aim.Class.Native.TimerResolution.Raise();

        ThemeManager.Initialize();
        // Boot the OCR sampler — it ticks whenever OcrSettings.Enabled is true and
        // gracefully no-ops when no regions are configured or eng.traineddata is missing.
        OcrService.Instance.Start();
        // The focus watcher polls on a DispatcherTimer: create it here on the UI thread, before the AI
        // loop first asks for the focused process from its own threads.
        _ = Bread.Aim.Class.WindowFocusWatcher.Instance;
        // XInput reader for physical pad pass-through, keybind detection and manual override.
        try { Bread.Aim.Input.GamepadManager.Init(); }
        catch (Exception ex) { AppDebugLog.Info("Input", "Gamepad init failed: " + ex.Message); }
        // Bread integration bridge: the ONLY output path. Connects to Bread's local bridge; frames are
        // sent only while Bread has approved this integration.
        BreadBridgeService.Start();
        Bread.Aim.Input.RapidFireService.Instance.Start(); // idle until Rapid Fire is switched on
        // Application debug log: feature flips, model switches, exceptions.
        AppDebugLog.InstallHooks();
        // Balanced / power-saver plans clock the hardware down between frames — a common cause of low FPS.
        if (Bread.Aim.Class.SystemChecks.ActivePowerPlan() is { } plan && Bread.Aim.Class.SystemChecks.IsThrottlingPowerPlan(plan))
        {
            AppDebugLog.Info("Startup", "Power plan throttles: " + plan);
            Dispatcher.BeginInvoke(new Action(() => new Bread.Aim.UI.Visuality.NoticeBar(Locale.PowerPlanWarning, 12000).Show()),
                System.Windows.Threading.DispatcherPriority.ApplicationIdle);
        }
        if (AppConfig.Current?.ToggleState?.EnableDebugLogging == true)
            AppDebugLog.Enable(true, "startup");
    }

    protected override void OnExit(ExitEventArgs e)
    {
        try { Bread.Aim.Input.RapidFireService.Instance.Stop(); } catch { }
        try { Bread.Aim.Input.InputSender.Shutdown(); } catch { }
        try { BreadBridgeService.ShutdownAsync().Wait(TimeSpan.FromSeconds(2)); } catch { }
        try { OcrService.Instance.Stop(); } catch { }
        try { AppDebugLog.Flush(); } catch { }
        base.OnExit(e);
    }

    public string ReadEmbeddedResource(string resourceName)
    {
        var assembly = typeof(App).Assembly;

        string defaultNamespace = typeof(App).Namespace;
        string fullResourceName = $"{defaultNamespace}.{resourceName}";

        using Stream stream = assembly.GetManifestResourceStream(fullResourceName)
            ?? throw new Exception("Resource not found: " + fullResourceName);

        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }
}
