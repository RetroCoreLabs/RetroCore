//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using Avalonia.Media;
using FrameTheme = RetroFrame.Avalonia.Themes.ThemeDefinition;
using FramePalette = RetroFrame.Avalonia.Themes.Palette;

namespace RetroCore.Desktop.Themes;

/// <summary>
/// Builds a RetroCore theme from a RetroFrame theme's own colour set, for every RetroFrame theme
/// RetroCore has no hand-made colours for (RetroFrame's newer built-in themes and the themes a
/// user makes). No colour is made up here: each RetroCore colour is taken from one of RetroFrame's
/// colour roles (house UI guide section 9).
/// </summary>
internal static class FrameThemeColours
{
    /// <summary>
    /// The RetroCore theme for a RetroFrame theme, with RetroFrame's id, name, variant and colours.
    /// </summary>
    /// <param name="frame">
    /// The RetroFrame theme.
    /// </param>
    /// <returns>
    /// A new RetroCore theme whose id is the RetroFrame id.
    /// </returns>
    public static ThemeDefinition From(FrameTheme frame)
    {
        FramePalette p = frame.Palette;

        // A role RetroFrame leaves empty is worked out the way RetroFrame's Palette describes it:
        // muted text is the secondary text colour, the screen is #0C0E10.
        string muted = p.TextMuted.Length == 0 ? p.TextSecondary : p.TextMuted;

        return new ThemeDefinition
        {
            Id = frame.Id,
            DisplayName = frame.DisplayName,
            Variant = frame.Variant,
            WindowBackground = C(p.Window),
            PanelBackground = C(p.Panel),
            SectionBackground = C(p.Panel),
            HoverBackground = C(p.Hover),
            SelectedBackground = C(p.Selected),
            // RetroFrame's "raised" role is the background of input boxes.
            TextBoxBackground = C(p.Raised),
            Border = C(p.Line),
            // Guide section 9: the keyboard focus ring is in the accent colour.
            FocusBorder = C(p.Accent),
            PrimaryText = C(p.Text),
            SecondaryText = C(p.TextSecondary),
            DisabledText = C(muted),
            Accent = C(p.Accent),
            // RetroFrame has one accent per theme (guide section 9) and no hover shade of it.
            AccentHover = C(p.Accent),
            SecondaryButton = C(p.Raised),
            SecondaryButtonBorder = C(p.LineStrong),
            Error = C(p.Fault),
            Success = C(p.Success),
            Warning = C(p.Warning),
            // Section headings take the theme's own item shades, which RetroFrame checks for
            // contrast against that theme's background.
            SectionHeader1 = C(p.Items.Blue),
            SectionHeader2 = C(p.Items.Teal),
            SectionHeader3 = C(p.Items.Violet),
            SectionHeader4 = C(p.Items.Magenta),
            TransferIndicator = C(p.Accent),
            RecordIndicator = C(p.Fault),
            ErrorPanelBackground = C(p.FaultBackground),
            ErrorPanelBorder = C(p.Fault),
            ErrorPanelText = C(p.FaultText),
            CodeKeyword = C(p.Items.Teal),
            CodeString = C(p.Items.Pink),
        };
    }

    /// <summary>Reads a #RRGGBB colour from RetroFrame's colour table.</summary>
    /// <param name="hex">The colour text.</param>
    /// <returns>The colour.</returns>
    private static Color C(string hex) => Color.Parse(hex);
}
