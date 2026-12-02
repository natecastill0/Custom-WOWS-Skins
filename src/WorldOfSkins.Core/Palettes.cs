namespace WorldOfSkins.Core;

/// <summary>Named four-color scheme.</summary>
public sealed record Palette(string Name, string Note, Rgb A, Rgb B, Rgb C, Rgb D)
{
    public Rgb[] Colors => [A, B, C, D];
}

/// <summary>Built-in color schemes. Values approximate period naval paints.</summary>
public static class Palettes
{
    private static Palette P(string name, string note, string a, string b, string c, string d) =>
        new(name, note, Rgb.FromHex(a), Rgb.FromHex(b), Rgb.FromHex(c), Rgb.FromHex(d));

    public static IReadOnlyList<Palette> All { get; } =
    [
        P("Atlantic Dazzle", "Blue-gray, haze gray, white, black", "#2F3E4E", "#8E9AA3", "#D9DDDC", "#15191E"),
        P("Measure 22", "US Navy graded system", "#2B3A4F", "#8A939B", "#A9B1B6", "#1F2937"),
        P("Measure 32", "US Navy medium pattern", "#BFC5C7", "#6F7B85", "#1C2126", "#3D4A57"),
        P("Admiralty Disruptive", "Royal Navy intermediate scheme", "#8C9A9E", "#4E5F6B", "#C4CDC9", "#33414B"),
        P("Western Approaches", "Royal Navy light scheme", "#E4E8E3", "#A8C6CC", "#B9D3C2", "#8DA7B5"),
        P("Kure Gray", "Imperial Japanese Navy gray", "#5C6368", "#73797C", "#484E52", "#8A8F8F"),
        P("Baltic Stripes", "Kriegsmarine recognition bands", "#B7BDBF", "#23272B", "#EEF0EE", "#70797F"),
        P("Arctic Convoy", "White and pale blue", "#F1F3F2", "#C9D6DC", "#93A6B1", "#5C6C78"),
        P("Mediterranean", "Regia Marina light and dark gray", "#C3C7C4", "#5F6E78", "#2F4458", "#E6E2D3"),
        P("Northern Fleet", "Soviet dark gray scheme", "#4C5559", "#262C30", "#8B9499", "#6B6A5A"),
        P("Pacific Green", "Tropical island scheme", "#4F6B4A", "#2F4A3C", "#9DAA7C", "#1E2B26"),
        P("Night Raider", "Low-visibility dark blue", "#151C28", "#232F42", "#0B0E14", "#34465F"),
        P("Signal Flags", "High-contrast event colors", "#C8102E", "#F2C230", "#1D4E9E", "#F4F4F4"),
    ];
}
