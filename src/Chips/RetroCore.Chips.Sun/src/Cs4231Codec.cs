//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
using System;

using RetroCore.Abstractions.Chips;
using RetroCore.Chips.Base;
using RetroCore.Common;

namespace RetroCore.Chips.Sun
{
    /// <summary>
    /// The emulated time in nanoseconds, for a chip whose state runs in real time.
    /// </summary>
    /// <returns>
    /// Nanoseconds since power-on; it never goes backwards.
    /// </returns>
    public delegate long Cs4231Time();

    /// <summary>
    /// The Crystal CS4231A audio codec: its registers and its calibration. No sound yet.
    /// </summary>
    /// <remarks>
    /// <para><b>Source</b></para>
    /// Crystal Semiconductor, "CS4231A Parallel Interface, Multimedia Audio Codec", DS139PP2,
    /// September 1994. Page numbers below are from there.
    /// <para><b>Built</b></para>
    ///  - The index register R0, the data register R1 and the 32 indirect registers with their reset
    ///    values, the bits that MCE, PMCE and CMCE guard, and MODE 1 / MODE 2 (pages 28 to 42).
    ///    Reserved bits "may be 0 or 1 when read" (page 31); here they read 0.
    ///  - Power-down: every read gives 0x80 and writes are ignored, from PDWN low until the full
    ///    calibration after its rising edge has ended (pages 19 and 20).
    ///  - The calibration that starts when MCE goes from 1 to 0, ACI in I11 set for as long as the
    ///    mode in I9 takes (pages 20 and 34).
    /// <para><b>Assumptions</b></para>
    ///  - The crystals are the "typical" 24.576 and 16.9344 MHz of page 33; the board's are not
    ///    known.
    ///  - The calibration after a power-down runs at the sample rate of the reset value of I8, 8 kHz.
    ///  - After a change of sample rate the chip answers 0x80 "until the newly selected crystal is
    ///    operational" (page 21); how long is not given, and here it answers at once.
    /// <para><b>Not built</b></para>
    ///  - Playback, capture, the FIFOs and the data register R3: no sample moves. PEN and CEN are
    ///    kept, and setting one is written to the log.
    ///  - The timer (TE in I16) and so every interrupt of the chip; TE is written to the log too.
    /// </remarks>
    [Chip(0,
        Name = "CS4231A",
        Description = "Crystal CS4231A audio codec: registers and calibration, no sound yet.",
        Manufacturer = "Crystal Semiconductor",
        PartNumber = "CS4231A",
        Year = 1994)]
    [ChipIndirectRegisterMap(typeof(Cs4231Register))]
    public sealed class Cs4231Codec : ChipBase, IIndirectRegisterFile
    {
        private readonly Cs4231Time _time;
        private readonly byte[] _registers = new byte[IndirectRegisters];
        private byte _index;
        private bool _powerDown;
        // When the initialisation and the calibration end, in emulated nanoseconds.
        private long _readyAt;
        private long _calibratedAt;
        // CAL1,0 of the last calibration: No Calibration takes 40 periods after another mode.
        private int _lastCalibration;

        private const int IndirectRegisters = 32;

        /// <summary>What every register reads while the chip cannot answer (INIT alone, page 29).</summary>
        public const byte NotReady = 0x80;

        // R0 (page 29).
        private const byte ModeChangeEnable = 0x40;
        private const byte IndexStored = 0x7F;
        private const byte IndexMask = 0x1F;
        private const byte IndexMode1Mask = 0x0F;

        // R2 with no sample moving. The sheet gives no reset value; DERIVED from its bits (pages 29
        // and 30) for the reset format, 8-bit mono: PRDY 1 (ready for data), CRDY 0, SER 0, INT 0,
        // and the four byte and channel bits 1 ("Mono", "any 8-bit mode").
        private const byte StatusIdle = 0xCE;

        private const int FormatRegister = 8;
        private const int InterfaceRegister = 9;
        private const int ErrorRegister = 11;
        private const int ModeRegister = 12;
        private const int FeatureRegister1 = 16;
        private const int CaptureFormatRegister = 28;

        private const byte FormatRateBits = 0x0F;
        private const byte FormatMode2Bit = 0x80;       // FMT1, forced to 0 in MODE 1 (page 33)
        private const byte InterfaceAnytimeBits = 0x03; // PEN and CEN (page 34)
        private const int CalibrationShift = 3;
        private const byte ErrorCalibrating = 0x20;     // ACI (page 35)
        private const byte Mode2 = 0x40;
        private const byte FeatureSerialBits = 0x0E;    // SF1, SF0, SPE
        private const byte FeaturePlaybackChange = 0x10;
        private const byte FeatureCaptureChange = 0x20;
        private const byte FeatureTimer = 0x40;

        private const int FullCalibration = 3;
        private const int PeriodsAfterModeChange = 40;

        // The bits of each indirect register that a write can change (pages 31 to 42).
        private static readonly byte[] s_writable =
        {
            0xEF, 0xEF, 0x9F, 0x9F, 0x9F, 0x9F, 0xBF, 0xBF,
            0xFF, 0xDF, 0xCA, 0x00, 0x40, 0xFD, 0xFF, 0xFF,
            0xFF, 0xF7, 0x9F, 0x9F, 0xFF, 0xFF, 0x00, 0x01,
            0x00, 0x00, 0xEF, 0x00, 0xF0, 0x00, 0xFF, 0xFF,
        };

        // The reset values (pages 31 to 42), reserved bits 0.
        private static readonly byte[] s_resetValues =
        {
            0x00, 0x00, 0x88, 0x88, 0x88, 0x88, 0x80, 0x80,
            0x00, 0x08, 0x00, 0x00, 0x8A, 0x00, 0x00, 0x00,
            0x00, 0x00, 0x88, 0x88, 0x00, 0x00, 0x00, 0x00,
            0x00, 0xA0, 0xA0, 0x00, 0x00, 0x00, 0x00, 0x00,
        };

        // Sample periods of the calibration modes CAL1,0 (page 34).
        private static readonly int[] s_calibrationPeriods = { 0, 136, 40, 168 };

        // The divide of CFS2-CFS0 (page 33).
        private static readonly int[] s_clockDivides = { 3072, 1536, 896, 768, 448, 384, 512, 2560 };

        private const double Crystal1Hz = 24_576_000.0;
        private const double Crystal2Hz = 16_934_400.0;

        /// <summary>
        /// Builds the codec, as it is after power-on.
        /// </summary>
        /// <param name="name">
        /// The chip's name.
        /// </param>
        /// <param name="time">
        /// The emulated time.
        /// </param>
        public Cs4231Codec(string name, Cs4231Time time)
        {
            Name = name;
            _time = time ?? throw new ArgumentNullException(nameof(time));
            Reset();
        }

        /// <summary>
        /// The sample rate I8 selects, in hertz.
        /// </summary>
        public double SampleRateHz
        {
            get
            {
                byte format = _registers[FormatRegister];
                return ((format & 1) != 0 ? Crystal2Hz : Crystal1Hz) / s_clockDivides[(format >> 1) & 7];
            }
        }

        /// <summary>
        /// The power-on reset (page 19): the registers take their reset values and a full
        /// calibration runs.
        /// </summary>
        public override void Reset()
        {
            Array.Copy(s_resetValues, _registers, IndirectRegisters);
            // R0 after reset: MCE set (page 29).
            _index = ModeChangeEnable;
            _powerDown = false;
            _lastCalibration = FullCalibration;
            _readyAt = _time() + PeriodsToNanoseconds(s_calibrationPeriods[FullCalibration]);
            _calibratedAt = _readyAt;
        }

        /// <summary>
        /// Drives the PDWN pin.
        /// </summary>
        /// <param name="down">
        /// True holds the chip in power-down; going back to false starts it as after power-on.
        /// </param>
        public void SetPowerDown(bool down)
        {
            if (down)
            {
                _powerDown = true;
            }
            else if (_powerDown)
            {
                Reset();
            }
        }

        /// <summary>
        /// A host read of one of the four direct registers. A read changes nothing here: the only
        /// bits a read of R2 clears are PUR and COR, which nothing sets yet.
        /// </summary>
        /// <param name="register">
        /// R0 to R3, address pins A1 and A0.
        /// </param>
        /// <returns>
        /// The register, or 0x80 while the chip cannot answer.
        /// </returns>
        public byte Read(int register)
        {
            if (!Ready())
            {
                return NotReady;
            }
            switch (register & 3)
            {
                case 0:
                    return _index;
                case 1:
                    return ReadIndirect();
                case 2:
                    return StatusIdle;
                default:
                    // The capture data register: nothing is ever captured.
                    return 0;
            }
        }

        /// <summary>
        /// A host write to one of the four direct registers; ignored while the chip cannot answer.
        /// </summary>
        /// <param name="register">
        /// R0 to R3, address pins A1 and A0.
        /// </param>
        /// <param name="value">
        /// The byte written.
        /// </param>
        public void Write(int register, byte value)
        {
            if (!Ready())
            {
                return;
            }
            switch (register & 3)
            {
                case 0:
                    WriteIndex(value);
                    break;
                case 1:
                    WriteIndirect(value);
                    break;
                default:
                    // R2 clears the interrupt bits, which nothing sets; R3 is the playback data,
                    // which goes nowhere (see the class remarks).
                    break;
            }
        }

        private bool Ready() => !_powerDown && _time() >= _readyAt;

        private bool InMode2 => (_registers[ModeRegister] & Mode2) != 0;

        // "In MODE1, IA4 is forced to 0" (page 38).
        private int SelectedRegister => _index & (InMode2 ? IndexMask : IndexMode1Mask);

        /// <summary>
        /// Reads an inner register for a debugger, by its own number.
        /// </summary>
        /// <param name="register">
        /// The number, 0 to 31. All of them are shown, in both modes of the chip.
        /// </param>
        /// <returns>
        /// The value of the register, also while the chip itself answers "not ready". 0 for a number that does not exist.
        /// </returns>
        public byte PeekInner(int register) => (uint)register < IndirectRegisters ? ReadInner(register) : (byte)0;

        /// <inheritdoc/>
        public byte PeekIndirectRegister(int channel, int registerIndex) => channel == 0 ? PeekInner(registerIndex) : (byte)0;

        private byte ReadIndirect() => ReadInner(SelectedRegister);

        private byte ReadInner(int selected)
        {
            if (selected == ErrorRegister)
            {
                return _time() < _calibratedAt ? ErrorCalibrating : (byte)0;
            }
            return _registers[selected];
        }

        private void WriteIndex(byte value)
        {
            bool leavesModeChange = (_index & ModeChangeEnable) != 0 && (value & ModeChangeEnable) == 0;
            // IA4 is reserved in MODE 1 and reads 0 (page 29).
            _index = (byte)(value & (InMode2 ? IndexStored : IndexStored & ~0x10));
            if (leavesModeChange)
            {
                int mode = (_registers[InterfaceRegister] >> CalibrationShift) & 3;
                int periods = mode == 0 && _lastCalibration != 0 ? PeriodsAfterModeChange : s_calibrationPeriods[mode];
                _lastCalibration = mode;
                _calibratedAt = _time() + PeriodsToNanoseconds(periods);
            }
        }

        private void WriteIndirect(byte value)
        {
            int selected = SelectedRegister;
            int mask = s_writable[selected];
            bool modeChange = (_index & ModeChangeEnable) != 0;
            byte feature = _registers[FeatureRegister1];
            // The bits guarded by MCE, PMCE and CMCE: the notes under Table 3 (page 38).
            switch (selected)
            {
                case FormatRegister:
                    if (!modeChange)
                    {
                        mask &= (feature & FeaturePlaybackChange) != 0 ? ~FormatRateBits : 0;
                    }
                    if (!InMode2)
                    {
                        value &= unchecked((byte)~FormatMode2Bit);
                    }
                    break;
                case InterfaceRegister:
                    if (!modeChange)
                    {
                        mask &= InterfaceAnytimeBits;
                    }
                    break;
                case FeatureRegister1:
                    if (!modeChange)
                    {
                        mask &= ~FeatureSerialBits;
                    }
                    break;
                case CaptureFormatRegister:
                    if (!modeChange && (feature & FeatureCaptureChange) == 0)
                    {
                        mask = 0;
                    }
                    break;
            }
            byte before = _registers[selected];
            byte after = (byte)((before & ~mask) | (value & mask));
            _registers[selected] = after;
            ReportNotBuilt(selected, (byte)(after & ~before));
        }

        private void ReportNotBuilt(int selected, byte switchedOn)
        {
            if (selected == InterfaceRegister && (switchedOn & InterfaceAnytimeBits) != 0)
            {
                Logger.Log($"{Name}: playback or capture is switched on, which is not built yet: no sound.", Logger.LogLevel.Warning);
            }
            else if (selected == FeatureRegister1 && (switchedOn & FeatureTimer) != 0)
            {
                Logger.Log($"{Name}: the timer is switched on, which is not built yet: it will not interrupt.", Logger.LogLevel.Warning);
            }
        }

        private long PeriodsToNanoseconds(int periods) => (long)(periods * 1e9 / SampleRateHz);
    }
}
