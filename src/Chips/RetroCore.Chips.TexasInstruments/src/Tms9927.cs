//
// SPDX-License-Identifier: MIT AND BSD-3-Clause
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// Ported, and changed since, from MAME:
//   https://github.com/mamedev/mame/blob/master/src/devices/video/tms9927.cpp
//   license:BSD-3-Clause, copyright-holders:Aaron Giles
// The licence text is in THIRD-PARTY-NOTICES.txt of this package.
//

using System;
using RetroCore.Abstractions.Chips;
using RetroCore.Chips.Base;

namespace RetroCore.Chips.TexasInstruments
{
    /// <summary>
    /// Raised when the VSYNC output changes level: true on the rising edge, false on the falling edge.
    /// </summary>
    /// <param name="level">
    /// The new VSYNC level.
    /// </param>
    public delegate void Tms9927SyncSignal(bool level);

    /// <summary>
    /// Texas Instruments TMS9927 / TMS9937 video timer/controller (VTC), also sold as the
    /// SMC CRT5027. The 9 control registers, the cursor and the command strobes, plus the derived
    /// display geometry a downstream character generator needs.
    /// </summary>
    /// <remarks>
    /// <para><b>What the chip is</b></para>
    /// A timing chip only. It counts characters, scan lines and data rows, outputs H0-H7 / R0-R4 /
    /// DR0-DR5 to the refresh RAM and character generator, and produces HSYNC, VSYNC, BLANK and
    /// CURSOR. It generates no pixels and holds no character ROM: pixel generation belongs to the
    /// board (on the TDV-2215 the char RAM, attribute RAM and the U63 generator ROM).
    /// <para><b>Register decode (TI data sheet, matches MAME tms9927.cpp)</b></para>
    /// TI numbers bits 0..7 from MSB to LSB in its documentation. The values below use normal bit
    /// numbering:
    ///  - R0: characters per line minus 1.
    ///  - R1: bit 7 interlace, bits 3-6 HSYNC width minus 1, bits 0-2 HSYNC delay minus 1.
    ///  - R2: bits 3-6 scans per data row minus 1, bits 0-2 characters per data row code.
    ///  - R3: bits 6-7 skew, bits 0-5 data rows per frame minus 1.
    ///  - R4: scan lines per frame = 2 x R4 + 256 non-interlaced, 2 x R4 + 513 interlaced.
    ///  - R5: vertical data start, scan lines after the start of VSYNC.
    ///  - R6: bits 0-5 last displayed data row.
    ///  - R7 / R8: cursor character and row address, loaded at offsets 0xC / 0xD, read at 0x8 / 0x9.
    /// The legacy Emulated.HW TI9927 read the characters-per-row code from bits 5-7 and got 64
    /// columns for the TDV-2215's 0x6D; bits 0-2 give the correct 80.
    /// <para><b>Timing model</b></para>
    /// <see cref="Tick"/> is one frame: it raises <see cref="OnVSync"/> (true, then false) and
    /// advances the cursor blink phase. Register the chip with the scheduler at the frame rate,
    /// which <see cref="FrameRateHz"/> computes from the registers and the character clock
    /// (dot clock divided by dots per character; the TDV-2215's 20.2608 MHz / 9 gives exactly
    /// 50.00 Hz with its register set). HSYNC is not raised: nothing on the boards seen so far
    /// polls it.
    /// <para><b>Not modelled</b></para>
    /// The self-load modes only latch the reset state (a real part reads R0-R6 from an external
    /// PROM), the skew delays, interlace field handling and the DCC dot-counter-carry input.
    /// </remarks>
    [Chip(2_251_200,
        Name = "TMS9927 VTC",
        Description = "Video timer/controller: character, scan-line and data-row counters, HSYNC/VSYNC/BLANK/CURSOR timing, no pixels",
        Manufacturer = "Texas Instruments",
        PartNumber = "TMS9927",
        Year = 1979)]
    [ChipRegisterMap(typeof(Tms9927Register))]
    public sealed class Tms9927 : ChipBase, IIODevice
    {
        /// <summary>
        /// Table 3 of the data sheet: active characters per data row for R2 bits 0-2.
        /// </summary>
        private static readonly byte[] s_charsPerRowByCode = { 20, 32, 40, 64, 72, 80, 96, 132 };

        /// <summary>
        /// Table 4 of the data sheet: sync and blank delay in character times for the R3 skew code.
        /// </summary>
        private static readonly byte[] s_syncAndBlankDelayBySkew = { 0, 2, 1, 2 };

        /// <summary>
        /// Table 4 of the data sheet: cursor delay in character times for the R3 skew code.
        /// </summary>
        private static readonly byte[] s_cursorDelayBySkew = { 0, 1, 0, 2 };

        /// <summary>
        /// Frames per cursor blink phase: a 2 Hz blink at 50 Hz.
        /// </summary>
        private const int FramesPerBlinkPhase = 25;

        private readonly byte[] _reg = new byte[9];
        private readonly uint _startPort;
        private readonly double _characterClockHz;
        private byte _firstDisplayedRow;
        private bool _timingChainHeld;
        private bool _vsyncLevel;
        private int _blinkFrames;
        private bool _cursorBlinkOn = true;

        /// <summary>
        /// Raised twice per frame from <see cref="Tick"/>: VSYNC rising edge, then falling edge.
        /// </summary>
        public event Tms9927SyncSignal? OnVSync;

        /// <summary>
        /// Creates the chip on a 16-port window.
        /// </summary>
        /// <param name="startPort">
        /// Bus port of register 0; the chip decodes A0-A3 from there.
        /// </param>
        /// <param name="characterClockHz">
        /// The character clock (dot clock divided by dots per character), used only to compute
        /// <see cref="FrameRateHz"/>. The TDV-2215 feeds 20.2608 MHz / 9 = 2 251 200 Hz.
        /// </param>
        /// <param name="name">
        /// Diagnostic name for logging and the chip browser.
        /// </param>
        public Tms9927(uint startPort, double characterClockHz = 2_251_200.0, string name = "TMS9927 VTC")
        {
            _startPort = startPort;
            _characterClockHz = characterClockHz;
            Name = name;
            Reset();
        }

        /// <summary>
        /// Characters per line including retrace, R0 + 1.
        /// </summary>
        public int HorizontalCharacterCount => _reg[0] + 1;

        /// <summary>
        /// True when R1 bit 7 selects interlaced operation.
        /// </summary>
        public bool Interlaced => (_reg[1] & 0x80) != 0;

        /// <summary>
        /// HSYNC width in character times, R1 bits 3-6 plus 1.
        /// </summary>
        public int HsyncWidth => ((_reg[1] >> 3) & 0x0F) + 1;

        /// <summary>
        /// HSYNC delay in character times, R1 bits 0-2 plus 1.
        /// </summary>
        public int HsyncDelay => (_reg[1] & 0x07) + 1;

        /// <summary>
        /// Scan lines per data row, R2 bits 3-6 plus 1.
        /// </summary>
        public int ScansPerDataRow => ((_reg[2] >> 3) & 0x0F) + 1;

        /// <summary>
        /// Displayed characters per data row, from the R2 bits 0-2 code.
        /// </summary>
        public int CharactersPerDataRow => s_charsPerRowByCode[_reg[2] & 0x07];

        /// <summary>
        /// Sync and blank delay in character times for the R3 skew code.
        /// </summary>
        public int SyncAndBlankDelay => s_syncAndBlankDelayBySkew[(_reg[3] >> 6) & 0x03];

        /// <summary>
        /// Cursor delay in character times for the R3 skew code.
        /// </summary>
        public int CursorDelay => s_cursorDelayBySkew[(_reg[3] >> 6) & 0x03];

        /// <summary>
        /// Data rows per frame, R3 bits 0-5 plus 1.
        /// </summary>
        public int DataRowsPerFrame => (_reg[3] & 0x3F) + 1;

        /// <summary>
        /// Scan lines per frame: 2 x R4 + 256, or 2 x R4 + 513 when interlaced.
        /// </summary>
        public int ScanLinesPerFrame => (_reg[4] * 2) + (Interlaced ? 513 : 256);

        /// <summary>
        /// Scan lines from the start of VSYNC to the first displayed row, R5.
        /// </summary>
        public int VerticalDataStart => _reg[5];

        /// <summary>
        /// Last displayed data row, R6 bits 0-5.
        /// </summary>
        public int LastDisplayedDataRow => _reg[6] & 0x3F;

        /// <summary>
        /// Cursor character (column) address, R7.
        /// </summary>
        public int CursorCharacterAddress => _reg[7];

        /// <summary>
        /// Cursor row address, R8 bits 0-5.
        /// </summary>
        public int CursorRowAddress => _reg[8] & 0x3F;

        /// <summary>
        /// Data row shown at the top of the screen. Reset to 0 by the register loads and advanced by
        /// the up-scroll command, modulo <see cref="DataRowsPerFrame"/>.
        /// </summary>
        public int FirstDisplayedRow => _firstDisplayedRow;

        /// <summary>
        /// True between a Reset / self-load command and the Start Timing Chain command.
        /// </summary>
        public bool TimingChainHeld => _timingChainHeld;

        /// <summary>
        /// Current VSYNC output level.
        /// </summary>
        public bool VSyncLevel => _vsyncLevel;

        /// <summary>
        /// Cursor blink phase: true while the cursor is in its visible half.
        /// </summary>
        public bool CursorBlinkOn => _cursorBlinkOn;

        /// <summary>
        /// True when the registers describe a display: displayed rows and columns fit in the frame
        /// and no dimension is zero.
        /// </summary>
        public bool IsConfigurationValid
        {
            get
            {
                int visibleScans = DataRowsPerFrame * ScansPerDataRow;
                return CharactersPerDataRow <= HorizontalCharacterCount
                    && visibleScans <= ScanLinesPerFrame
                    && visibleScans > 1;
            }
        }

        /// <summary>
        /// Frame rate the registers imply for the character clock given at construction:
        /// character clock / (characters per line x scan lines per frame). Zero until the
        /// configuration is valid.
        /// </summary>
        public double FrameRateHz
        {
            get
            {
                if (!IsConfigurationValid || _characterClockHz <= 0)
                {
                    return 0;
                }
                return _characterClockHz / (HorizontalCharacterCount * (double)ScanLinesPerFrame);
            }
        }

        /// <summary>
        /// First bus port of the chip's window.
        /// </summary>
        public uint StartPort => _startPort;

        /// <summary>
        /// Last bus port of the chip's window.
        /// </summary>
        public uint EndPort => _startPort + 15;

        /// <summary>
        /// One frame: VSYNC rising then falling edge, and the cursor blink counter.
        /// </summary>
        public override void Tick()
        {
            if (!IsEnabled || _timingChainHeld)
            {
                return;
            }

            _vsyncLevel = true;
            OnVSync?.Invoke(true);
            _vsyncLevel = false;
            OnVSync?.Invoke(false);

            _blinkFrames++;
            if (_blinkFrames >= FramesPerBlinkPhase)
            {
                _blinkFrames = 0;
                _cursorBlinkOn = !_cursorBlinkOn;
            }
        }

        /// <summary>
        /// Power-on state: every register 0, the timing chain running, the cursor blink in its visible phase.
        /// </summary>
        public override void Reset()
        {
            for (int i = 0; i < _reg.Length; i++)
            {
                _reg[i] = 0;
            }
            _firstDisplayedRow = 0;
            _timingChainHeld = false;
            _vsyncLevel = false;
            _blinkFrames = 0;
            _cursorBlinkOn = true;
        }

        /// <summary>
        /// True when <paramref name="port"/> lies inside the chip's window.
        /// </summary>
        /// <param name="port">
        /// Bus port.
        /// </param>
        /// <returns>
        /// True for a port the chip answers.
        /// </returns>
        public bool IsMappedPort(uint port)
        {
            return port >= _startPort && port <= EndPort;
        }

        /// <summary>
        /// Debug-safe peek: offsets 0-6 show the value last loaded into that write-only register (the
        /// chip itself answers nothing there), the other offsets read as <see cref="ReadPort"/>.
        /// </summary>
        /// <remarks>
        /// For chip.read: the registers decide the picture (rows, scans, characters), and a read of the
        /// real chip cannot show them. No side effect.
        /// </remarks>
        /// <param name="port">
        /// Bus port inside the window.
        /// </param>
        /// <returns>
        /// The loaded register value at offsets 0-6, else what <see cref="ReadPort"/> returns.
        /// </returns>
        public override byte PeekPort(uint port)
        {
            uint offset = port - _startPort;
            if (offset <= 6)
            {
                return _reg[offset];
            }

            return ReadPort(port);
        }

        /// <summary>
        /// Reads have no side effects on this chip, so the debug-safe peek is the same read.
        /// Only the two cursor addresses read back; every other offset returns 0xFF.
        /// </summary>
        /// <param name="port">
        /// Bus port inside the window.
        /// </param>
        /// <returns>
        /// The cursor character address at offset 8, the cursor row address at offset 9, else 0xFF.
        /// </returns>
        public byte ReadPort(uint port)
        {
            switch ((Tms9927Register)(port - _startPort))
            {
                case Tms9927Register.ReadCursorCharacterAddress:
                    return _reg[7];
                case Tms9927Register.ReadCursorRowAddress:
                    return _reg[8];
                default:
                    return 0xFF;
            }
        }

        /// <summary>
        /// A CPU write into the window: loads a register or executes a command strobe, see the register enum.
        /// </summary>
        /// <param name="port">
        /// Bus port inside the window.
        /// </param>
        /// <param name="value">
        /// The data byte; ignored by the command strobes.
        /// </param>
        public void WritePort(uint port, byte value)
        {
            Tms9927Register r = (Tms9927Register)(port - _startPort);
            switch (r)
            {
                case Tms9927Register.HorizontalCharacterCount:
                case Tms9927Register.InterlaceAndHorizontalSync:
                case Tms9927Register.ScansAndCharactersPerRow:
                case Tms9927Register.SkewAndDataRowsPerFrame:
                case Tms9927Register.ScanLinesPerFrame:
                case Tms9927Register.VerticalDataStart:
                case Tms9927Register.LastDisplayedDataRow:
                    _reg[(int)r] = value;
                    // A register load restarts the page at data row 0 (legacy behaviour, MAME:
                    // m_start_datarow = (LAST_DISP_DATA_ROW + 1) % DATA_ROWS_PER_FRAME).
                    _firstDisplayedRow = (byte)((LastDisplayedDataRow + 1) % DataRowsPerFrame);
                    break;

                case Tms9927Register.ProcessorSelfLoad:
                case Tms9927Register.NonProcessorSelfLoad:
                    // A real part copies R0-R6 from an external PROM here. No board seen so far
                    // uses it (the TDV-2215 loads the registers itself), so only the reset state
                    // of the timing chain is latched.
                    _timingChainHeld = true;
                    break;

                case Tms9927Register.ResetTimingChain:
                    _timingChainHeld = true;
                    break;

                case Tms9927Register.StartTimingChain:
                    _timingChainHeld = false;
                    break;

                case Tms9927Register.UpScroll:
                    _firstDisplayedRow = (byte)((_firstDisplayedRow + 1) % DataRowsPerFrame);
                    break;

                case Tms9927Register.LoadCursorCharacterAddress:
                    _reg[7] = value;
                    break;

                case Tms9927Register.LoadCursorRowAddress:
                    _reg[8] = value;
                    break;

                default:
                    break;
            }
        }
    }
}
