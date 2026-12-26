//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Abstractions.Chips;
using RetroCore.Chips.Base;

namespace RetroCore.Chips.Sun
{
    /// <summary>
    /// The Crystal CS4215 16-bit multimedia audio codec on a DBRI's concentration highway: its
    /// control mode, in which the host loads the control registers through time slots 1 to 8,
    /// and the clocking and settings of its data mode.
    /// </summary>
    /// <remarks>
    /// <para><b>Source</b></para>
    /// Crystal Semiconductor, "CS4215 16-Bit Multimedia Audio Codec", DS76F2, September 1993, for
    /// revision E parts. Page numbers below are from there.
    /// <para><b>Serial port</b></para>
    /// TSIN is the frame sync, so the codec's time slot 1 starts at the first bit time of the
    /// frame (page 15, Figure 9). Every time slot is 8 bits, most significant bit first
    /// (page 21). In control mode the codec takes SCLK and FSYNC from outside (page 15): here the
    /// DBRI is the CHI master and calls <see cref="ExchangeFrame"/> once per frame.
    /// <para><b>Control mode (D/C low, pages 15 to 20)</b></para>
    /// The data received in time slot k is stored in control register k, and register k is
    /// transmitted in time slot k. Both happen in the same bit times, so the byte sent in a frame
    /// is the register before that frame's write. Registers 1 to 4 take writes; register 5 (the
    /// parallel port) is read only in control mode (page 16), 6 and 8 are reserved and 7 is the
    /// version. A frame received with CLB set makes the codec ignore the bus: it sends one more
    /// frame and then holds SDOUT at high impedance (Figure 11, note 2, page 17), until D/C goes
    /// high or RESET goes low.
    /// <para><b>Read-back values</b></para>
    /// Status register bits 7 to 5 read 0, 0, 1: the register diagram prints them as fixed values
    /// (page 18). Reserved bits "could be read back as 0 or 1" (page 15); here they read 0, an
    /// ASSUMPTION. The parallel port register reads the PIO pin levels; the pins are open drain
    /// with pull-ups (page 11), and nothing on the board is taken to pull them low, so they read
    /// what was written, an ASSUMPTION. The version register reads 2, revision E (page 20).
    /// <para><b>Pins</b></para>
    /// RESET low sets every control register to its reset value (page 22) and the codec is silent.
    /// PDN high powers it down; it is then silent too, and its registers keep their values (an
    /// ASSUMPTION: the data sheet available here does not say what power down does to them).
    /// <para><b>Data mode (D/C high, pages 12 to 13 and 21 to 24)</b></para>
    /// With XCLK set in control register 3 the codec is the master: it drives SCLK and FSYNC
    /// (<see cref="TryGetClock"/>), with 64, 128 or 256 bit times per frame from BSEL and the
    /// frame rate from the clock source (MCK: XTAL1 24.576 MHz or XTAL2 16.9344 MHz) and DFR, the
    /// table on page 18. The output and input settings in time slots 5 to 8 are stored as they
    /// arrive. The audio samples in time slots 1 to 4 are taken in and dropped: there is no
    /// sound output yet (see below).
    /// <para><b>Not modelled, each failing loudly</b></para>
    /// Not modelled:
    ///  - the conversions: audio data received is not played and nothing is recorded; with XEN
    ///    set in control register 3 (the serial data output on) a data mode frame throws, since
    ///    the A/D samples, the settings read-back and the offset calibration (ADI) are not built.
    ///  - CLKIN or SCLK as the clock source, and the frame rates the table marks NA: asking for the
    ///    clock throws.
    ///  - a settings time slot 5 to 8 that the DBRI leaves undriven in part: the frame throws.
    ///  - a control time slot 1 to 4 that the DBRI leaves undriven in part: the level the codec
    ///    would latch is not known here, so the frame throws.
    ///  - more than one codec on the bus (TSOUT), and the 50 ms settling time after power up.
    /// </remarks>
    [Chip(0,
        Name = "CS4215",
        Description = "16-bit multimedia audio codec: control mode registers on the DBRI concentration highway",
        Manufacturer = "Crystal Semiconductor",
        PartNumber = "CS4215")]
    public sealed class Cs4215Codec : ChipBase, ISunChiDevice
    {
        private readonly byte[] _control = new byte[8];

        // Data registers 5 to 8 (the output and input settings), indexed 0 to 3.
        private readonly byte[] _settings = new byte[4];
        private bool _dataMode;
        private bool _resetLow;
        private bool _powerDown;

        // 0 while the codec listens; 1 after a frame received with CLB set (it sends one more
        // frame); 2 once that frame has gone out (SDOUT stays at high impedance).
        private int _latch;

        /// <summary>
        /// Control register 1, the status register: CLB, the control latch bit (page 18).
        /// </summary>
        public const byte StatusClb = 1 << 2;

        /// <summary>
        /// The version register value of a revision E part (page 20).
        /// </summary>
        public const byte VersionE = 0x02;

        // Status register bits 7 to 5 read 0, 0, 1 (page 18); MLB, OLB and CLB are bits 4 to 2.
        private const byte StatusFixed = 0x20;
        private const byte StatusWritable = 0x1C;

        // The reset values (pages 18 to 20), reserved bits taken as 0.
        private static readonly byte[] s_resetValues = { 0x24, 0x01, 0x09, 0x00, 0xC0, 0x00, VersionE, 0x00 };

        // The reset values of data registers 5 to 8 (pages 22, 23).
        private static readonly byte[] s_settingsResetValues = { 0x3F, 0xBF, 0xC0, 0xF0 };

        // Frame rates in Hz for DFR 0 to 7 (page 18); 0 where the table says NA.
        private static readonly double[] s_xtal1Rates = { 8000.0, 16000.0, 27428.57, 32000.0, 0.0, 0.0, 48000.0, 9600.0 };
        private static readonly double[] s_xtal2Rates = { 5512.5, 11025.0, 18900.0, 22050.0, 37800.0, 44100.0, 33075.0, 6615.0 };

        // Control register 3 (page 19): XEN bit 0, XCLK bit 1, BSEL bits 3 and 2, MCK bits 6 to 4.
        private const byte SerialXen = 1 << 0;
        private const byte SerialXclk = 1 << 1;

        /// <summary>
        /// Builds the codec with its control registers at their reset values.
        /// </summary>
        /// <param name="name">
        /// The chip's name.
        /// </param>
        public Cs4215Codec(string name = "CS4215")
        {
            Name = name;
            Reset();
        }

        /// <summary>
        /// True while D/C is high (data mode); false in control mode.
        /// </summary>
        public bool DataMode => _dataMode;

        /// <summary>
        /// True once a frame with CLB set has been received and the codec ignores the bus.
        /// </summary>
        public bool Latched => _latch != 0;

        /// <summary>
        /// How many frames the codec took part in.
        /// </summary>
        public long Frames { get; private set; }

        /// <summary>
        /// Data register 5 to 8 (the output and input settings) as last received.
        /// </summary>
        /// <param name="register">
        /// The register number, 5 to 8.
        /// </param>
        /// <returns>
        /// The register value.
        /// </returns>
        public byte GetSettingsRegister(int register) => _settings[register - 5];

        /// <summary>
        /// Power-on reset: every control register at its reset value, control mode.
        /// </summary>
        public override void Reset()
        {
            s_resetValues.CopyTo(_control, 0);
            s_settingsResetValues.CopyTo(_settings, 0);
            _latch = 0;
        }

        /// <summary>
        /// The level of the codec's D/C, RESET and PDN pins.
        /// </summary>
        /// <param name="dataMode">
        /// D/C high: data mode; low: control mode.
        /// </param>
        /// <param name="resetLow">
        /// RESET driven low.
        /// </param>
        /// <param name="powerDown">
        /// PDN high: powered down.
        /// </param>
        public void SetPins(bool dataMode, bool resetLow, bool powerDown)
        {
            if (dataMode != _dataMode)
            {
                // Leaving control mode or entering it again ends the latch (Figure 11, page 17).
                _latch = 0;
            }
            _dataMode = dataMode;
            _resetLow = resetLow;
            _powerDown = powerDown;
            if (resetLow)
            {
                Reset();
            }
        }

        /// <summary>
        /// The value of control register 1 to 8 as the codec would send it.
        /// </summary>
        /// <param name="register">
        /// The register number, 1 to 8.
        /// </param>
        /// <returns>
        /// The register value with its fixed bits.
        /// </returns>
        public byte GetControlRegister(int register) => ReadBack(register - 1);

        /// <inheritdoc/>
        public void ExchangeFrame(int bitsPerFrame, ReadOnlySpan<byte> chidx, Span<byte> chidr)
        {
            if (_resetLow || _powerDown)
            {
                return;
            }
            if (_dataMode)
            {
                DataModeFrame(bitsPerFrame, chidx);
                return;
            }
            if (bitsPerFrame < 64)
            {
                throw new NotSupportedException(
                    $"{Name}: a CHI frame of {bitsPerFrame} bit times; the codec needs 64 for its 8 time slots (page 15).");
            }
            Frames++;
            if (_latch == 2)
            {
                return;
            }

            // Send every register in its time slot, most significant bit first.
            for (int slot = 0; slot < 8; slot++)
            {
                byte value = ReadBack(slot);
                for (int bit = 0; bit < 8; bit++)
                {
                    chidr[(slot * 8) + bit] = (byte)((value >> (7 - bit)) & 1);
                }
            }
            if (_latch == 1)
            {
                _latch = 2;
                return;
            }

            // Take in time slots 1 to 4; 5 to 8 are read only in control mode.
            for (int slot = 0; slot < 4; slot++)
            {
                int value = 0;
                for (int bit = 0; bit < 8; bit++)
                {
                    byte level = chidx[(slot * 8) + bit];
                    if (level == ISunChiDevice.Undriven)
                    {
                        throw new NotSupportedException(
                            $"{Name}: control time slot {slot + 1} bit {7 - bit} undriven on SDIN; the level the codec would latch is not known here.");
                    }
                    value = (value << 1) | level;
                }
                _control[slot] = (byte)value;
            }
            if ((_control[0] & StatusClb) != 0)
            {
                _latch = 1;
            }
        }

        /// <inheritdoc/>
        public bool TryGetClock(out int bitsPerFrame, out double frameRateHz)
        {
            bitsPerFrame = 0;
            frameRateHz = 0;
            byte serial = _control[2];
            if (!_dataMode || _resetLow || _powerDown || (serial & SerialXclk) == 0)
            {
                // Control mode and slave mode take SCLK and FSYNC from outside (pages 15, 19).
                return false;
            }
            int bsel = (serial >> 2) & 3;
            if (bsel == 3)
            {
                throw new NotSupportedException($"{Name}: BSEL 3 is reserved (page 19).");
            }
            int mck = (serial >> 4) & 7;
            int dfr = (_control[1] >> 3) & 7;
            double rate = mck switch
            {
                1 => s_xtal1Rates[dfr],
                2 => s_xtal2Rates[dfr],
                _ => throw new NotSupportedException(
                    $"{Name}: master mode with MCK {mck}; only the crystals XTAL1 and XTAL2 are modelled as the clock source (page 19)."),
            };
            if (rate == 0.0)
            {
                throw new NotSupportedException($"{Name}: DFR {dfr} with MCK {mck} is marked NA (page 18).");
            }
            bitsPerFrame = 64 << bsel;
            frameRateHz = rate;
            return true;
        }

        // One frame in data mode: the settings in time slots 5 to 8 are stored, the audio in time
        // slots 1 to 4 is dropped (no sound output is modelled).
        private void DataModeFrame(int bitsPerFrame, ReadOnlySpan<byte> chidx)
        {
            if ((_control[2] & SerialXen) != 0)
            {
                throw new NotSupportedException(
                    $"{Name}: a data mode frame with XEN set (serial data output on); the A/D samples, settings read-back and calibration are not modelled.");
            }
            if (bitsPerFrame < 64)
            {
                throw new NotSupportedException(
                    $"{Name}: a CHI frame of {bitsPerFrame} bit times; the codec needs 64 for its 8 time slots (page 21).");
            }
            Frames++;
            for (int slot = 4; slot < 8; slot++)
            {
                int value = 0;
                for (int bit = 0; bit < 8; bit++)
                {
                    byte level = chidx[(slot * 8) + bit];
                    if (level == ISunChiDevice.Undriven)
                    {
                        throw new NotSupportedException(
                            $"{Name}: data time slot {slot + 1} bit {7 - bit} undriven on SDIN; the level the codec would latch is not known here.");
                    }
                    value = (value << 1) | level;
                }
                _settings[slot - 4] = (byte)value;
            }
        }

        // A register as sent: the fixed status bits, reserved bits as 0.
        private byte ReadBack(int index)
        {
            byte value = _control[index];
            switch (index)
            {
                case 0:
                    return (byte)(StatusFixed | (value & StatusWritable));
                case 1:
                    // Bit 6 is reserved.
                    return (byte)(value & 0xBF);
                case 4:
                    // PIO1 and PIO0 in bits 7 and 6; the rest reserved.
                    return (byte)(value & 0xC0);
                case 6:
                    return VersionE;
                case 5:
                case 7:
                    return 0;
                default:
                    return value;
            }
        }
    }
}
