// SVG icons (IntelliJ Platform icons, Apache 2.0 – see Assets/icons/NOTICE.txt), embedded into the program. The files are
// the light ones; for the dark theme their colors are replaced with those of the dark IntelliJ icons.

using System.Text;
using System.Text.RegularExpressions;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Svg.Skia;

namespace ProjectManager.Ui;

public static partial class Icons
{
    private static readonly Dictionary<(string Name, bool Dark), SvgSource?> Cache = [];

    private static readonly Dictionary<string, string> DarkColors = new(StringComparer.OrdinalIgnoreCase)
    {
        ["#6C707E"] = "#CED0D6", // lines
        ["#EBECF0"] = "#43454A", // fill
        ["#3574F0"] = "#548AF7", // blue lines
        ["#EDF3FF"] = "#25324D", // blue fill
        ["#DB3B4B"] = "#DB5C5C", // red lines
        ["#FFF7F7"] = "#402929", // red fill
    };

    [GeneratedRegex("#[0-9a-fA-F]{6}")]
    private static partial Regex HexColor();

    private static SvgSource? Source(string name, bool dark)
    {
        if (Cache.TryGetValue((name, dark), out var cached)) return cached;
        SvgSource? source = null;
        try
        {
            using var reader = new StreamReader(Avalonia.Platform.AssetLoader.Open(new Uri($"avares://project-manager/Assets/icons/{name}.svg")));
            var svg = reader.ReadToEnd();
            if (dark)
            {
                svg = HexColor().Replace(svg, m => DarkColors.GetValueOrDefault(m.Value, m.Value));
                // the black square of the IntelliJ logo would vanish on the dark background
                if (name == "intellij") svg = svg.Replace("\"white\"", "\"#1E1F22\"").Replace("\"black\"", "\"#DFE1E5\"");
            }
            using var stream = new MemoryStream(Encoding.UTF8.GetBytes(svg));
            source = SvgSource.LoadFromStream(stream);
        }
        catch (Exception)
        {
        }
        Cache[(name, dark)] = source;
        return source;
    }

    /// <summary>A 16×16 icon (or smaller) in the colors of the current theme.</summary>
    public static Control Icon(string name, double size = 16)
    {
        var image = new Image { Width = size, Height = size, Stretch = Stretch.Uniform };
        bool? shown = null;
        void Update()
        {
            var dark = App.Current.ActualThemeVariant == ThemeVariant.Dark;
            if (shown == dark) return;
            shown = dark;
            image.Source = Source(name, dark) is { } source ? new SvgImage { Source = source } : null;
        }
        Update();
        image.ActualThemeVariantChanged += (_, _) => Update();
        // the theme may have changed while the icon was not on screen
        image.AttachedToVisualTree += (_, _) => Update();
        return image;
    }
}
