using SoulOptimizer.Core.Models;

namespace SoulOptimizer.Core.SettingsManager;

public static class ThemeCatalog
{
    public const string DefaultThemeId = "Bofurin";

    public static IReadOnlyList<ThemePreset> All { get; } =
    [
        new(
            Id: "Bofurin",
            DisplayName: "Bofurin Emerald",
            CharacterInspo: "Furin High Uniform",
            Description: "เขียวมรกต-ดำชาร์โคล ค่าเริ่มต้นของ SOUL OPTIMIZER คมชัดอ่านง่ายในห้องมืด",
            AccentHex: "#22C55E",
            AccentHoverHex: "#16A34A",
            BorderSubtleHex: "#2F3D34",
            HeroStartHex: "#16261E",
            HeroEndHex: "#16161A",
            CardSurfaceHex: "#1E2220",
            WindowBgHex: "#111314"),
        new(
            Id: "Sakura",
            DisplayName: "Sakura Contrast",
            CharacterInspo: "Haruka Sakura",
            Description: "ทูโทนดำ-ขาวเงินตัดด้วย Amber Gold เด่นชัดสไตล์ Split Contrast",
            AccentHex: "#F59E0B",
            AccentHoverHex: "#D97706",
            BorderSubtleHex: "#3F3A32",
            HeroStartHex: "#282218",
            HeroEndHex: "#18181B",
            CardSurfaceHex: "#212023",
            WindowBgHex: "#121214"),
        new(
            Id: "Suo",
            DisplayName: "Suo Crimson",
            CharacterInspo: "Hayato Suo",
            Description: "แดงเบอร์กันดีเข้มตัดกับทองแดงอุ่น สงบนิ่งและหรูหรา",
            AccentHex: "#EF4444",
            AccentHoverHex: "#DC2626",
            BorderSubtleHex: "#442D30",
            HeroStartHex: "#2B171A",
            HeroEndHex: "#171518",
            CardSurfaceHex: "#231E20",
            WindowBgHex: "#121011"),
        new(
            Id: "Umemiya",
            DisplayName: "Umemiya Sky",
            CharacterInspo: "Hajime Umemiya",
            Description: "ฟ้าใสสว่าง-กรมท่าสะอาดตา โทนกว้างโล่งสำหรับการใช้งานต่อเนื่อง",
            AccentHex: "#38BDF8",
            AccentHoverHex: "#0284C7",
            BorderSubtleHex: "#2C3B4B",
            HeroStartHex: "#162330",
            HeroEndHex: "#15171C",
            CardSurfaceHex: "#1D222A",
            WindowBgHex: "#101318")
    ];

    public static ThemePreset Resolve(string? themeId)
    {
        if (string.IsNullOrWhiteSpace(themeId))
            return All[0];

        return All.FirstOrDefault(t => t.Id.Equals(themeId.Trim(), StringComparison.OrdinalIgnoreCase))
               ?? All[0];
    }
}
