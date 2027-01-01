//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Chips;
using RetroCore.Abstractions.Scheduling;
using RetroCore.Chips.Base;

namespace RetroCore.Chips.MOS.VIA.MOS6522
{
    /// <summary>
    /// MOS 6522 VIA (Versatile Interface Adapter): two 8-bit ports with four control lines, two
    /// 16-bit timers, a shift register, and one interrupt output.
    /// </summary>
    /// <remarks>
    /// <para><b>Clocks</b></para>
    /// <para>
    /// <see cref="Tick"/> is one clock of PHI2: first its low half, then its high half.
    /// An access of the processor belongs to the clock that has just been given. What it writes is in
    /// force from the next clock; what is only a register is new at once.
    /// </para>
    /// <para><b>Half clocks</b></para>
    /// <para>
    /// A read of port A pulls CA2 low at the end of its clock, after the pins were
    /// read. A write pulls CA2 or CB2 low half a clock after the new byte is on the port. A call has
    /// no halves, so there both notices come inside the access, the byte first and then the line; a
    /// pulse ends one clock later.
    /// </para>
    /// <para><b>Pins</b></para>
    /// <para>
    /// The board gives the level of every pin with <see cref="SetPortAInput"/>,
    /// <see cref="SetPortBInput"/> and the four methods for the control lines. A pin the board does
    /// not pull low must be given as high, also when the chip drives it: a read of port A gives the
    /// level on the pin, for outputs too, and on a pin two parts drive the low one wins.
    /// </para>
    /// <para>
    /// Written from the Rockwell R6522, MOS MCS6522 and WDC W65C22 data sheets, the Synertek
    /// application note AN5, and measurements on real chips.
    /// </para>
    /// <para><b>Files</b></para>
    /// What each file holds:
    ///  - MOS6522VIA.cs: one clock from top to bottom, and sleeping.
    ///  - MOS6522VIA.Registers.cs: the sixteen registers.
    ///  - MOS6522VIA.Pins.cs: the pins, and the notices to the board.
    ///  - ViaPort.cs, ViaControlLine.cs: a port and its two control lines.
    ///  - ViaTimer1.cs, ViaTimer2.cs: the timers.
    ///  - ViaShiftRegister.cs: the shift register.
    ///  - ViaInterrupts.cs: flags, enables, interrupt output.
    ///  - ViaModel.cs: in what the makes differ.
    /// </remarks>
    [Chip(0,
        Name = "MOS 6522 VIA",
        Description = "Versatile Interface Adapter — two parallel ports, two timers, shift register",
        Manufacturer = "MOS Technology",
        PartNumber = "MOS6522",
        Year = 1977)]
    [ChipRegisterMap(typeof(Register))]
    public partial class MOS6522VIA : ChipBase, IMemoryDevice, IWakeableDevice
    {
        private readonly ViaPort _portA = new ViaPort(outputsReadPins: true);
        private readonly ViaPort _portB = new ViaPort(outputsReadPins: false);
        private readonly ViaTimer1 _timer1 = new ViaTimer1();
        private readonly ViaTimer2 _timer2 = new ViaTimer2();
        private readonly ViaShiftRegister _shift;
        private readonly ViaInterrupts _interrupts = new ViaInterrupts();

        // The scheduler's wake: called before anything from outside reaches a part that goes with the
        // clock, so that the clocks it slept through are counted first.
        private DeviceWake? _wake;

        // True while the next clock has more to do than count the timers: a shift, a pulse.
        private bool _linesMove;

        /// <summary>
        /// Makes a chip in the state after a reset.
        /// </summary>
        /// <param name="name">
        /// Name shown in logs and tools.
        /// </param>
        /// <param name="model">
        /// The make: the NMOS chip unless the board has another.
        /// </param>
        public MOS6522VIA(string name = "MOS6522VIA", Mos6522Model model = Mos6522Model.Nmos)
        {
            Name = name;
            Model = model;
            _shift = new ViaShiftRegister(model);
        }

        /// <summary>
        /// The make of the chip.
        /// </summary>
        public Mos6522Model Model { get; }

        /// <summary>
        /// One clock.
        /// </summary>
        public override void Tick()
        {
            if (_linesMove)
            {
                // Low half: the pulse on CA2 or CB2 ends, and an edge on CB1 shifts one bit.
                EndPulses();
                ShiftOnEdge();
            }

            // The counters change at the start of the clock. The flag of a time-out comes in the
            // middle, together with the level on PB7.
            bool timer1RanOut = _timer1.Clock();
            bool timer2RanOut = _timer2.Clock();
            if (timer1RanOut || timer2RanOut)
            {
                _interrupts.Set((timer1RanOut ? IrqFlags.Timer1 : 0) | (timer2RanOut ? IrqFlags.Timer2 : 0));
                ShowInterrupt();
            }

            if (_linesMove || _timer2.ClocksShiftNow)
            {
                // High half: the chip's own clock on CB1 changes.
                MoveShiftClock();
                SettleLines();
            }
        }

        /// <summary>
        /// As many clocks as the scheduler says have passed. Those that only count are taken in one step.
        /// </summary>
        /// <param name="tick">
        /// The scheduler tick; its clock count is how many clocks have passed.
        /// </param>
        public override void Clock(in SchedulerTick tick)
        {
            long clocks = tick.Clocks;
            while (clocks > 1)
            {
                long quiet = QuietClocks();
                if (quiet >= clocks)
                {
                    quiet = clocks - 1;
                }

                if (quiet > 0)
                {
                    _timer1.Skip(quiet);
                    _timer2.Skip(quiet);
                    clocks -= quiet;
                }
                else
                {
                    Tick();
                    clocks--;
                }
            }

            Tick();
        }

        /// <summary>
        /// The reset pin. Clears registers 0-3 and 11-14; the timers go on counting and keep their
        /// latches, but a time-out sets no flag until a timer is started again.
        /// </summary>
        /// <remarks>
        /// The levels the board gives to the pins are not touched: they belong to the board.
        /// </remarks>
        public override void Reset()
        {
            Wake();
            bool ca2 = _portA.Line2.Output;
            bool cb1 = _portB.Line1.Output;
            bool cb2 = _portB.Line2.Output;
            _peripheralControl = 0;
            _auxiliaryControl = 0;
            _portA.Reset();
            _portB.Line1.ReleaseByShift();
            _portB.Reset();
            _timer1.Reset();
            _timer2.Reset();
            _shift.Reset(_portB.Line1.Level);
            _interrupts.Reset();
            _timer2.SetPin(Pin6);
            TellLines(ca2, cb1, cb2);
            SettleLines();
            ShowInterrupt();
        }

        /// <inheritdoc/>
        public void AttachWake(DeviceWake wake, double clockHz)
        {
            _wake = wake;
        }

        /// <summary>
        /// How many of the coming clocks do nothing that can be seen: no flag, no level, no shift.
        /// </summary>
        /// <returns>
        /// The clocks to leave out, or <see cref="IWakeableDevice.NoWorkUntilWoken"/>.
        /// </returns>
        public long ClocksUntilWork()
        {
            return QuietClocks();
        }

        private long QuietClocks()
        {
            if (_linesMove)
            {
                return 0;
            }

            long timer1 = _timer1.QuietClocks;
            long timer2 = _timer2.QuietClocks(_shift.IsRunning);
            return timer1 < timer2 ? timer1 : timer2;
        }

        private void Wake()
        {
            _wake?.Invoke();
        }

        private void EndPulses()
        {
            if (_portA.Line2.IsPulsing)
            {
                bool before = _portA.Line2.Output;
                _portA.Line2.CountPulse();
                TellCa2(before);
            }

            if (_portB.Line2.IsPulsing)
            {
                bool before = _portB.Line2.Output;
                _portB.Line2.CountPulse();
                TellCb2(before);
            }
        }

        private void ShiftOnEdge()
        {
            if (_shift.LowHalf(_portB.Line1.Level))
            {
                Raise(IrqFlags.ShiftRegister);
            }

            if (_shift.ShiftsOut)
            {
                DriveCb2ByShift();
            }
        }

        private void MoveShiftClock()
        {
            bool isDone = _shift.HighHalf(_timer2.ClocksShiftNow);
            if (_shift.DrivesClock)
            {
                DriveCb1ByShift();
            }

            if (isDone)
            {
                Raise(IrqFlags.ShiftRegister);
            }
        }

        // Finds out whether the next clock has something to do on the lines.
        private void SettleLines()
        {
            _linesMove = _portA.Line2.IsPulsing
                || _portB.Line2.IsPulsing
                || _shift.NeedsNextClock(_portB.Line1.Level);
        }
    }
}
