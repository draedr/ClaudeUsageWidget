namespace ClaudeUsageWidget;

internal static class Program
{
    private static Mutex? _instanceMutex;

    [STAThread]
    private static int Main(string[] args)
    {
        // Console probe mode: ClaudeUsageWidget --probe
        // Prints the raw usage response and the parsed snapshot, then exits.
        if (args.Contains("--probe", StringComparer.OrdinalIgnoreCase))
        {
            return Probe.Run().GetAwaiter().GetResult();
        }

        _instanceMutex = new Mutex(initiallyOwned: true, @"Local\ClaudeUsageWidget.SingleInstance", out bool createdNew);
        if (!createdNew)
        {
            // An instance is already running; quietly exit.
            return 0;
        }

        ApplicationConfiguration.Initialize();

        using var context = new WidgetContext();
        Application.Run(context);
        GC.KeepAlive(_instanceMutex);
        return 0;
    }
}
