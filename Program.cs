// Startup and crash logging. The rest of Jarvis lives in the Ui, Voice, Brain and Tools folders.
static class Program
{
    static readonly string LogFile = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
        "Downloads", "JarvisAgent", "JarvisAgent", "log.txt");

    public static void Log(string text)
    {
        try { File.AppendAllText(LogFile, $"{DateTime.Now:HH:mm:ss.fff} {text}{Environment.NewLine}"); }
        catch { }
    }

    [STAThread]
    static void Main()
    {
        Log("--- start ---");
        AppDomain.CurrentDomain.UnhandledException += (_, e) => Log("CRASH " + e.ExceptionObject);
        AppDomain.CurrentDomain.ProcessExit += (_, _) => Log("process exit");
        var app = new Application();
        app.DispatcherUnhandledException += (_, e) =>
        {
            Log("CRASH " + e.Exception);
            MessageBox.Show(e.Exception.Message, "Jarvis error");
            e.Handled = true;
        };
        app.Run(new AgentWindow());
    }
}
