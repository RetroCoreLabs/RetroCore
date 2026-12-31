//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Chips;
using RetroCore.Chips.Base;

namespace RetroCore.Chips.Yamaha
{
    /// <summary>
    /// The Yamaha YM3812 (OPL II) FM sound chip: nine two-operator FM channels, two timers and
    /// an interrupt line.
    /// </summary>
    /// <remarks>
    /// <para><b>Source</b></para>
    /// Every behaviour here is from the Yamaha "YM3812 Application Manual", catalog
    /// LSI-2438124, June 1994 (page numbers below are the manual's own). Where the manual does
    /// not say, the comment says so.
    /// <para><b>The bus</b></para>
    /// The CPU side has one address pin, A0 (manual p.6, Table 2-1):
    ///  - A0 = 0, write: the address of the register the next data write goes to.
    ///  - A0 = 1, write: data for the register at that address.
    ///  - A0 = 0, read: the status byte.
    ///  - A0 = 1, read: "Inhibit", the data on the bus is meaningless (here: the status byte too).
    /// The manual asks the CPU to wait 12 master clocks after an address write and 84 after a
    /// data write (Table 2-2); a CPU that writes faster gets "data integrity cannot be assured".
    /// This model accepts every write at once.
    /// <para><b>Time</b></para>
    /// <see cref="Tick"/> is one sample period: 72 master clocks ("fsam = fM/72", p.17), so the
    /// host schedules the chip at its master clock divided by <see cref="MasterClocksPerSample"/>.
    /// Timer 1 counts once every 4 sample periods (80 microseconds at 3.6 MHz, p.9) and timer 2
    /// once every 16 (320 microseconds, p.10). Each sample period also makes one output sample
    /// (see YM3812.Sound.cs).
    /// </remarks>
    [Chip(0,
        Name = "YM3812",
        Description = "Yamaha OPL II: nine two-operator FM channels, two timers, IRQ",
        Manufacturer = "Yamaha",
        PartNumber = "YM3812",
        Channels = 9,
        HasNoiseGenerator = false,
        HasEnvelopeGenerator = true)]
    [ChipIndirectRegisterMap(typeof(YM3812Register))]
    public sealed partial class YM3812 : ChipBase, ISoundChip, IIndirectRegisterFile
    {
        // ── Register file and bus ────────────────────────────────────────

        // Every register address 00-FF, written as the CPU wrote it. Addresses the manual's map
        // (p.8) does not name are kept but have no effect.
        private readonly byte[] _registers = new byte[256];

        // The register the next data write goes to (A0 = 0 write).
        private byte _address;

        // ── Timers (p.9-10, p.23) ────────────────────────────────────────

        // The current count of each timer. It counts up from the preset value; the step after
        // FF is the overflow, which sets the flag and loads the preset again (p.9).
        private byte _timer1Count;
        private byte _timer2Count;

        // ST1 and ST2 of register 04 as last written.
        private bool _timer1Started;
        private bool _timer2Started;

        // The flags of the status byte (D6 timer 1, D5 timer 2). Set on an overflow while the
        // timer's mask bit is clear; kept until an IRQ RESET (p.23: "This data remains until reset").
        private bool _timer1Flag;
        private bool _timer2Flag;

        // Sample periods since power on, modulo 16. Timer 1 counts when the low two bits roll
        // over, timer 2 when all four do. The manual does not say whether this divider runs
        // free or starts again when a timer is started; here it runs free, so the first count
        // after a start comes 1 to 4 (timer 2: 1 to 16) sample periods later.
        private int _sampleCount;

        // The level last reported to OnIrqChanged.
        private bool _irqAsserted;

        // ── Constants ────────────────────────────────────────────────────

        /// <summary>
        /// Master clocks in one sample period ("fsam = fM/72", manual p.17).
        /// </summary>
        public const int MasterClocksPerSample = 72;

        /// <summary>
        /// The master clock the manual's times are given at (3.6 MHz, p.9).
        /// </summary>
        public const int ManualMasterClockHz = 3_600_000;

        // Sample periods per count of timer 1 (80 us) and timer 2 (320 us): 80 us at 3.6 MHz is
        // 288 master clocks, which is 4 sample periods of 72.
        private const int Timer1SamplePeriods = 4;
        private const int Timer2SamplePeriods = 16;

        // Register addresses (manual p.8).
        private const int RegisterTimer1 = 0x02;
        private const int RegisterTimer2 = 0x03;
        private const int RegisterTimerControl = 0x04;

        // Register 04 bits (p.10).
        private const byte ControlIrqReset = 0x80;
        private const byte ControlMaskTimer1 = 0x40;
        private const byte ControlMaskTimer2 = 0x20;
        private const byte ControlStartTimer2 = 0x02;
        private const byte ControlStartTimer1 = 0x01;

        // Status byte bits (p.23).
        private const byte StatusIrq = 0x80;
        private const byte StatusTimer1 = 0x40;
        private const byte StatusTimer2 = 0x20;

        // D4-D0 of the status byte. The YM3812 manual draws them as unused; Creative's Sound
        // Blaster Series Hardware Programming Guide (1993-1996, p.xii) says a card with the
        // two-operator FM chip returns 06h when port 388h is read.
        private const byte StatusUnusedBits = 0x06;

        // ── Delegates and events ─────────────────────────────────────────

        /// <summary>
        /// The chip's IRQ pin changed.
        /// </summary>
        /// <param name="asserted">
        /// True while the pin is driven low (an unmasked timer flag is set).
        /// </param>
        public delegate void IrqLineChanged(bool asserted);

        /// <summary>
        /// Raised when the IRQ pin changes level. The pin is an open drain (manual p.23): the
        /// board decides what it is wired to.
        /// </summary>
        public event IrqLineChanged? OnIrqChanged;

        // ── Construction ─────────────────────────────────────────────────

        /// <summary>
        /// Creates the chip in its cleared state (all registers 0, manual p.9).
        /// </summary>
        /// <param name="name">
        /// The chip's name in the machine.
        /// </param>
        /// <param name="masterClockHz">
        /// The frequency on the chip's master clock pin, which sets the sample rate (master
        /// clock / 72). The manual's figures are for 3.6 MHz; a board states its own crystal.
        /// </param>
        public YM3812(string name = "YM3812", int masterClockHz = ManualMasterClockHz)
        {
            Name = name;
            _masterClockHz = masterClockHz;
            ResetSound();
        }

        // ── Properties ───────────────────────────────────────────────────

        /// <summary>
        /// Gets whether the IRQ pin is driven low.
        /// </summary>
        public bool IrqAsserted => _irqAsserted;

        /// <summary>
        /// Gets the register the next data write goes to.
        /// </summary>
        public byte Address => _address;

        // ── Public methods ───────────────────────────────────────────────

        /// <summary>
        /// The IC pin: clears every register and the timers (manual p.5: "Clears the contents of
        /// all registers of OPLII, and initializes OPLII").
        /// </summary>
        public override void Reset()
        {
            for (int i = 0; i < _registers.Length; i++)
            {
                _registers[i] = 0;
            }
            _address = 0;
            _timer1Count = 0;
            _timer2Count = 0;
            _timer1Started = false;
            _timer2Started = false;
            _timer1Flag = false;
            _timer2Flag = false;
            _sampleCount = 0;
            ResetSound();
            UpdateIrq();
        }

        /// <summary>
        /// A CPU write.
        /// </summary>
        /// <param name="a0">
        /// The A0 pin: false for the address, true for data.
        /// </param>
        /// <param name="value">
        /// The byte on the data bus.
        /// </param>
        public void Write(bool a0, byte value)
        {
            if (!a0)
            {
                _address = value;
                return;
            }
            WriteRegister(_address, value);
        }

        /// <summary>
        /// A CPU read: the status byte (manual p.23).
        /// </summary>
        /// <remarks>
        /// D7 IRQ is set when D6 or D5 is; D6 and D5 are the timer flags. D4-D0 are drawn as
        /// unused on p.8 and p.23 and the manual gives them no value. They read 00110 here:
        /// Creative's Sound Blaster Series Hardware Programming Guide (p.xii) says a card with
        /// the two-operator FM chip returns 06h at port 388h.
        /// </remarks>
        /// <returns>
        /// The status byte.
        /// </returns>
        public byte ReadStatus()
        {
            byte status = StatusUnusedBits;
            if (_timer1Flag)
            {
                status |= StatusTimer1;
            }
            if (_timer2Flag)
            {
                status |= StatusTimer2;
            }
            if ((status & (StatusTimer1 | StatusTimer2)) != 0)
            {
                status |= StatusIrq;
            }
            return status;
        }

        /// <summary>
        /// Reads a register as last written, without any side effect (for a debugger and tests).
        /// </summary>
        /// <param name="address">
        /// The register address.
        /// </param>
        /// <returns>
        /// The byte last written there, or 0 after a reset.
        /// </returns>
        public byte PeekRegister(byte address)
        {
            return _registers[address];
        }

        /// <inheritdoc/>
        public byte PeekIndirectRegister(int channel, int registerIndex)
        {
            return channel == 0 && registerIndex >= 0 && registerIndex < _registers.Length ? _registers[registerIndex] : (byte)0;
        }

        /// <summary>
        /// One sample period (72 master clocks): the timers count and the chip makes one
        /// output sample.
        /// </summary>
        public override void Tick()
        {
            _sampleCount = (_sampleCount + 1) & (Timer2SamplePeriods - 1);
            if ((_sampleCount & (Timer1SamplePeriods - 1)) == 0 && _timer1Started)
            {
                _timer1Count++;
                if (_timer1Count == 0)
                {
                    // Overflow: the preset is loaded again and the flag is set unless masked (p.9).
                    _timer1Count = _registers[RegisterTimer1];
                    if ((_registers[RegisterTimerControl] & ControlMaskTimer1) == 0)
                    {
                        _timer1Flag = true;
                    }
                    OnTimer1Overflow();
                }
            }
            if (_sampleCount == 0 && _timer2Started)
            {
                _timer2Count++;
                if (_timer2Count == 0)
                {
                    _timer2Count = _registers[RegisterTimer2];
                    if ((_registers[RegisterTimerControl] & ControlMaskTimer2) == 0)
                    {
                        _timer2Flag = true;
                    }
                }
            }
            UpdateIrq();
            GenerateSample();
        }

        // ── Private methods ──────────────────────────────────────────────

        // A data write to one register.
        private void WriteRegister(byte address, byte value)
        {
            if (address == RegisterTimerControl)
            {
                WriteTimerControl(value);
                return;
            }
            _registers[address] = value;
            OnSoundRegisterWritten(address, value);
        }

        // Register 04 (manual p.10).
        private void WriteTimerControl(byte value)
        {
            if ((value & ControlIrqReset) != 0)
            {
                // "Resets the flags for Timers 1 and 2. When the D7 bit is set to 1, the data of
                // D0-D6 is ignored, and the D7 bit is automatically reset to 0."
                _timer1Flag = false;
                _timer2Flag = false;
                UpdateIrq();
                return;
            }
            _registers[RegisterTimerControl] = value;

            // A mask bit makes its flag "always 0" (p.10).
            if ((value & ControlMaskTimer1) != 0)
            {
                _timer1Flag = false;
            }
            if ((value & ControlMaskTimer2) != 0)
            {
                _timer2Flag = false;
            }

            // ST1 / ST2: "When this bit is 1, the preset value is loaded into Timer 1, and
            // counting started. When this bit is 0, Timer 1 does not operate." Our reading: the
            // preset is loaded when the bit goes from 0 to 1; a write that leaves a running timer
            // running does not load it again (the manual does not say).
            bool start1 = (value & ControlStartTimer1) != 0;
            bool start2 = (value & ControlStartTimer2) != 0;
            if (start1 && !_timer1Started)
            {
                _timer1Count = _registers[RegisterTimer1];
            }
            if (start2 && !_timer2Started)
            {
                _timer2Count = _registers[RegisterTimer2];
            }
            _timer1Started = start1;
            _timer2Started = start2;
            UpdateIrq();
        }

        // Drives the IRQ pin from the flags and reports a change.
        private void UpdateIrq()
        {
            bool asserted = _timer1Flag || _timer2Flag;
            if (asserted == _irqAsserted)
            {
                return;
            }
            _irqAsserted = asserted;
            OnIrqChanged?.Invoke(asserted);
        }
    }
}
