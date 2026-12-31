//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Buses.IEC;
using RetroCore.CPU.Base;
using RetroCore.CPU.MOS6502;

namespace RetroCore.Devices.IEC.Lle
{
    /// <summary>
    /// The parts every real-ROM (LLE) Commodore serial disk drive shares: the seat on the IEC
    /// bus, the device-number jumpers, the clock that keeps the drive's own CPU in step with the
    /// host, and the wired-OR interrupt line of the board's chips.
    /// </summary>
    /// <remarks>
    /// A drive model (the 1571 in <see cref="Lle1571Drive"/>) derives from this and adds its own
    /// chips, memory map, read head and port wiring. What is here was moved out of
    /// <see cref="Lle1571Drive"/> unchanged so the next drive model does not copy it:
    ///  - Device number: the board's jumpers span a small range (the 1571: #8-#11); a number
    ///    outside it is pulled into the range, because the jumpers cannot say anything else.
    ///    <see cref="DeviceJumperValue"/> is the number counted from the lowest one, which is what
    ///    the jumper pins carry.
    ///  - Clock: a drive has its own crystal, so its processor makes 1 or 2 million cycles a second
    ///    (<see cref="ClockMultiplier"/>) whatever the clock of the computer is. The bus calls
    ///    <see cref="Tick"/> once per clock of the computer; the board counts the time that has
    ///    passed and runs the next instruction when the drive has come to it.
    ///  - Bus seat: a bus RESET resets the whole board; any other change is handed to
    ///    <see cref="PresentBus"/>. <see cref="AtnChanged"/> finds the ATN edge the drive ROM's
    ///    interrupt waits on, and <see cref="AtnAckPullsData"/> is the board gate that holds DATA
    ///    low for an ATN the ROM has not answered yet.
    ///  - Interrupt line: the chips' IRQ outputs are tied together on one open-collector line
    ///    into the CPU. Each chip is one numbered source (<see cref="SetIrqSource"/>); the CPU
    ///    line (<see cref="SetCpuIrq"/>) is low while any source pulls it.
    /// The ROM file lookup shared by the drive models is in <see cref="LleDriveRoms"/>.
    /// </remarks>
    public abstract class LleDriveBoard : IECDevice
    {
        // ── Fields ──

        private readonly int _lowestDeviceNumber;

        // Drive cycles earned and not yet used, times the bus clocks in a second. In that unit both
        // sides are whole numbers: a bus clock earns the drive's cycles in a second, a drive cycle
        // costs the bus's clocks in a second. The rest stays here, so nothing is rounded away: the
        // drive never drifts, and every run is the same.
        private long _cycleBudget;

        // How many drive cycles must be earned before the next Step (ClocksUntilStep).
        private int _clocksUntilStep;

        // Last ATN level seen on the bus, for AtnChanged().
        private bool _atnInPrev;

        // One bit per IRQ source that is pulling the shared line low.
        private int _irqSources;

        // ── Constants ──

        // Cycles a second at ClockMultiplier 1. Each drive model names the source of its clock.
        private const long BaseClockHz = 1_000_000;

        // ── Constructors ──

        /// <summary>
        /// Seats the board at a device number, pulled into the range the board's jumpers can
        /// encode.
        /// </summary>
        /// <param name="deviceNumber">The device number asked for.</param>
        /// <param name="lowestDeviceNumber">The number the jumpers give when all are 0.</param>
        /// <param name="highestDeviceNumber">The highest number the jumpers can give.</param>
        protected LleDriveBoard(int deviceNumber, int lowestDeviceNumber, int highestDeviceNumber)
            : base(ClampDeviceNumber(deviceNumber, lowestDeviceNumber, highestDeviceNumber))
        {
            _lowestDeviceNumber = lowestDeviceNumber;
        }

        // ── Properties ──

        /// <summary>
        /// The clock of the drive's processor in MHz, from the drive's own crystal: 1 (the 1541, and the
        /// 1571 as a 1541) or 2 (the 1581, the CMD HD, and the 1571 on the C128's fast serial bus and for
        /// MFM disks). The C128's burst handshake counts on the 1571's 2 MHz: at 1 MHz the drive's answers
        /// come too late.
        /// </summary>
        public int ClockMultiplier { get; set; } = 1;

        /// <summary>
        /// True when the drive CPU has stopped for good (a JAM or illegal stop). The clock stops
        /// running instructions then.
        /// </summary>
        public abstract bool IsHalted { get; }

        /// <summary>
        /// Gets the drive's own processor, for a debugger that lists the processors of a
        /// machine and for tests.
        /// </summary>
        public abstract CpuMOS6502 Cpu { get; }

        /// <summary>
        /// The LLE drive carries its own CPU + ROM, so it must be advanced by the host machine
        /// clock — <see cref="IECBus.Clock()"/> calls <see cref="Tick"/> once per clock of the bus.
        /// </summary>
        public override bool NeedsClock => true;

        /// <summary>
        /// The device number counted from the lowest one the jumpers can give (0 for the lowest):
        /// the value the board's jumper pins carry. The drive model shifts it to its own pins.
        /// </summary>
        protected int DeviceJumperValue => DeviceNumber - _lowestDeviceNumber;

        /// <summary>
        /// Gets or sets the question whether the debugger holds the computer too, or null for a computer that never
        /// holds its drives. The clocks that still come then are the rest of the instruction the computer stopped in:
        /// the drive runs them when it goes on, or it would be behind after every stop.
        /// </summary>
        public Func<bool>? IsComputerHeld { get; set; }

        // ── Public methods ──

        /// <summary>Pulls a device number into the range a board's jumpers can encode.</summary>
        /// <param name="deviceNumber">Requested device number.</param>
        /// <param name="lowestDeviceNumber">Lowest number of the range.</param>
        /// <param name="highestDeviceNumber">Highest number of the range.</param>
        /// <returns>The device number, no lower than the lowest and no higher than the highest.</returns>
        public static int ClampDeviceNumber(int deviceNumber, int lowestDeviceNumber, int highestDeviceNumber)
        {
            if (deviceNumber < lowestDeviceNumber)
            {
                return lowestDeviceNumber;
            }
            if (deviceNumber > highestDeviceNumber)
            {
                return highestDeviceNumber;
            }
            return deviceNumber;
        }

        /// <summary>
        /// Runs exactly one drive CPU instruction (or one serviced interrupt) and everything on
        /// the board that moves with it.
        /// </summary>
        /// <returns>The number of drive CPU cycles it took.</returns>
        public abstract int Step();

        /// <summary>
        /// Lets one clock of the bus go by for the drive. <see cref="Step"/> runs a whole instruction at
        /// a time, so the next one waits until the drive has earned the cycles of
        /// <see cref="ClocksUntilStep"/>: the two processors then see each other's bus lines at the right
        /// moment.
        /// </summary>
        /// <remarks>
        /// A PAL computer clocks the bus 985,248 times a second and an NTSC one 1,022,727 times; the
        /// drive keeps its own speed on both. A bus that no scheduler clocks
        /// (<see cref="IECBus.ClocksPerSecond"/> is 0) stands for a clock of 1 MHz.
        /// </remarks>
        public override void Tick()
        {
            // A drive the debugger has stopped alone, while the computer goes on, earns no time: it would catch up
            // afterwards.
            if (IsHeldByDebugger && IsComputerHeld?.Invoke() != true)
            {
                return;
            }

            long busClocksPerSecond = Bus?.ClocksPerSecond ?? 0;
            if (busClocksPerSecond == 0)
            {
                busClocksPerSecond = BaseClockHz;
            }

            _cycleBudget += ClockMultiplier * BaseClockHz;
            while (_cycleBudget > 0 && _cycleBudget >= _clocksUntilStep * busClocksPerSecond && !IsHalted && !IsHeldByDebugger)
            {
                _cycleBudget -= Step() * busClocksPerSecond;
                _clocksUntilStep = ClocksUntilStep();
            }
        }

        /// <summary>
        /// Run the drive for up to <paramref name="instructionCount"/> instructions, stopping
        /// early if the CPU halts.
        /// </summary>
        /// <param name="instructionCount">Maximum number of instructions to retire.</param>
        /// <returns>The number of instructions actually retired.</returns>
        public long Run(long instructionCount)
        {
            long executed = 0;
            while (executed < instructionCount && !IsHalted && !IsHeldByDebugger)
            {
                Step();
                executed++;
            }
            return executed;
        }

        /// <summary>
        /// Gets a value indicating whether the debugger has paused the drive's processor. It then takes no
        /// cycles, so a loop that waits for cycles must not wait for it. A processor that waits in its own
        /// stop instruction still counts them.
        /// </summary>
        protected bool IsHeldByDebugger => (Cpu.StopMode & StopMode.PAUSED) != 0;

        // ── Protected methods ──

        /// <summary>
        /// How many of the next instruction's clocks must have gone by before <see cref="Tick"/> runs it. A
        /// board that knows in which clock the instruction reaches the serial port gives that one.
        /// </summary>
        /// <returns>0, so it runs in its first clock, unless a board overrides it.</returns>
        protected virtual int ClocksUntilStep() => 0;

        /// <summary>
        /// The board gate that answers ATN before the ROM does: DATA is pulled low whenever the
        /// ATN line and the drive's ATN-acknowledge output (ATNA) disagree, so an ATN the ROM has
        /// not yet answered holds DATA low until the ROM sets ATNA to match.
        /// </summary>
        /// <remarks>
        /// This is the rule as it was in <see cref="Lle1571Drive"/> (1541/1571 board, ATNA on
        /// VIA1 PB4). A drive model with another board must check its own schematic before
        /// using it.
        /// </remarks>
        /// <param name="atnAsserted">True when ATN is pulled low on the bus.</param>
        /// <param name="atna">The drive's ATNA output bit as the ROM wrote it.</param>
        /// <returns>True when the gate pulls DATA low.</returns>
        protected static bool AtnAckPullsData(bool atnAsserted, bool atna)
        {
            return atnAsserted ^ atna;
        }

        /// <summary>
        /// Puts the new bus levels on the board's input pins and works out again what the board
        /// pulls low. Called for every settled bus change other than RESET, and by the drive
        /// model's own reset to seed the pins.
        /// </summary>
        protected abstract void PresentBus();

        /// <summary>Drives the drive CPU's IRQ pin from the shared interrupt line.</summary>
        /// <param name="asserted">True = at least one chip pulls the line low.</param>
        protected abstract void SetCpuIrq(bool asserted);

        /// <summary>
        /// React to a settled wired-OR bus edge. A bus RESET drops the whole board back to
        /// power-on state (matches IecSerialDevice); anything else goes to
        /// <see cref="PresentBus"/>.
        /// </summary>
        /// <param name="busState">The new wired-OR bus state.</param>
        protected override void OnBusChanged(IECLine busState)
        {
            if ((busState & IECLine.Reset) != 0)
            {
                Reset();
                return;
            }

            PresentBus();
        }

        /// <summary>
        /// Tells whether the ATN level differs from the one seen at the last call, and remembers
        /// the new one. The drive model signals its ATN interrupt pin only when this is true, so
        /// the chip is not handed the same level over and over.
        /// </summary>
        /// <param name="atnAsserted">True when ATN is pulled low on the bus now.</param>
        /// <returns>True on a change.</returns>
        protected bool AtnChanged(bool atnAsserted)
        {
            if (atnAsserted == _atnInPrev)
            {
                return false;
            }
            _atnInPrev = atnAsserted;
            return true;
        }

        /// <summary>
        /// One chip's IRQ output changed: the CPU sees IRQ while ANY source pulls the shared
        /// open-collector line, and released only when ALL have let go.
        /// </summary>
        /// <param name="source">The chip's source number, 0-31, fixed by the drive model.</param>
        /// <param name="asserted">True = that chip is pulling the line low.</param>
        protected void SetIrqSource(int source, bool asserted)
        {
            if (asserted)
            {
                _irqSources |= 1 << source;
            }
            else
            {
                _irqSources &= ~(1 << source);
            }
            SetCpuIrq(_irqSources != 0);
        }

        /// <summary>
        /// Clears what this class remembers between instructions — the cycle budget, the IRQ
        /// sources and the last ATN level — for the drive model's reset. It does not touch the CPU
        /// pin or the bus lines; the drive model does those in its own reset order.
        /// </summary>
        protected void ResetSharedState()
        {
            _cycleBudget = 0;
            _irqSources = 0;
            _atnInPrev = false;
        }

        /// <summary>Release every IEC line this drive is pulling low (used on reset / detach).</summary>
        protected void ReleaseAllBusLines()
        {
            SetOutput(IECLine.None);
        }
    }
}
