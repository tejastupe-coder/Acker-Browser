using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Media;

namespace AckerBrowser;

public static class ThemeManager
{
    private static readonly string SettingsPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "AckerBrowser", "settings.json");

    private sealed record ThemeSettings(string Theme, string Accent);

    public static (string Theme, string Accent) Current { get; private set; } = ("Midnight", "Violet");

    public static void LoadAndApply(Application app)
    {
        try
        {
            if (File.Exists(SettingsPath))
            {
                var saved = JsonSerializer.Deserialize<ThemeSettings>(File.ReadAllText(SettingsPath));
                if (saved is not null) Current = (saved.Theme, saved.Accent);
            }
        }
        catch { }
        Apply(app, Current.Theme, Current.Accent, false);
    }

    public static void Apply(Application app, string theme, string accent, bool save = true)
    {
        var palette = theme switch
        {
            "Light" => ("#F3F5F8", "#FFFFFF", "#E7EBF1", "#D4DAE3", "#687486", "#18202B"),
            "Graphite" => ("#17191F", "#20232B", "#2B303B", "#3B424F", "#A2A9B7", "#F0F2F6"),
            "Midnight" => ("#10151E", "#18212C", "#26313E", "#344252", "#9AA8B8", "#F2F5F9"),
            _ => ("#11131B", "#191C27", "#282B3A", "#3A3D52", "#A0A4B8", "#F2F2FA")
        };
        var accents = new Dictionary<string, string>
        {
            ["Violet"] = "#A99BFF", ["Blue"] = "#8BBAFF", ["Teal"] = "#67D9C7",
            ["Rose"] = "#F09AB8", ["Amber"] = "#E9BE78", ["Green"] = "#91D7A7"
        };
        var accentHex = accents.TryGetValue(accent, out var value) ? value : accents["Violet"];
        app.Resources["WindowBrush"] = Brush(palette.Item1);
        app.Resources["PanelBrush"] = Brush(palette.Item2);
        app.Resources["ControlBrush"] = Brush(palette.Item3);
        app.Resources["BorderBrushSoft"] = Brush(palette.Item4);
        app.Resources["MutedBrush"] = Brush(palette.Item5);
        app.Resources["TextBrush"] = Brush(palette.Item6);
        app.Resources["AccentColor"] = (Color)ColorConverter.ConvertFromString(accentHex);
        Current = (theme, accent);

        if (save)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(SettingsPath)!);
                File.WriteAllText(SettingsPath, JsonSerializer.Serialize(new ThemeSettings(theme, accent)));
            }
            catch { }
        }
    }

    private static SolidColorBrush Brush(string hex) => new((Color)ColorConverter.ConvertFromString(hex));
}