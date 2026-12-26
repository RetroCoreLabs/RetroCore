//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

// Source: Epson, "FX-80 Printer User's Manual" (1983), Appendix K "Switch Settings", p.295-297:
// Table K-1 (the switches and their factory settings, shaded) and the text after it.

namespace RetroCore.Abstractions.Printing
{
    /// <summary>
    /// The two banks of DIP switches inside an Epson FX-80, which set its power-up state.
    /// </summary>
    /// <remarks>
    /// <para>The printer reads them only at power-up (p.295); the model reads them when it is
    /// built and again at every Master Reset, (ESC)"@", which returns every mode to its
    /// power-up state (p.258). A new object holds the factory settings of Table K-1 (p.295).</para>
    /// <para>Switch 1-3 (paper-out detection) and switch 2-2 (bell) change nothing on the
    /// page and are kept only so the settings are complete.</para>
    /// </remarks>
    public sealed class EpsonFx80Switches
    {
        // ── Properties ──

        /// <summary>
        /// Gets or sets the international character set picked by switches 1-6, 1-7 and 1-8
        /// (p.296; factory: all ON, USA). Japan has no switch setting (p.74) and is refused by
        /// the model.
        /// </summary>
        public EpsonFx80Country Country { get; set; } = EpsonFx80Country.Usa;

        /// <summary>
        /// Gets or sets switch 1-5: ON makes Emphasized Mode the default (p.296; factory OFF).
        /// </summary>
        public bool EmphasizedDefault { get; set; }

        /// <summary>
        /// Gets or sets switch 1-4: ON gives the 2K RAM to the communications buffer, OFF to
        /// user-defined characters (p.296; factory OFF).
        /// </summary>
        public bool CommunicationsBuffer { get; set; }

        /// <summary>
        /// Gets or sets switch 1-3: ON turns paper-out detection off (p.296; factory OFF).
        /// </summary>
        public bool PaperOutDetectionOff { get; set; }

        /// <summary>
        /// Gets or sets switch 1-2: ON prints the zero with a slash (p.296; factory OFF).
        /// </summary>
        public bool SlashedZero { get; set; }

        /// <summary>
        /// Gets or sets switch 1-1: ON makes Compressed Mode the default (p.297; factory OFF).
        /// </summary>
        public bool CompressedDefault { get; set; }

        /// <summary>
        /// Gets or sets switch 2-4: ON adds a line feed to every carriage return (p.297; factory
        /// OFF).
        /// </summary>
        public bool AutoLineFeed { get; set; }

        /// <summary>
        /// Gets or sets switch 2-3: ON skips 1 inch over the perforation at the bottom of every
        /// form (p.297; factory OFF).
        /// </summary>
        public bool SkipOverPerforation { get; set; }

        /// <summary>
        /// Gets or sets switch 2-2: ON lets the buzzer sound (p.297; factory ON).
        /// </summary>
        public bool Bell { get; set; } = true;

        /// <summary>
        /// Gets or sets switch 2-1: ON keeps the printer selected, so DC1 and DC3 do nothing;
        /// OFF lets DC3 deselect it until DC1 (p.297; factory ON).
        /// </summary>
        public bool AlwaysSelected { get; set; } = true;

        // ── Public methods ──

        /// <summary>
        /// Copies the settings.
        /// </summary>
        /// <returns>
        /// A new object with the same switch positions.
        /// </returns>
        public EpsonFx80Switches Copy()
        {
            return (EpsonFx80Switches)MemberwiseClone();
        }
    }
}
