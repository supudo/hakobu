// Hakobu pack themes. Each pack swaps the tileset, background and accent; the HUD chrome stays the same.

namespace Hakobu.Theming;

using Microsoft.Maui.Graphics;

public sealed record PackPalette(Color Background, Color Floor, Color FloorAlt, Color Wall, Color Box, Color BoxEdge, Color Cord, Color Goal, Color GoalEdge, Color Seal, Color Accent);

public sealed record PackTheme(string Id, string Name, PackPalette Light, PackPalette Dark) {
    public PackPalette For(AppTheme theme) => theme == AppTheme.Dark ? Dark : Light;
}

public static class PackThemes {
    public static readonly PackTheme Matcha = new("matcha", "Matcha & Shu",
        new PackPalette(Color.FromArgb("#FFCCD5BA"), Color.FromArgb("#FFE4E4CB"), Color.FromArgb("#FFDBDCBF"), Color.FromArgb("#FF3F4A44"), Color.FromArgb("#FFC9A46A"), Color.FromArgb("#FF977643"), Color.FromArgb("#FF2B3A55"), Color.FromArgb("#FFB5473A"), Color.FromArgb("#FF86342A"), Color.FromArgb("#FFF7F0E4"), Color.FromArgb("#FFB5473A")),
        new PackPalette(Color.FromArgb("#FF121713"), Color.FromArgb("#FF272C27"), Color.FromArgb("#FF232822"), Color.FromArgb("#FF4E5B54"), Color.FromArgb("#FFD2AE73"), Color.FromArgb("#FF9A7944"), Color.FromArgb("#FF263552"), Color.FromArgb("#FFDA6352"), Color.FromArgb("#FFA6463A"), Color.FromArgb("#FFF7F0E4"), Color.FromArgb("#FFC4503F")));

    public static readonly PackTheme Hoshi = new("hoshi", "Hoshi · cosmic",
        new PackPalette(Color.FromArgb("#FFD6DAEE"), Color.FromArgb("#FFEEF0FA"), Color.FromArgb("#FFE6E9F7"), Color.FromArgb("#FF4B3F86"), Color.FromArgb("#FFA9B3CC"), Color.FromArgb("#FF78829E"), Color.FromArgb("#FF2B2F5C"), Color.FromArgb("#FF9C6A08"), Color.FromArgb("#FF6E4A05"), Color.FromArgb("#FFFFF8E6"), Color.FromArgb("#FF5B4BB8")),
        new PackPalette(Color.FromArgb("#FF0B1028"), Color.FromArgb("#FF19203F"), Color.FromArgb("#FF161C38"), Color.FromArgb("#FF3B3170"), Color.FromArgb("#FF9AA6C4"), Color.FromArgb("#FF6A7594"), Color.FromArgb("#FF232650"), Color.FromArgb("#FFF2C14E"), Color.FromArgb("#FFB98D24"), Color.FromArgb("#FFFFF8E6"), Color.FromArgb("#FF7B6BE0")));

    public static readonly PackTheme Kami = new("kami", "Kami · paper",
        new PackPalette(Color.FromArgb("#FFEEECE6"), Color.FromArgb("#FFFFFFFF"), Color.FromArgb("#FFF8F7F3"), Color.FromArgb("#FF26262A"), Color.FromArgb("#FFE6E0D4"), Color.FromArgb("#FFB9B1A1"), Color.FromArgb("#FF26262A"), Color.FromArgb("#FF2B4DB8"), Color.FromArgb("#FF1E3683"), Color.FromArgb("#FFFFFFFF"), Color.FromArgb("#FF2B4DB8")),
        new PackPalette(Color.FromArgb("#FF0E0E10"), Color.FromArgb("#FF1D1D20"), Color.FromArgb("#FF19191C"), Color.FromArgb("#FFD8D3C7"), Color.FromArgb("#FF5A554C"), Color.FromArgb("#FF3A3630"), Color.FromArgb("#FFD8D3C7"), Color.FromArgb("#FF7EA0FF"), Color.FromArgb("#FF4E6CC8"), Color.FromArgb("#FFFFFFFF"), Color.FromArgb("#FF4E6CD8")));

    public static readonly PackTheme Niwa = new("niwa", "Niwa · garden",
        new PackPalette(Color.FromArgb("#FFD3DEC0"), Color.FromArgb("#FFECE6D3"), Color.FromArgb("#FFE6DFC9"), Color.FromArgb("#FF4C6B43"), Color.FromArgb("#FFC7B27C"), Color.FromArgb("#FF937F4C"), Color.FromArgb("#FF5A3E2B"), Color.FromArgb("#FFB8581A"), Color.FromArgb("#FF8A4012"), Color.FromArgb("#FFFFF6E8"), Color.FromArgb("#FFB8581A")),
        new PackPalette(Color.FromArgb("#FF0E1710"), Color.FromArgb("#FF2A2B22"), Color.FromArgb("#FF26271E"), Color.FromArgb("#FF3D5935"), Color.FromArgb("#FFB9A26C"), Color.FromArgb("#FF86723F"), Color.FromArgb("#FF3A2A1E"), Color.FromArgb("#FFE8873E"), Color.FromArgb("#FFA85E22"), Color.FromArgb("#FFFFF6E8"), Color.FromArgb("#FFD2742F")));

    public static readonly PackTheme Yoru = new("yoru", "Yoru · neon night",
        new PackPalette(Color.FromArgb("#FFE3E1F2"), Color.FromArgb("#FFF7F6FD"), Color.FromArgb("#FFF1EFFB"), Color.FromArgb("#FF2A2552"), Color.FromArgb("#FFD6D2EE"), Color.FromArgb("#FF9C96C4"), Color.FromArgb("#FF6A3DF0"), Color.FromArgb("#FFC21C60"), Color.FromArgb("#FF8F1648"), Color.FromArgb("#FFFFFFFF"), Color.FromArgb("#FF6A3DF0")),
        new PackPalette(Color.FromArgb("#FF07070F"), Color.FromArgb("#FF12122A"), Color.FromArgb("#FF101026"), Color.FromArgb("#FF1A1A38"), Color.FromArgb("#FF26264A"), Color.FromArgb("#FF14142C"), Color.FromArgb("#FF4FF0FF"), Color.FromArgb("#FFFF3D8B"), Color.FromArgb("#FFB0205D"), Color.FromArgb("#FFFFFFFF"), Color.FromArgb("#FFFF3D8B")));

    public static readonly IReadOnlyList<PackTheme> All = new[] { Matcha, Hoshi, Kami, Niwa, Yoru };

    // The looks a player can pick for the free packs in Settings.
    public static readonly IReadOnlyList<PackTheme> BoardStyles = new[] { Matcha, Kami };

    public static PackTheme Get(string id) => All.FirstOrDefault(t => t.Id == id) ?? Matcha;
}
