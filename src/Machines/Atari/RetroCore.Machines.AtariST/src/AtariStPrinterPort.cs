//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Printing;
using RetroCore.Chips.GeneralInstruments.YM2149;
using RetroCore.Chips.Motorola.MFP.MC68901;

namespace RetroCore.Machines.AtariST
{
    /// <summary>
    /// The Atari ST's Centronics printer port, and the printer on its cable.
    /// </summary>
    /// <remarks>
    /// <para>All from Atari ST Internals (Abacus Software, 1985):</para>
    /// <list type="bullet">
    ///   <item><description><b>Data and strobe.</b> Section 2.3 "The Centronics Interface": "The
    ///   data lines and the strobe of the universal port of the sound chip are used"; pin 1
    ///   "-STROBE indicates the validity of the byte on the data lines to the connected device
    ///   by a low pulse", pins 2-9 DATA. The YM2149 register list (page 59): port A "Bit 5
    ///   Centronics strobe"; the data is port B (R15). The BIOS listing of the printer output
    ///   routine (at $6C18 in the book's TOS) sets port B as an output in the mixer (R7), writes
    ///   the character to port B, then "Strobe low" and "Strobe high" on port A bit 5. The
    ///   printer takes the byte when the strobe goes low.</description></item>
    ///   <item><description><b>Busy.</b> Pin 11 "BUSY is always placed high by the printer when
    ///   it is not able to receive additional data"; MFP I/O port (page 60) "Bit 0 Centronics
    ///   busy"; the BIOS "lstostat" routine tests bit 0 of $FFFA01 and reports "Still busy" when
    ///   it is 1. Our printer is never busy (<see cref="PortPrinter.IsReady"/>), so GPIP0 is
    ///   held low.</description></item>
    ///   <item><description><b>Acknowledge.</b> Not wired: "All other pins are unused."
    ///   </description></item>
    /// </list>
    /// <para>The pins: R7 bits 6 and 7 set ports A and B as inputs (0) or outputs (1) (the
    /// AY-3-8910 register layout, <c>AY38910Constants</c>). A port set as an input does not
    /// drive its pins, and this port reads them high then (the strobe inactive, the data
    /// 0xFF); the book does not say what the cable sees in that case, so this is an assumption
    /// (BUGS.md row "Atari ST printer port").</para>
    /// <para>Single-threaded: the machine's thread calls every member.</para>
    /// </remarks>
    public sealed class AtariStPrinterPort
    {
        // ── Fields ──

        private readonly YM2149 _psg;
        private readonly MC68901MFP _mfp;

        // The data lines, the strobe and the printer behind them (the shared Centronics code). The
        // strobe is active while port A bit 5 is 0; the printer takes the byte as it goes low.
        private readonly CentronicsPort _port;

        // ── Constants ──

        /// <summary>
        /// The port's id for settings, the <c>machine.print.setup</c> command and file names.
        /// </summary>
        public const string PortId = "parallel";

        // R7: port A output (bit 6) and port B output (bit 7).
        private const byte PortAOutput = 0x40;
        private const byte PortBOutput = 0x80;

        // Port A bit 5: the Centronics strobe, active low.
        private const byte StrobeBit = 0x20;

        // MFP GPIP bit 0: Centronics busy, high when the printer cannot take a byte.
        private const int BusyGpipBit = 0;

        // The mixer register's index.
        private const int MixerRegister = 7;

        // ── Constructors ──

        /// <summary>
        /// Puts a printer on the ST's printer port, with the plain text printer model until the
        /// machine's printer settings choose another.
        /// </summary>
        /// <param name="psg">
        /// The YM2149, whose port B drives the data lines and port A bit 5 the strobe.
        /// </param>
        /// <param name="mfp">
        /// The MC68901, whose GPIP0 reads the printer's busy line.
        /// </param>
        public AtariStPrinterPort(YM2149 psg, MC68901MFP mfp)
        {
            _psg = psg;
            _mfp = mfp;
            _port = new CentronicsPort(PortId, "Printer port (Centronics)", CentronicsStrobeEdge.Start,
                strobeActiveFromReset: false, dataFromReset: 0xFF);
            _psg.OnPortAWrite += OnPortWrite;
            _psg.OnPortBWrite += OnPortWrite;
            _psg.OnMixerWrite += OnPortWrite;
            DriveBusy();
        }

        // ── Properties ──

        /// <summary>
        /// Gets the printer on the cable: its model, its outputs and its pages.
        /// </summary>
        public PortPrinter Printer => _port.Printer;

        // ── Public methods ──

        /// <summary>
        /// Power-on reset, called after the YM2149's and the MFP's own resets: both PSG ports are
        /// inputs again, so the strobe is inactive and the data lines high; the print job in
        /// progress ends, so its outputs get all of it; GPIP0 reads the printer's busy line.
        /// </summary>
        public void Reset()
        {
            _port.Reset();
            DriveBusy();
        }

        // ── Private methods ──

        // A write to port A, port B or the mixer: the pins follow the registers and directions.
        // Port B first, so a strobe that starts in this write takes the byte now on the lines.
        private void OnPortWrite(byte value)
        {
            byte mixer = _psg.GetRegister(MixerRegister);
            _port.Data = (mixer & PortBOutput) != 0 ? _psg.PortB : (byte)0xFF;
            bool strobePin = (mixer & PortAOutput) == 0 || (_psg.PortA & StrobeBit) != 0;
            _port.SetStrobe(!strobePin);
            DriveBusy();
        }

        // GPIP0 follows the printer's busy line (high = busy).
        private void DriveBusy()
        {
            _mfp.SetPortLineInput(BusyGpipBit, _port.Busy);
        }
    }
}
