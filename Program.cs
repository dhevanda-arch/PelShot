namespace PelShot;

internal static class Program
{
    private static Mutex? _instanceMutex;

    [STAThread]
    static void Main(string[] args)
    {
        _instanceMutex = new Mutex(true, "PelShot_SingleInstance_Mutex_v2", out bool isNewInstance);
        if (!isNewInstance)
        {
            return;
        }

        bool showUpdatedToast = args.Any(a => string.Equals(a, "--updated", StringComparison.OrdinalIgnoreCase));

        ApplicationConfiguration.Initialize();
        Application.Run(new TrayAppContext(showUpdatedToast));
        GC.KeepAlive(_instanceMutex);
    }
}
