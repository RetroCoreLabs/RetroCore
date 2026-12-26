//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

// Source for this printer: Epson, "FX-80 Printer User's Manual" by David A. Kater, 1983, part
// P8294014-0 (bitsavers: pdf/epson/printer/P8294014-0_FX80_Users_Manual_1983.pdf). Every command
// is in EpsonNinePinPrinter, which is this manual turned into code; this class is the model's name,
// its switches and its command set exactly as Appendix D (p.255-263) lists it.

namespace RetroCore.Abstractions.Printing
{
    /// <summary>
    /// The Epson FX-80 9-pin dot-matrix printer: the FX-80's ESC codes and nothing more. An ESC
    /// letter its command list does not have (ESC t of the later printers, for one) fails loudly.
    /// </summary>
    /// <remarks>
    /// The commands, the page geometry, our values and what is not modeled are described on
    /// <see cref="EpsonNinePinPrinter"/>.
    /// </remarks>
    [PrinterModel(Id = ModelId, Name = "Epson FX-80", Maker = "Epson", Connections = PrinterConnection.Parallel | PrinterConnection.Serial,
        Description = "9-pin dot-matrix printer, ESC codes at FX-80 level: Pica, Elite, Compressed, Expanded, Proportional, bit-image graphics, international sets, user-defined characters.")]
    public sealed class EpsonFx80Printer : EpsonNinePinPrinter
    {
        // ── Constants ──

        /// <summary>
        /// The model's id in settings and the <c>.ini</c> command.
        /// </summary>
        public const string ModelId = "fx80";

        /// <summary>
        /// The name prefix of the fonts the text runs ask for; the stand-in Courier draws them.
        /// </summary>
        public const string FontPrefix = "FX-80 ";

        // ── Constructors ──

        /// <summary>
        /// Builds the printer with the factory switch settings (Appendix K p.295), for the model
        /// catalogue.
        /// </summary>
        public EpsonFx80Printer()
            : this(new EpsonFx80Switches())
        {
        }

        /// <summary>
        /// Builds the printer with its DIP switches set.
        /// </summary>
        /// <param name="switches">
        /// The switch settings; the model keeps a copy.
        /// </param>
        /// <exception cref="ArgumentNullException">
        /// Thrown when <paramref name="switches"/> is null.
        /// </exception>
        /// <exception cref="NotSupportedException">
        /// Thrown when the switches ask for Japan, which has no switch setting (p.74).
        /// </exception>
        public EpsonFx80Printer(EpsonFx80Switches switches)
            : base(CheckSwitches(switches))
        {
            PowerUp();
        }

        // ── Properties ──

        /// <inheritdoc/>
        public override string Name => "Epson FX-80";

        /// <summary>
        /// Gets a copy of the DIP switch settings.
        /// </summary>
        public EpsonFx80Switches Switches => PowerUpSettings;

        /// <summary>
        /// Gets the active international character set.
        /// </summary>
        public EpsonFx80Country Country => Fx80Country;

        /// <inheritdoc/>
        protected override string FontNamePrefix => FontPrefix;

        // ── Private methods ──

        // The switches, refused before anything is built when they ask for Japan (p.74).
        private static EpsonFx80Switches CheckSwitches(EpsonFx80Switches switches)
        {
            if (switches == null) throw new ArgumentNullException(nameof(switches));
            if (switches.Country == EpsonFx80Country.Japan)
            {
                throw new NotSupportedException("Epson FX-80: Japan cannot be set with the switches (manual p.74); use ESC R 8.");
            }
            return switches;
        }
    }
}
