//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Scheduling;
using RetroCore.CPU.MOS6502;

namespace RetroCore.CPU.MOS6502.Tests
{
    /// <summary>
    /// What a test puts on the other side of a bus-clocked CPU (<see cref="CpuMOS6502.AttachBusClock"/>):
    /// it is told each clock before the bus access of that clock, and can set the RDY pin for it.
    /// </summary>
    internal sealed class TestBusClock : ICpuAccessClock
    {
        private readonly CpuMOS6502? _cpu;
        private readonly OneClock? _oneClock;

        /// <summary>
        /// A clock with nothing on the other side: the RDY pin stays high.
        /// </summary>
        public TestBusClock()
        {
        }

        /// <summary>
        /// A clock that calls the test before each bus access.
        /// </summary>
        /// <param name="cpu">
        /// The CPU whose RDY pin gets the answer.
        /// </param>
        /// <param name="oneClock">
        /// Called once per clock.
        /// </param>
        public TestBusClock(CpuMOS6502 cpu, OneClock oneClock)
        {
            _cpu = cpu;
            _oneClock = oneClock;
        }

        /// <summary>
        /// One clock of the test's side.
        /// </summary>
        /// <returns>
        /// The level of the RDY pin in that clock: false holds a read.
        /// </returns>
        public delegate bool OneClock();

        /// <summary>
        /// Gets the number of instructions the CPU has reported as finished.
        /// </summary>
        public int InstructionsFinished { get; private set; }

        /// <summary>
        /// Gets the clocks reported before accesses, in all calls together.
        /// </summary>
        public int ClocksReported { get; private set; }

        /// <summary>
        /// Gets or sets the clocks to answer each report with, as a bus arbiter would.
        /// </summary>
        public int Wait { get; set; }

        /// <inheritdoc/>
        public int BeforeAccess(int clocks, uint address, bool isWrite)
        {
            ClocksReported += clocks;
            if (_oneClock != null) _cpu!.SetReady(_oneClock());
            return Wait;
        }

        /// <inheritdoc/>
        public void AfterInstruction(int clocks)
        {
            ClocksReported += clocks;
            InstructionsFinished++;
        }
    }
}
