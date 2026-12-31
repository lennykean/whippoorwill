using System;
using System.Collections.Generic;

using SkiaSharp;

namespace Whippoorwill.Windows.Overlay;

internal sealed class BirdPalette
{
    private static readonly BirdPalette[] All =
    [
        // Nightjar, the original artwork
        new(
            new SKColor(224, 162, 100),
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)),

        // Kingfisher
        Create(
            badgeAccent: new SKColor(45, 212, 191),
            darkShadow: "#1B4652",
            crownDark: "#1F5D6B",
            tailDark: "#247480",
            wingDark: "#288996",
            wingMid: "#2FA0AE",
            foldedMid: "#3FB4C0",
            chestMid: "#4FC5CE",
            crownHighlight: "#6DD8DF",
            wingHighlight: "#7EE0E3",
            lightAccent: "#CCFBF1"),

        // Blue jay
        Create(
            badgeAccent: new SKColor(96, 165, 250),
            darkShadow: "#253A6E",
            crownDark: "#2D4B8E",
            tailDark: "#365EB0",
            wingDark: "#3E70CC",
            wingMid: "#4C83E0",
            foldedMid: "#5E96EE",
            chestMid: "#6BA5F7",
            crownHighlight: "#86BAFC",
            wingHighlight: "#98C6FF",
            lightAccent: "#DBEAFE"),

        // Starling
        Create(
            badgeAccent: new SKColor(192, 132, 252),
            darkShadow: "#432564",
            crownDark: "#583082",
            tailDark: "#6E3BA1",
            wingDark: "#8248BC",
            wingMid: "#9458CF",
            foldedMid: "#A66CE0",
            chestMid: "#B47CEB",
            crownHighlight: "#C698F6",
            wingHighlight: "#D2ABFB",
            lightAccent: "#F3E8FF"),

        // Cardinal
        Create(
            badgeAccent: new SKColor(251, 113, 133),
            darkShadow: "#612138",
            crownDark: "#822A45",
            tailDark: "#A33453",
            wingDark: "#BD3F60",
            wingMid: "#D14E6E",
            foldedMid: "#E06381",
            chestMid: "#EB7591",
            crownHighlight: "#F593AA",
            wingHighlight: "#FAA5B9",
            lightAccent: "#FFE4E6"),

        // Meadowlark
        Create(
            badgeAccent: new SKColor(52, 211, 153),
            darkShadow: "#1D4D3B",
            crownDark: "#23664C",
            tailDark: "#2B7F5E",
            wingDark: "#32966F",
            wingMid: "#3CAB80",
            foldedMid: "#4EBF94",
            chestMid: "#60CFA4",
            crownHighlight: "#7CE0B9",
            wingHighlight: "#90E8C6",
            lightAccent: "#D1FAE5")
    ];

    private readonly IReadOnlyDictionary<string, string> _fillMap;

    private BirdPalette(SKColor badgeAccent, IReadOnlyDictionary<string, string> fillMap)
    {
        BadgeAccent = badgeAccent;
        _fillMap = fillMap;
    }

    internal static int Count => All.Length;

    internal SKColor BadgeAccent { get; }

    internal static BirdPalette Get(int index)
    {
        if (index <= 0)
        {
            return All[0];
        }

        return All[1 + ((index - 1) % (All.Length - 1))];
    }

    internal string MapFill(string hex)
    {
        return _fillMap.TryGetValue(hex, out var mapped) ? mapped : hex;
    }

    private static BirdPalette Create(
        SKColor badgeAccent,
        string darkShadow,
        string crownDark,
        string tailDark,
        string wingDark,
        string wingMid,
        string foldedMid,
        string chestMid,
        string crownHighlight,
        string wingHighlight,
        string lightAccent)
    {
        return new(
            badgeAccent,
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["#573138"] = darkShadow,
                ["#724036"] = crownDark,
                ["#965138"] = tailDark,
                ["#A95936"] = wingDark,
                ["#B76039"] = wingMid,
                ["#B9643B"] = wingMid,
                ["#BA6843"] = wingMid,
                ["#CF7950"] = foldedMid,
                ["#D78A4E"] = chestMid,
                ["#E0A264"] = crownHighlight,
                ["#ECA358"] = wingHighlight,
                ["#FFE2AB"] = lightAccent,
                ["#FFE5B0"] = lightAccent,
                ["#FFE7B2"] = lightAccent,
                ["#FFEDC9"] = lightAccent
            });
    }
}
