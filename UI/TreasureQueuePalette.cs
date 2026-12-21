using System.Numerics;
using SentinelCore.UI;

namespace SentinelHub.UI;

// Queue opacity is controlled by the map settings. Shared surfaces may carry
// a shell alpha, which must not be multiplied into card or link opacity.
internal static class TreasureQueuePalette
{
    internal static Vector4 Card => Appearance.Styled ? SentinelThemePalette.Surface with { W = 1f } :
        ObsidianStyle.Active ? Obsidian.Color(Obsidian.Panel) : new(.092f, .125f, .148f, 1);
    internal static Vector4 CardHover => Appearance.Styled ? SentinelThemePalette.SurfaceHover with { W = 1f } :
        ObsidianStyle.Active ? Obsidian.Color(0x23382f) : new(.105f, .175f, .195f, 1);
    internal static Vector4 Border => Appearance.Styled ? SentinelThemePalette.Border with { W = 1f } :
        ObsidianStyle.Active ? Obsidian.Color(Obsidian.Rule) : new(.20f, .27f, .31f, 1);
    internal static Vector4 Accent => Appearance.Styled ? SentinelThemePalette.Accent with { W = 1f } :
        ObsidianStyle.Active ? Obsidian.Color(Obsidian.Mint) : new(.19f, .80f, .84f, 1);
    internal static Vector4 Text => Appearance.Styled ? SentinelThemePalette.Text with { W = 1f } :
        ObsidianStyle.Active ? Obsidian.Color(Obsidian.Ink) : new(.91f, .94f, .96f, 1);
    internal static Vector4 Muted => Appearance.Styled ? SentinelThemePalette.Muted with { W = 1f } :
        ObsidianStyle.Active ? Obsidian.Color(Obsidian.Muted) : new(.59f, .67f, .73f, 1);
    internal static Vector4 Link => Appearance.Styled ? SentinelThemePalette.AccentStrong with { W = 1f } :
        ObsidianStyle.Active ? Obsidian.Color(Obsidian.Mint) : new(.32f, .70f, .98f, 1);
    internal static Vector4 Button => Appearance.Styled ? SentinelThemePalette.SurfaceRaised with { W = 1f } :
        ObsidianStyle.Active ? Obsidian.Color(0x292c2f) : new(.12f, .17f, .20f, 1);
    internal static Vector4 ButtonHover => Appearance.Styled ? SentinelThemePalette.SurfaceHover with { W = 1f } :
        ObsidianStyle.Active ? Obsidian.Color(0x225742) : new(.16f, .28f, .32f, 1);
    internal static Vector4 ButtonActive => Appearance.Styled ? SentinelThemePalette.SurfaceActive with { W = 1f } :
        ObsidianStyle.Active ? Obsidian.Color(0x17604a) : new(.18f, .36f, .40f, 1);
}
