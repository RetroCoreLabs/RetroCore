//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Buses.IEC;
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
    ///  - Clock: the host calls <see cref="IECBus.Clock()"/> once per host CPU cycle and the bus
    ///    calls <see cref="Tick"/>. A drive instruction takes several cycles, so a cycle budget
    ///    holds the next instruction back until enough host cycles have passed
    ///    (<see cref="ClockMultiplier"/> drive cycles are earned per host cycle).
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

        // Cycle budget for the host-clocked Tick(): + ClockMultiplier per host cycle, less the
        // cycle count of each drive instruction run.
        private int _cycleBudget;

        // Last ATN level seen on the bus, for AtnChanged().
        private bool _atnInPrev;

        // One bit per IRQ source that is pulling the shared line low.
        private int _irqSources;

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
        /// Drive-CPU clock multiplier relative to the host φ2 (1 MHz) tick. 1 = ~1 MHz (default, 1541-like
        /// 1:1 lockstep); 2 = ~2 MHz — the speed the real 1571 runs at during C128 burst fast-serial (and
        /// 1571 native MFM). The C128 burst handshake is a relative-timing dance, so the drive must run at
        /// the same 2 MHz the real 1571 uses or its responses fall outside the C128's handshake windows.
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
        /// clock — <see cref="IECBus.Clock()"/> calls <see cref="Tick"/> once per host CPU cycle.
        /// </summary>
        public override bool NeedsClock => true;

        /// <summary>
        /// The device number counted from the lowest one the jumpers can give (0 for the lowest):
        /// the value the board's jumper pins carry. The drive model shifts it to its own pins.
        /// </summary>
        protected int DeviceJumperValue => DeviceNumber - _lowestDeviceNumber;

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
        /// Advance the drive by one host-CPU-clock tick. The C64 calls <see cref="IECBus.Clock()"/>
        /// once per host CPU cycle, so this is invoked at the host's ~1 MHz φ2 rate. The 1541/1571
        /// drive CPU also runs at ~1 MHz, so the drive must consume ONE drive cycle per host cycle —
        /// not one whole instruction (which would run the drive 2-7× too fast and skew the bit-banged
        /// CLK/DATA handshake timing). <see cref="Step"/> retires a whole instruction at a time, so a
        /// per-tick cycle budget defers the next instruction until enough host cycles have accrued,
        /// keeping the two CPUs in true lockstep (the handshake then interleaves bit-for-bit).
        /// </summary>
        public override void Tick()
        {
            // Budget per host φ2 tick = ClockMultiplier drive cycles. At 1 (default) the drive averages
            // one cycle per host cycle (1 MHz, 1:1 lockstep). The real 1571 switches its CPU to 2 MHz
            // during C128 burst/fast-serial (and 1571 native MFM) — set ClockMultiplier=2 to model that,
            // so the drive's handshake response keeps pace with the C128's burst timing.
            _cycleBudget += ClockMultiplier;
            while (_cycleBudget > 0 && !IsHalted)
            {
                int cycles = Step();
                _cycleBudget -= cycles;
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
            while (executed < instructionCount && !IsHalted)
            {
                Step();
                executed++;
            }
            return executed;
        }

        // ── Protected methods ──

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
