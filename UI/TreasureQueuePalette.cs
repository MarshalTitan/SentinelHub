using System.Numerics;
using SentinelCore.UI;

namespace SentinelHub.UI;

internal static class TreasureQueuePalette
{
    internal static Vector4 Card => ObsidianStyle.Active ? Obsidian.Color(Obsidian.Panel) : new(.092f, .125f, .148f, 1);
    internal static Vector4 CardHover => ObsidianStyle.Active ? Obsidian.Color(0x23382f) : new(.105f, .175f, .195f, 1);
    internal static Vector4 Border => ObsidianStyle.Active ? Obsidian.Color(Obsidian.Rule) : new(.20f, .27f, .31f, 1);
    internal static Vector4 Accent => ObsidianStyle.Active ? Obsidian.Color(Obsidian.Mint) : new(.19f, .80f, .84f, 1);
    internal static Vector4 Text => ObsidianStyle.Active ? Obsidian.Color(Obsidian.Ink) : new(.91f, .94f, .96f, 1);
    internal static Vector4 Muted => ObsidianStyle.Active ? Obsidian.Color(Obsidian.Muted) : new(.59f, .67f, .73f, 1);
    internal static Vector4 Link => ObsidianStyle.Active ? Obsidian.Color(Obsidian.Mint) : new(.32f, .70f, .98f, 1);
    internal static Vector4 Button => ObsidianStyle.Active ? Obsidian.Color(0x292c2f) : new(.12f, .17f, .20f, 1);
    internal static Vector4 ButtonHover => ObsidianStyle.Active ? Obsidian.Color(0x225742) : new(.16f, .28f, .32f, 1);
    internal static Vector4 ButtonActive => ObsidianStyle.Active ? Obsidian.Color(0x17604a) : new(.18f, .36f, .40f, 1);
}
