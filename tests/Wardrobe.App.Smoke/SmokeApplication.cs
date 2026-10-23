using System.Windows;
using System.Windows.Threading;

internal static partial class Program
{
    private static Wardrobe.App.App CreateSmokeApplication()
    {
        var app = new Wardrobe.App.App { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        // Application queues startup from its constructor. Drain it BEFORE loading
        // production XAML, whose StartupUri would otherwise open a second, live window.
        Dispatcher.CurrentDispatcher.Invoke(DispatcherPriority.ApplicationIdle, new Action(() => { }));
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
        app.InitializeComponent();
        return app;
    }
}
