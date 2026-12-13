namespace PelShot;

internal static class Program
{
    private static Mutex? _instanceMutex;

    [STAThread]
    static void Main()
    {
        _instanceMutex = new Mutex(true, "PelShot_SingleInstance_Mutex_v2", out bool isNewInstance);
        if (!isNewInstance)
        {
            return;
        }

        ApplicationConfiguration.Initialize();
        Application.Run(new TrayAppContext());
        GC.KeepAlive(_instanceMutex);
    }
}
