//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Printing;
using RetroCore.Chips.Sun;

namespace RetroCore.Machines.Sun4m
{
    /// <summary>
    /// A Centronics printer on the parallel port of the NCR89C100 DMA2: the cable between the
    /// chip's pins and the shared printer end (<see cref="CentronicsPort"/>).
    /// </summary>
    /// <remarks>
    /// <para><b>Polarity at the pins</b></para>
    /// The DMA2 manual draws every handshake signal at the chip's pins and says "Polarities on
    /// the interface cable should be inverted (except p_data)" (NCR89C100, SPARCclassic Engine
    /// OEM Technical Manual 801-3137-10 part three, pages 3-45 and 3-46). So p_d_strb high at the
    /// pin is the cable's -STROBE low (active), p_ack high is the -ACK pulse, and p_bsy_ low is
    /// the cable's BUSY high.
    /// <para><b>The printer's answer</b></para>
    /// The printer takes the byte at the end of the strobe pulse and answers at once: BUSY for
    /// the time it takes the byte, an ACK pulse, and BUSY off again. One answer serves all three
    /// DMA protocols (page 3-44): with ACK_OP the chip waits for the p_ack pulse, with BUSY_OP
    /// for the p_bsy_ pulse, and with neither it only sees BUSY gate the next byte, which is off
    /// again before the next byte starts. The shared printer end is never busy for longer
    /// (<see cref="CentronicsPort"/>), so the answer takes no time.
    /// <para><b>err, slct, paper empty</b></para>
    /// The chip reads these from the printer, but the board's buffers between the connector and
    /// the chip are not described, so their polarity at the pins is not known. They stay at the
    /// levels <see cref="Dma2ParallelPort"/> already assumes for them (all low, Nuget BUGS.md,
    /// Sun-4m parallel port row).
    /// </remarks>
    public sealed class Sun4mParallelPrinter
    {
        // ── Fields ──

        private readonly Dma2ParallelPort _chip;

        // The data lines, the strobe and the printer behind them (the shared Centronics code).
        private readonly CentronicsPort _port;

        // ── Constants ──

        /// <summary>
        /// The port's id for settings, the <c>machine.print.setup</c> command and file names.
        /// </summary>
        public const string PortId = "parallel";

        // ── Constructors ──

        /// <summary>
        /// Puts a printer on the chip's parallel port.
        /// </summary>
        /// <param name="chip">
        /// The DMA2 parallel port.
        /// </param>
        public Sun4mParallelPrinter(Dma2ParallelPort chip)
        {
            _chip = chip;
            // The strobe is inactive and the data lines low from power on: P_DR's reset value is
            // undefined (page 3-56) and Dma2ParallelPort assumes 0.
            _port = new CentronicsPort(PortId, "Parallel port (Centronics)", CentronicsStrobeEdge.End,
                strobeActiveFromReset: false, dataFromReset: 0);
            _port.Acknowledged += OnAcknowledged;
            _chip.OnOutputsChanged += OnOutputs;
            Idle();
        }

        // ── Properties ──

        /// <summary>
        /// Gets the printer on the port.
        /// </summary>
        public PortPrinter Printer => _port.Printer;

        // ── Public methods ──

        /// <summary>
        /// Power-on reset: the print job in progress ends, and the printer's lines go back to
        /// idle. Call after the chip's own reset.
        /// </summary>
        public void Reset()
        {
            _port.Reset();
            Idle();
        }

        // ── Private methods ──

        // The data lines and the strobe as the chip drives them.
        private void OnOutputs(byte data, bool strobe)
        {
            _port.Data = data;
            _port.SetStrobe(strobe);
        }

        // The printer took the byte: BUSY (p_bsy_ low), the ACK pulse (p_ack high, then low), and
        // BUSY off again.
        private void OnAcknowledged()
        {
            _chip.SetInputPins(false, false, false, strobe: false, acknowledge: false, busy: false);
            _chip.SetInputPins(false, false, false, strobe: false, acknowledge: true, busy: false);
            _chip.SetInputPins(false, false, false, strobe: false, acknowledge: false, busy: true);
        }

        // A ready printer: no ACK, not BUSY (p_bsy_ high).
        private void Idle()
        {
            _chip.SetInputPins(false, false, false, strobe: false, acknowledge: false, busy: true);
        }
    }
}
