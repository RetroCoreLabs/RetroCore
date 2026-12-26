//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Printing;

namespace RetroCore.Machines.Tiki100.Peripherals
{
    /// <summary>
    /// High-level emulation of the Tiki-100 Centronics printer port. The physical
    /// interface is a Z80 PIO at I/O ports <c>0x08</c>..<c>0x0B</c>; this models only
    /// the printer-facing behaviour needed to capture output — it is not a full PIO.
    /// </summary>
    /// <remarks>
    /// Wiring (verified against the legacy TikiParalell notes and another emulator's Tiki-100
    /// driver, read as a description of the board — PIO Port A output = data latch, Port B bit 0 =
    /// /STROBE, Port B input bits 4/5/6 = ACK/BUSY/PERROR):
    ///  - Write <c>0x08</c> (PIO Port A data): the 8 Centronics data bits — latched.
    ///  - Write <c>0x09</c> (PIO Port B data): bit 0 is the active-low /STROBE. A
    ///    falling edge (idle-high 1 -> 0) latches the current data byte to the printer.
    ///  - Read <c>0x09</c> (PIO Port B data): the status lines. We report ever-ready
    ///    (not busy, paper present) so guest print loops never stall on a captured
    ///    printer.
    ///  - Writes/reads of the PIO control registers (<c>0x0A</c>/<c>0x0B</c>) are mode
    ///    configuration and are accepted but ignored by this HLE.
    /// <para>The strobe and the printer behind it are the shared
    /// <see cref="CentronicsPort"/> (the printer takes the byte when the strobe starts); this
    /// class keeps only what is the Tiki-100's own: which PIO port and bit carry the data and the
    /// strobe, and what the status read returns.</para>
    /// <para>The bytes go to <see cref="Printer"/> (<see cref="PortPrinter"/>, port id
    /// <c>centronics</c>): the plain text printer model until another is set, and the outputs the
    /// machine's printer settings give it.</para>
    /// </remarks>
    public sealed class TikiCentronicsPort
    {
        // ── Fields ──

        // The data lines, the strobe and the printer behind them. From power on the strobe is
        // inactive (bit 0 idle high) and the data latch holds 0.
        private readonly CentronicsPort _port = new CentronicsPort(PortId, "Centronics printer", CentronicsStrobeEdge.Start,
            strobeActiveFromReset: false, dataFromReset: 0x00);

        // ── Constants ──

        /// <summary>
        /// The port's id for settings, the <c>machine.print.setup</c> command and file names.
        /// </summary>
        public const string PortId = "centronics";

        // Port B bit 0 is the active-low /STROBE. Idle high; a 1->0 edge prints.
        private const byte StrobeBit = 0x01;

        // ── Properties ──

        /// <summary>
        /// Gets the printer on the port: its model, its outputs and the captured text.
        /// </summary>
        public PortPrinter Printer => _port.Printer;

        // ── Public methods ──

        /// <summary>Handle a CPU read of a parallel-port I/O address (0x08..0x0B).</summary>
        /// <param name="port">The I/O port being read.</param>
        /// <returns>The byte the CPU sees.</returns>
        public byte Read(uint port)
        {
            int offset = (int)(port & 0x03);
            // Port B (offset 1) carries the Centronics status. Report ready: BUSY=0,
            // PERROR=0, ACK idle — so a guest print loop always proceeds.
            if (offset == 0x01)
            {
                return 0x00;
            }
            // Port A data / PIO control registers have nothing to return here.
            return 0x00;
        }

        /// <summary>Handle a CPU write to a parallel-port I/O address (0x08..0x0B).</summary>
        /// <param name="port">The I/O port being written.</param>
        /// <param name="value">The byte the CPU is writing.</param>
        public void Write(uint port, byte value)
        {
            int offset = (int)(port & 0x03);
            switch (offset)
            {
                case 0x00:
                    // PIO Port A output = the 8 Centronics data bits. Latch them.
                    _port.Data = value;
                    break;

                case 0x01:
                    // PIO Port B output. Bit 0 is /STROBE (active low): a falling edge
                    // (1 -> 0) latches the currently-presented data byte to the printer.
                    _port.SetStrobe((value & StrobeBit) == 0);
                    break;

                    // 0x02 / 0x03 = PIO Port A / Port B control registers (mode config).
                    // Accepted but not modelled by this printer-only HLE.
            }
        }

        /// <summary>Reset the port and clear captured output.</summary>
        public void Reset()
        {
            _port.Reset();
            Printer.Clear();
        }
    }
}
