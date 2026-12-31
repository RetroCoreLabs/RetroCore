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
    /// The Crystal CS4215 16-bit multimedia audio codec on a DBRI's concentration highway: its
    /// control mode, in which the host loads the control registers through time slots 1 to 8, and its
    /// data mode, in which it plays and records.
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
    /// table on page 18. In every frame time slots 1 to 4 bring the samples for the D/A converters and
    /// 5 to 8 the output and input settings. With XEN clear ("enable the serial data output", page 19)
    /// the codec sends the samples of its A/D converters in the same slots, and the settings as they
    /// were before the frame. The SunOS 4.1.4 driver needs those: before it goes to control mode it
    /// mutes the outputs and waits until time slots 5 and 6 come back with HE, LE and SE clear
    /// (_dbri_fxdt_intr in its kernel); without them it says "Unable to communicate with speakerbox".
    /// <para><b>Calibration (page 11)</b></para>
    /// For 194 frames after D/C goes high ADI (time slot 6, bit 7) is set, the samples sent are zero and
    /// of the settings received only IS is taken. The outputs are silent here meanwhile, an ASSUMPTION.
    /// <para><b>Sound</b></para>
    /// The samples go through a low-pass to the rate of the host's mixer. OVR, the gains, the
    /// attenuators, the mutes and the monitor path work as pages 9, 10, 22 and 23 say; a change takes
    /// effect at once, not at the next zero crossing.
    /// <para><b>A time slot nobody drives</b></para>
    /// The SunOS 4.1.4 driver starts the frames (the DBRI's CHI command) 6.2 us before it turns the
    /// DBRI's transmitter on (CDM with XEN), at every start of the system (measured on the LX,
    /// 2026-12-29). About one start in twenty has a frame in between, with nothing on SDIN: "DBRI does
    /// not drive CHIDX or CHIDR when XEN is 0" (T5900FC data sheet, page 37). What level SDIN has then
    /// is in no document available here. ASSUMPTION: the codec keeps the register that time slot would
    /// have loaded, and an undriven status slot does not set CLB. With that the driver finds the codec
    /// wherever the frame falls; read as ones, the frame would set CLB and the codec would ignore the
    /// registers that follow (test TheSunOsDriver_FindsTheCodec_WhereverTheFrameTickFalls).
    /// <see cref="UndrivenSlots"/> counts them and the first one is written to the log.
    /// <para><b>Not modelled, each failing loudly</b></para>
    /// Not modelled:
    ///  - CLKIN or SCLK as the clock source of a codec that is the master: asking for the clock throws.
    ///  - the loopback tests (ENL, page 20): asking for one is written to the log.
    ///  - the high-pass filter (HPF): the converters here have no offset to take out.
    ///  - more than one codec on the bus (TSOUT), and the 50 ms settling time after power up.
    /// </remarks>
    [Chip(0,
        Name = "CS4215",
        Description = "16-bit multimedia audio codec: play and record on the DBRI concentration highway",
        Manufacturer = "Crystal Semiconductor",
        PartNumber = "CS4215")]
    [ChipIndirectRegisterMap(typeof(Cs4215Register))]
    public sealed partial class Cs4215Codec : ChipBase, ISunChiDevice, ISoundChip, IIndirectRegisterFile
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

        // What a crystal's clock is divided by for DFR 0 to 7 (page 18).
        private static readonly int[] s_rateDivisors = { 3072, 1536, 896, 768, 448, 384, 512, 2560 };
        private const double Xtal1Hz = 24_576_000.0;
        private const double Xtal2Hz = 16_934_400.0;
        private bool _unlistedRateReported;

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
            _lineInput = new Cs4215Input(name + " line input");
            _microphoneInput = new Cs4215Input(name + " microphone");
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
        /// How many time slots the codec listened to while nobody drove all their bits.
        /// </summary>
        public long UndrivenSlots { get; private set; }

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
            _overrange = false;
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
                // Page 11: a calibration follows every change from control mode to data mode.
                _calibration = dataMode ? CalibrationFrames : 0;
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
        /// <remarks>
        /// The number is the time slot of the register: 1 to 8 in control mode, and 0x10 more for slots 5 to 8 of data mode.
        /// </remarks>
        public byte PeekIndirectRegister(int channel, int registerIndex)
        {
            const int FirstDataRegister = 0x15;
            if (registerIndex >= 1 && registerIndex <= _control.Length)
            {
                return GetControlRegister(registerIndex);
            }
            int setting = registerIndex - FirstDataRegister;
            return (uint)setting < (uint)_settings.Length ? _settings[setting] : (byte)0;
        }

        /// <inheritdoc/>
        public void ExchangeFrame(int bitsPerFrame, ReadOnlySpan<byte> chidx, Span<byte> chidr)
        {
            if (_resetLow || _powerDown)
            {
                return;
            }
            if (_dataMode)
            {
                DataModeFrame(bitsPerFrame, chidx, chidr);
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
                PutSlot(chidr, slot, ReadBack(slot));
            }
            if (_latch == 1)
            {
                _latch = 2;
                return;
            }

            // Take in time slots 1 to 4; 5 to 8 are read only in control mode.
            bool statusTaken = false;
            for (int slot = 0; slot < 4; slot++)
            {
                if (!TryTakeSlot(chidx, slot, out byte value))
                {
                    continue;
                }
                _control[slot] = value;
                statusTaken |= slot == 0;
            }
            if (statusTaken && (_control[0] & StatusClb) != 0)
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
            double rate = CrystalRate();
            if (rate == 0.0)
            {
                throw new NotSupportedException(
                    $"{Name}: master mode with MCK {(serial >> 4) & 7}; only the crystals XTAL1 and XTAL2 are modelled as the clock source (page 19).");
            }
            bitsPerFrame = 64 << bsel;
            frameRateHz = rate;
            return true;
        }

        // The rate the crystal MCK names gives with DFR (page 18); 0 when MCK names no crystal.
        private double CrystalRate()
        {
            int mck = (_control[2] >> 4) & 7;
            if (mck != 1 && mck != 2)
            {
                return 0.0;
            }
            int dfr = (_control[1] >> 3) & 7;
            if (mck == 1 && (dfr == 4 || dfr == 5) && !_unlistedRateReported)
            {
                _unlistedRateReported = true;
                Logger.Log($"{Name}: DFR {dfr} with XTAL1 is marked NA (page 18); the codec runs at the divided clock (assumed).", Logger.LogLevel.Warning);
            }
            return (mck == 1 ? Xtal1Hz : Xtal2Hz) / s_rateDivisors[dfr];
        }

        // One time slot of SDIN, most significant bit first. False when a bit of it is undriven.
        private bool TryTakeSlot(ReadOnlySpan<byte> chidx, int slot, out byte value)
        {
            int taken = 0;
            for (int bit = 0; bit < 8; bit++)
            {
                byte level = chidx[(slot * 8) + bit];
                if (level == ISunChiDevice.Undriven)
                {
                    if (UndrivenSlots++ == 0)
                    {
                        Logger.Log($"{Name}: time slot {slot + 1} was undriven on SDIN; its register keeps its value (assumed).", Logger.LogLevel.Information);
                    }
                    value = 0;
                    return false;
                }
                taken = (taken << 1) | level;
            }
            value = (byte)taken;
            return true;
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
