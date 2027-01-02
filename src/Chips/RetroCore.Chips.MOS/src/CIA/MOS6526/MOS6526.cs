//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Chips;
using RetroCore.Abstractions.Scheduling;
using RetroCore.Chips.Base;

namespace RetroCore.Chips.MOS.CIA.MOS6526
{
    /// <summary>
    /// The MOS 6526 Complex Interface Adapter, with its later versions 6526A, 8521 and 8520: two ports, two timers, a
    /// time of day with alarm, a serial port and one interrupt output.
    /// </summary>
    /// <remarks>
    /// <para>
    /// MOS 6526 data sheet. Each part of the chip is a class of its own: <see cref="CiaPort"/>, <see cref="CiaTimer"/>,
    /// <see cref="CiaClock"/>, <see cref="CiaSerialPort"/>, <see cref="CiaHandshake"/>, <see cref="CiaInterrupt"/>.
    /// This class connects them. <see cref="CiaModel"/> says in what the versions differ.
    /// </para>
    /// In each clock the chip runs first; what the processor and the other chips do in that clock comes after it.
    /// </remarks>
    [Chip(1_000_000,
        Name = "MOS 6526 CIA",
        Description = "Complex Interface Adapter (CIA) — two ports, two timers, TOD clock, serial shift register",
        Manufacturer = "MOS Technology",
        PartNumber = "MOS6526",
        Year = 1979)]
    [ChipRegisterMap(typeof(Register))]
    [ChipIndirectRegisterMap(typeof(CiaWrittenRegister), RegionName = "Written")]
    public partial class MOS6526 : ChipBase, IMemoryDevice, IInterruptSource, IWakeableDevice, IIndirectRegisterFile
    {
        private readonly CiaPort _portA;
        private readonly CiaPort _portB;
        private readonly CiaTimer _timerA;
        private readonly CiaTimer _timerB;
        private readonly CiaTimeOfDay? _timeOfDay;          // 6526, 6526A, 8521
        private readonly CiaEventCounter? _eventCounter;    // 8520
        private readonly CiaClock _clock;                   // whichever of the two there is
        private readonly CiaSerialPort _serial = new CiaSerialPort();
        private readonly CiaHandshake _handshake;
        private readonly CiaInterrupt _interrupt;

        private long _now;                  // number of the present clock; a reset does not change it
        private bool _flagFell;             // a falling edge on the FLAG pin waits for the next clock
        private DeviceWake? _wake;

        /// <summary>
        /// Makes a 6526 of the first version.
        /// </summary>
        /// <param name="name">
        /// Name of this chip in the machine.
        /// </param>
        public MOS6526(string name = "MOS6526")
            : this(name, DeviceType.CIA6526R1)
        {
        }

        /// <summary>
        /// Makes a chip of the given version.
        /// </summary>
        /// <param name="name">
        /// Name of this chip in the machine.
        /// </param>
        /// <param name="device">
        /// The version.
        /// </param>
        public MOS6526(string name, DeviceType device)
        {
            Name = name;
            Device = device;

            CiaModel model = CiaModel.Of(device);
            _portA = new CiaPort(model.PortAGivesWay);
            _portB = new CiaPort(model.PortBGivesWay);
            _timerA = new CiaTimer(model.HighByteStartsOneShot, model.ControlABits);
            _timerB = new CiaTimer(model.HighByteStartsOneShot, controlBits: 0xFF);
            _handshake = new CiaHandshake(model.ClocksToHandshake);
            _interrupt = model.LineFollowsFlag ? new CiaFirstInterrupt() : new CiaLaterInterrupt(model.HoldsSourcesBack);
            if (model.HasTimeOfDay)
            {
                _clock = _timeOfDay = new CiaTimeOfDay();
            }
            else
            {
                _clock = _eventCounter = new CiaEventCounter();
            }
        }

        /// <summary>
        /// The version of the chip.
        /// </summary>
        public DeviceType Device { get; }

        // ── Clock ───────────────────────────────────────────────────────────

        /// <inheritdoc/>
        public override void Tick()
        {
            _now++;

            // What the CNT pin did since the last clock.
            bool cntIsHigh = _serial.CntLevel;
            bool cntRose = _serial.TakeCntEdge();
            bool pulseEnds = _timerA.PulseIsOnPin || _timerB.PulseIsOnPin;

            // The timers. B may count what A does, so A comes first.
            _timerA.Clock(cntRose);
            bool timerARanOut = _timerA.Underflow;
            _timerB.Clock(_timerB.Source switch
            {
                CiaTimerSource.Clock => false,
                CiaTimerSource.CountPin => cntRose,
                CiaTimerSource.TimerA => timerARanOut,
                _ => timerARanOut && cntIsHigh,
            });
            bool timerBRanOut = _timerB.Underflow;

            // The serial port sends with the underflows of timer A and receives with CNT.
            bool serialDone = _serial.Clock(cntRose, timerARanOut);

            // The time of day, or the counter of the 8520.
            bool alarm = _now >= _clock.Due && _clock.Clock(_now);

            // All five sources meet in the interrupt register.
            int sources = (timerARanOut ? (int)IcrFlags.TA : 0)
                | (timerBRanOut ? (int)IcrFlags.TB : 0)
                | (alarm ? (int)IcrFlags.ALRM : 0)
                | (serialDone ? (int)IcrFlags.SP : 0)
                | (_flagFell ? (int)IcrFlags.FLG : 0);
            _flagFell = false;
            if (sources != 0 || _interrupt.IsBusy)
            {
                _interrupt.Clock(sources, _now);
            }

            // The pins: PC, and the timers on PB6 and PB7.
            if (_handshake.IsBusy)
            {
                _handshake.Clock();
            }
            if (pulseEnds || (timerARanOut && _timerA.IsOnPin) || (timerBRanOut && _timerB.IsOnPin))
            {
                ShowPortB(isWrite: false);
            }
        }

        /// <summary>
        /// Runs the clocks a call of the scheduler stands for. Those in which the chip only counts are done at once.
        /// </summary>
        /// <param name="tick">
        /// The call; <see cref="SchedulerTick.Clocks"/> is the number of clocks.
        /// </param>
        public override void Clock(in SchedulerTick tick)
        {
            long clocks = tick.Clocks;
            while (clocks > 1)
            {
                long quiet = ClocksUntilWork();
                if (quiet > clocks)
                {
                    quiet = clocks;
                }
                if (quiet == 0)
                {
                    Tick();
                    clocks--;
                    continue;
                }
                Skip(quiet);
                clocks -= quiet;
            }
            if (clocks == 1)
            {
                Tick();
            }
        }

        // ── Sleeping ────────────────────────────────────────────────────────

        /// <inheritdoc/>
        public void AttachWake(DeviceWake wake, double clockHz) => _wake = wake;

        /// <summary>
        /// Clocks in which the chip does nothing but count.
        /// </summary>
        /// <returns>
        /// How many; <see cref="IWakeableDevice.NoWorkUntilWoken"/> for no end.
        /// </returns>
        public long ClocksUntilWork()
        {
            if (_flagFell || _interrupt.IsBusy || _serial.IsBusy || _handshake.IsBusy
                || _timerA.PulseIsOnPin || _timerB.PulseIsOnPin)
            {
                return 0;
            }
            long timers = Least(_timerA.ClocksUntilWork(), _timerB.ClocksUntilWork());
            return Least(timers, _clock.ClocksUntilWork(_now));
        }

        // Clocks in which nothing but counting happens.
        private void Skip(long clocks)
        {
            _now += clocks;
            _timerA.Skip(clocks);
            _timerB.Skip(clocks);
            _serial.Skip();
        }

        private static long Least(long a, long b) => a < b ? a : b;

        // ── Reset ───────────────────────────────────────────────────────────

        /// <summary>
        /// The RESET pin. Levels that come from outside stay, and so do the rates of the TOD pin. The two ports become
        /// inputs without an event: a machine that is reset sets what hangs on them itself.
        /// </summary>
        public override void Reset()
        {
            _wake?.Invoke();
            _portA.Reset();
            _portB.Reset();
            _timerA.Reset();
            _timerB.Reset();
            _clock.Reset(_now);
            _timeOfDay?.SetMains(is50Hz: false);
            _serial.Reset();
            _handshake.Reset();
            _flagFell = false;
            _interrupt.Reset();
            _shownPortB = 0xFF;
        }

        // ── Registers ───────────────────────────────────────────────────────

        /// <inheritdoc/>
        public byte ReadByte(uint address)
        {
            _wake?.Invoke();
            uint register = address & RegisterBits;
            byte value;
            switch ((Register)register)
            {
                case Register.PRB:
                    value = ReadPortB();
                    _handshake.PortAccessed();
                    break;
                case Register.TOD10TH:
                case Register.TODSEC:
                case Register.TODMIN:
                case Register.TODHR:
                    value = _clock.Read((int)(register - FirstClockRegister), IsAlarmSelected);
                    break;
                case Register.ICR:
                    value = _interrupt.Read(_now);
                    break;
                default:
                    value = ValueOf(register);
                    break;
            }
            OnRegisterRead?.Invoke((byte)register, value);
            return value;
        }

        /// <inheritdoc/>
        public override byte PeekByte(uint address)
        {
            _wake?.Invoke();
            IsPeeking = true;
            byte value = ValueOf(address & RegisterBits);
            IsPeeking = false;
            return value;
        }

        /// <inheritdoc/>
        public byte PeekIndirectRegister(int channel, int registerIndex)
        {
            return channel == 0 && registerIndex == (int)CiaWrittenRegister.InterruptMask ? _interrupt.Mask : (byte)0;
        }

        /// <inheritdoc/>
        public void WriteByte(uint address, byte value)
        {
            _wake?.Invoke();
            uint register = address & RegisterBits;
            switch ((Register)register)
            {
                case Register.PRA:
                    _portA.Latch = value;
                    ShowPortA();
                    break;
                case Register.PRB:
                    _portB.Latch = value;
                    ShowPortB(isWrite: true);
                    _handshake.PortAccessed();
                    break;
                case Register.DDRA:
                    _portA.Direction = value;
                    ShowPortA();
                    break;
                case Register.DDRB:
                    _portB.Direction = value;
                    ShowPortB(isWrite: true);
                    break;
                case Register.TALO:
                    _timerA.WriteLow(value);
                    break;
                case Register.TAHI:
                    _timerA.WriteHigh(value);
                    ShowPortB(isWrite: false);
                    break;
                case Register.TBLO:
                    _timerB.WriteLow(value);
                    break;
                case Register.TBHI:
                    _timerB.WriteHigh(value);
                    ShowPortB(isWrite: false);
                    break;
                case Register.SDR:
                    _serial.Write(value);
                    OnSdrWrite?.Invoke(value);
                    break;
                case Register.ICR:
                    _interrupt.Write(value, _now);
                    break;
                case Register.CRA:
                    WriteControlA(value);
                    break;
                case Register.CRB:
                    _timerB.WriteControl(value, (CiaTimerSource)((value >> 5) & 3));
                    ShowPortB(isWrite: false);
                    break;
                default:
                    _clock.Write((int)(register - FirstClockRegister), value, IsAlarmSelected, _now);
                    break;
            }
        }

        // Bit 7 of control register B: the time registers are written to the alarm.
        private bool IsAlarmSelected => (_timerB.Control & (int)CrbFlags.ALARM) != 0;

        private void WriteControlA(byte value)
        {
            CraFlags bits = (CraFlags)value;
            bool counts = (bits & CraFlags.INMODE) != 0;
            _timerA.WriteControl(value, counts ? CiaTimerSource.CountPin : CiaTimerSource.Clock);
            _timeOfDay?.SetMains(is50Hz: (bits & CraFlags.TODIN) != 0);
            ShowPortB(isWrite: false);
            SetSerialDirection(output: (bits & CraFlags.SPMODE) != 0);
        }

        // A register as it reads now, without an effect.
        private byte ValueOf(uint register) => (Register)register switch
        {
            Register.PRA => ReadPortA(),
            Register.PRB => ReadPortB(),
            Register.DDRA => _portA.Direction,
            Register.DDRB => _portB.Direction,
            Register.TALO => (byte)_timerA.Counter,
            Register.TAHI => (byte)(_timerA.Counter >> 8),
            Register.TBLO => (byte)_timerB.Counter,
            Register.TBHI => (byte)(_timerB.Counter >> 8),
            Register.SDR => _serial.Data,
            Register.ICR => _interrupt.Value,
            Register.CRA => _timerA.Control,
            Register.CRB => _timerB.Control,
            _ => _clock.Peek((int)(register - FirstClockRegister)),
        };
    }
}
