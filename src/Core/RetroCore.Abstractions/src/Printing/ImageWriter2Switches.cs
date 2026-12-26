//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

// Source: Apple, "ImageWriter II Technical Reference Manual" (1986), chapter 2 "DIP Switches",
// Table 2-1 (p.22-23) and the switch descriptions (p.24-27), and Appendix A Table A-3 (p.136-137).
// The factory settings for the USA are the self-test printout DIPSW1(00000100) DIPSW2(1100)
// (p.22): only switch 1-6 closed in assembly 1, and switches 2-1 and 2-2 closed in assembly 2.

namespace RetroCore.Abstractions.Printing
{
    /// <summary>
    /// The eight language character groups of the ImageWriter II (Figure 2-2, p.24), in the order
    /// of their switch code: switch 1-1 (or software switch A-1) is bit 0, 1-2 bit 1, 1-3 bit 2
    /// (Table 2-1, p.22; Table 3-2, p.32).
    /// </summary>
    public enum ImageWriter2Language
    {
        /// <summary>American: all three switches open.</summary>
        American = 0,

        /// <summary>Italian: switch 1-1 closed.</summary>
        Italian = 1,

        /// <summary>Danish: switch 1-2 closed.</summary>
        Danish = 2,

        /// <summary>British: switches 1-1 and 1-2 closed.</summary>
        British = 3,

        /// <summary>German: switch 1-3 closed.</summary>
        German = 4,

        /// <summary>Swedish: switches 1-1 and 1-3 closed.</summary>
        Swedish = 5,

        /// <summary>French: switches 1-2 and 1-3 closed.</summary>
        French = 6,

        /// <summary>Spanish: all three switches closed.</summary>
        Spanish = 7,
    }

    /// <summary>
    /// The character pitch DIP switches 1-6 and 1-7 choose at power-on (Table 2-1, p.23).
    /// </summary>
    public enum ImageWriter2PitchSwitch
    {
        /// <summary>10 characters per inch (Pica): both switches open.</summary>
        Pica,

        /// <summary>12 characters per inch (Elite): switch 1-6 closed, the factory setting.</summary>
        Elite,

        /// <summary>17 characters per inch (Ultracondensed): switch 1-7 closed.</summary>
        Ultracondensed,

        /// <summary>160 dots per inch (Elite proportional): both switches closed.</summary>
        EliteProportional,
    }

    /// <summary>
    /// The DIP switches of an Apple ImageWriter II (two assemblies, 14 switches, p.21-27). The
    /// values a new object has are the factory settings for the USA (p.22).
    /// </summary>
    /// <remarks>
    /// <para>Assembly 1 sets power-on defaults that commands can change; assembly 2 sets things no
    /// command can change (p.24). Of assembly 2 only the protocol is kept here: the baud rate
    /// (switches 2-1, 2-2) is not, because the serial line hands the printer whole bytes whatever
    /// rate the computer sends at; the option card (2-4) is not, because no option card is built;
    /// switches 2-5 and 2-6 are the factory's hammer timing (p.27).</para>
    /// </remarks>
    public sealed class ImageWriter2Switches
    {
        // ── Properties ──

        /// <summary>
        /// Gets or sets the language character group (switches 1-1, 1-2, 1-3, p.24-25). Factory:
        /// American.
        /// </summary>
        public ImageWriter2Language Language { get; set; } = ImageWriter2Language.American;

        /// <summary>
        /// Gets or sets a value indicating whether the form is 12 inches long instead of 11
        /// (switch 1-4 closed, p.25). Factory: open, 11 inches.
        /// </summary>
        public bool TwelveInchForm { get; set; }

        /// <summary>
        /// Gets or sets a value indicating whether perforation skip is on at power-on (switch 1-5
        /// closed, p.25). Factory: open, off.
        /// </summary>
        public bool PerforationSkip { get; set; }

        /// <summary>
        /// Gets or sets the character pitch at power-on (switches 1-6 and 1-7, p.26). Factory:
        /// Elite, 12 characters per inch.
        /// </summary>
        public ImageWriter2PitchSwitch Pitch { get; set; } = ImageWriter2PitchSwitch.Elite;

        /// <summary>
        /// Gets or sets a value indicating whether a line feed is added after every carriage
        /// return (switch 1-8 closed, p.26). Factory: open, no line feed added.
        /// </summary>
        public bool LineFeedAfterCarriageReturn { get; set; }

        /// <summary>
        /// Gets or sets a value indicating whether the printer uses the XON/XOFF protocol instead
        /// of the hardware handshake on its DTR line (switch 2-3 closed, p.27). Factory: open,
        /// hardware handshake.
        /// </summary>
        public bool XonXoff { get; set; }

        // ── Public methods ──

        /// <summary>
        /// Copies the switch settings.
        /// </summary>
        /// <returns>
        /// A new object with the same settings.
        /// </returns>
        public ImageWriter2Switches Copy()
        {
            return (ImageWriter2Switches)MemberwiseClone();
        }
    }
}
