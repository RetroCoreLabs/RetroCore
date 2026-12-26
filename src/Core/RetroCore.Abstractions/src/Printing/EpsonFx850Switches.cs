//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

// Source: Epson, "ESC/P Reference Manual" (1997), Feature Summary p.F-99: "FX-850, year
// introduced 1987, DIP-switch settings". The manual lists what each switch does but not the
// factory positions, so a new object holds our values: every switch OFF except the country, which
// is U.S. (switches 1-6, 1-7 and 1-8 ON).

namespace RetroCore.Abstractions.Printing
{
    /// <summary>
    /// The two banks of DIP switches of the Epson FX-850 (the 1987 model), which set its
    /// power-up state (ESC/P Reference Manual, 1997, p.F-99).
    /// </summary>
    /// <remarks>
    /// <para>The printer model reads them when it is built and again at every ESC @, which
    /// returns the printer to its default settings (p.C-199). A new object holds our values,
    /// because the manual does not give the factory positions: U.S. characters, the italic
    /// character table, 11-inch forms, no skip over the perforation, no line feed with CR.</para>
    /// <para>Switch 1-5 (automatic tear-off) moves the paper only between jobs, and is kept
    /// only so the settings are complete.</para>
    /// </remarks>
    public sealed class EpsonFx850Switches
    {
        // ── Properties ──

        /// <summary>
        /// Gets or sets switch 1-1: ON "user-defined characters", OFF "ROM characters"
        /// (p.F-99). The manual does not say what ON does at power-up, so the model refuses it.
        /// </summary>
        public bool UserDefinedCharacters { get; set; }

        /// <summary>
        /// Gets or sets switch 1-2: ON prints the zero with a slash (p.F-99).
        /// </summary>
        public bool SlashedZero { get; set; }

        /// <summary>
        /// Gets or sets switch 1-3: ON selects the graphic character table at power-up, OFF the
        /// italic table (p.F-99; ESC t switches between them, p.C-79).
        /// </summary>
        public bool GraphicCharacterTable { get; set; }

        /// <summary>
        /// Gets or sets switch 1-4: ON IBM mode, OFF ESC/P mode (p.F-99). IBM mode is not
        /// modeled, so the model refuses it.
        /// </summary>
        public bool IbmMode { get; set; }

        /// <summary>
        /// Gets or sets switch 1-5: ON no automatic tear-off, OFF automatic tear-off (p.F-99).
        /// Nothing on the page.
        /// </summary>
        public bool NoAutomaticTearOff { get; set; }

        /// <summary>
        /// Gets or sets the international character set of switches 1-6, 1-7 and 1-8 (p.F-99):
        /// U.S., France, Germany, U.K., Denmark, Sweden, Italy or Spain, numbered as ESC R numbers
        /// them (ESC R 0-7, p.C-82). Japan has no switch setting and is refused by the model.
        /// </summary>
        public EpsonFx80Country Country { get; set; } = EpsonFx80Country.Usa;

        /// <summary>
        /// Gets or sets switch 2-1: ON 12-inch forms, OFF 11-inch forms (p.F-99).
        /// </summary>
        public bool TwelveInchPage { get; set; }

        /// <summary>
        /// Gets or sets switch 2-2: ON cut-sheet feeder mode (p.F-99). Single sheets are not
        /// modeled, so the model refuses it.
        /// </summary>
        public bool CutSheetFeeder { get; set; }

        /// <summary>
        /// Gets or sets switch 2-3: ON skips 1 inch over the perforation (p.F-99).
        /// </summary>
        public bool SkipOverPerforation { get; set; }

        /// <summary>
        /// Gets or sets switch 2-4: ON adds a line feed to every carriage return (p.F-99).
        /// </summary>
        public bool AutoLineFeed { get; set; }

        // ── Public methods ──

        /// <summary>
        /// Copies the settings.
        /// </summary>
        /// <returns>
        /// A new object with the same switch positions.
        /// </returns>
        public EpsonFx850Switches Copy()
        {
            return (EpsonFx850Switches)MemberwiseClone();
        }
    }
}
