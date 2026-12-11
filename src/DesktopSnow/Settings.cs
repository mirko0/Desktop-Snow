using System;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace DesktopSnow;

internal enum Intensity
{
    Slabo = 0,
    Srednje = 1,
    Mecava = 2,
}

/// <summary>Podešavanja koja se pamte između pokretanja (%AppData%\DesktopSnow\settings.json).</summary>
internal sealed class Settings
{
    public bool Enabled { get; set; } = true;

    [JsonConverter(typeof(JsonStringEnumConverter))]
    public Intensity Intensity { get; set; } = Intensity.Srednje;

    /// <summary>
    /// Brži način crtanja preko GPU-a (probno). Podrazumevano isključen: kompatibilni način
    /// je proveren i klikovi sigurno prolaze kroz sneg.
    /// </summary>
    public bool FastRender { get; set; }

    /// <summary>Prikaz FPS-a i opterećenja procesora u gornjem levom uglu.</summary>
    public bool ShowStats { get; set; }

    /// <summary>Čistači snega sami dolaze kad se na nekoj ivici nakupi dosta snega.</summary>
    public bool Plows { get; set; } = true;

    private static string FilePath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "DesktopSnow", "settings.json");

    public static Settings Load()
    {
        try
        {
            if (File.Exists(FilePath))
                return JsonSerializer.Deserialize<Settings>(File.ReadAllText(FilePath)) ?? new Settings();
        }
        catch
        {
            // Pokvaren fajl: krećemo od podrazumevanih vrednosti.
        }
        return new Settings();
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            File.WriteAllText(FilePath, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch
        {
            // Podešavanja nisu kritična.
        }
    }
}
