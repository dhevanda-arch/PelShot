using System.Text.Json;
using System.Text.Json.Serialization;

namespace PelShot;

public enum ShortcutMode
{
    CtrlShiftS,
    PrintScreen,
    Both
}

public sealed class AppSettings
{
    private static readonly string SettingsDir = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "PelShot");

    private static readonly string SettingsPath = Path.Combine(SettingsDir, "settings.json");

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() }
    };

    public ShortcutMode ShortcutMode { get; set; } = ShortcutMode.CtrlShiftS;

    public static AppSettings Load()
    {
        try
        {
            if (File.Exists(SettingsPath))
            {
                string json = File.ReadAllText(SettingsPath);
                var loaded = JsonSerializer.Deserialize<AppSettings>(json, JsonOptions);
                if (loaded != null)
                {
                    return loaded;
                }
            }
        }
        catch
        {
            // Fall back to defaults if settings file is unreadable
        }

        return new AppSettings();
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(SettingsDir);
            string json = JsonSerializer.Serialize(this, JsonOptions);
            File.WriteAllText(SettingsPath, json);
        }
        catch
        {
            // Ignore write errors on restricted environments
        }
    }

    public static ShortcutMode NextMode(ShortcutMode current) => current switch
    {
        ShortcutMode.CtrlShiftS => ShortcutMode.PrintScreen,
        ShortcutMode.PrintScreen => ShortcutMode.Both,
        _ => ShortcutMode.CtrlShiftS
    };

    public static string GetShortPillLabel(ShortcutMode mode) => mode switch
    {
        ShortcutMode.PrintScreen => "PrtSc",
        ShortcutMode.Both => "Both",
        _ => "Ctrl+Shift+S"
    };

    public static string GetCaptureKeycapLabel(ShortcutMode mode) => mode switch
    {
        ShortcutMode.PrintScreen => "PrtSc",
        ShortcutMode.Both => "Ctrl+Shift+S / PrtSc",
        _ => "Ctrl+Shift+S"
    };

    public static string GetDisplayLabel(ShortcutMode mode) => mode switch
    {
        ShortcutMode.PrintScreen => "PrintScreen",
        ShortcutMode.Both => "Ctrl+Shift+S or PrtSc",
        _ => "Ctrl + Shift + S"
    };
}
