using System.Windows;
using System.Windows.Threading;

namespace CliUsageWidget.Tests;

/// <summary>
/// One STA thread with a running dispatcher, shared by every UI test because WPF
/// allows one Application per process.
/// </summary>
internal static class UiThread
{
    private static readonly Lazy<Dispatcher> Shared = new(Start);

    public static void Run(Action test) => Shared.Value.Invoke(test);

    public static Task RunAsync(Func<Task> test) => Shared.Value.InvokeAsync(test).Task.Unwrap();

    private static Dispatcher Start()
    {
        var ready = new TaskCompletionSource<Dispatcher>();
        var thread = new Thread(() =>
        {
            try
            {
                // Stand-ins for App.xaml: creating the real App could wake a running copy of the widget
                var resources = new System.Windows.Application { ShutdownMode = ShutdownMode.OnExplicitShutdown }.Resources;
                foreach (var key in new[] { "PillToggleButton", "HeaderIconButton", "HeaderTabButton", "SettingsOptionButton" })
                {
                    resources[key] = new Style(typeof(System.Windows.Controls.Button));
                }
                ready.SetResult(Dispatcher.CurrentDispatcher);
            }
            catch (Exception ex)
            {
                ready.SetException(ex);
                return;
            }
            Dispatcher.Run();
        }) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return ready.Task.GetAwaiter().GetResult();
    }
}
