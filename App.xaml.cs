using System.IO;
using System.Threading;
using System.Windows;
using System.Windows.Interop;
using CliUsageWidget.Services;

namespace CliUsageWidget;

public partial class App : System.Windows.Application
{
    private const string MutexName = "Local\\CliUsageWidget_SingleInstance_Mutex";
    private const string WakeEventName = "Local\\CliUsageWidget_Wake_Event";

    private Mutex? _instanceMutex;
    private EventWaitHandle? _wakeEvent;
    private CancellationTokenSource? _wakeListenerCts;
    private MainWindow? _mainWindow;

    protected override void OnStartup(StartupEventArgs e)
    {
        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
            LogFatal("AppDomain", args.ExceptionObject as Exception);
        DispatcherUnhandledException += (_, args) =>
        {
            LogFatal("Dispatcher", args.Exception);
            args.Handled = false;
        };

        base.OnStartup(e);

        _instanceMutex = new Mutex(true, MutexName, out var createdNew);
        if (!createdNew)
        {
            try
            {
                using var existingWake = EventWaitHandle.OpenExisting(WakeEventName);
                existingWake.Set();
            }
            catch
            {
                // Ignore if wake event not ready
            }
            Shutdown();
            return;
        }

        _wakeEvent = new EventWaitHandle(false, EventResetMode.AutoReset, WakeEventName);
        _wakeListenerCts = new CancellationTokenSource();

        _mainWindow = new MainWindow();
        MainWindow = _mainWindow;
        new WindowInteropHelper(_mainWindow).EnsureHandle();
        _mainWindow.Start();
        if (!_mainWindow.UsesTaskbarPanel) _mainWindow.Show();

        StartWakeListener(_wakeListenerCts.Token);
    }

    private void StartWakeListener(CancellationToken ct)
    {
        Task.Run(() =>
        {
            var handles = new WaitHandle[] { _wakeEvent!, ct.WaitHandle };
            while (!ct.IsCancellationRequested)
            {
                var idx = WaitHandle.WaitAny(handles);
                if (idx == 0)
                {
                    Dispatcher.Invoke(() => _mainWindow?.RevealFromTray());
                }
                else
                {
                    break;
                }
            }
        }, ct);
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _wakeListenerCts?.Cancel();
        _wakeEvent?.Dispose();
        try { _instanceMutex?.ReleaseMutex(); } catch { }
        _instanceMutex?.Dispose();
        base.OnExit(e);
    }

    private static void LogFatal(string source, Exception? ex)
    {
        try
        {
            Directory.CreateDirectory(SettingsService.SettingsDirectory);
            var logPath = Path.Combine(SettingsService.SettingsDirectory, "error.log");
            File.AppendAllText(logPath, $"[{DateTimeOffset.Now:O}] [{source}] {ex}{Environment.NewLine}{Environment.NewLine}");
        }
        catch
        {
            // Ignore logging failures
        }
    }
}
