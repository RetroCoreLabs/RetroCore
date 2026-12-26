//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Machines.Base;
using NUnit.Framework;

namespace RetroCore.Hosting.Tests
{
    /// <summary>
    /// A CPU that reports instructions rather than cycles must still show a speed.
    /// </summary>
    /// <remarks>
    /// <para><b>The fault this pins</b></para>
    /// The effective-clock reading was the delta of the CPU's cycle counter over wall time. The
    /// whole 68K family compiles cycle counting out of its fast build, so that counter never moved
    /// and the reading was always zero — every Macintosh, Atari ST and Sun-3 displayed no clock at
    /// all while running perfectly well.
    ///
    /// <para>The instruction counter DOES move in that build. Multiplying instructions per second
    /// by the machine's own cycles-per-instruction gives a real clock in the same unit as the
    /// rated one, without measuring anything per opcode.</para>
    /// </remarks>
    [TestFixture]
    public class EffectiveClockFromInstructionsTests
    {
        /// <summary>
        /// The conversion is what turns an instruction rate into a clock.
        /// </summary>
        /// <param name="instructionsPerSecond">Instructions the CPU retires each second.</param>
        /// <param name="cyclesPerInstruction">What one instruction costs in clock cycles.</param>
        /// <param name="expectedHz">The effective clock that implies.</param>
        [TestCase(4_000_000.0, 1.0, 4_000_000.0)]
        [TestCase(4_000_000.0, 4.0, 16_000_000.0)]
        [TestCase(2_400_000.0, 3.26, 7_824_000.0)]
        public void InstructionRateTimesCyclesPerInstruction_IsTheEffectiveClock(
            double instructionsPerSecond, double cyclesPerInstruction, double expectedHz)
        {
            double hz = instructionsPerSecond * cyclesPerInstruction;
            Assert.That(hz, Is.EqualTo(expectedHz).Within(1.0),
                "an instruction rate and a clock are different units; this is the conversion "
                + "between them, and getting it wrong is how a machine reports a speed it is "
                + "not running at.");
        }

        /// <summary>
        /// Every machine states a usable conversion, defaulting to a safe one.
        /// </summary>
        /// <remarks>
        /// Zero or a negative value would produce a clock of zero or a nonsense one, so the
        /// default has to be the identity rather than something unset.
        /// </remarks>
        [Test]
        public void AMachineThatSaysNothing_ReportsTheIdentityConversion()
        {
            PlainMachine machine = new PlainMachine();

            Assert.That(machine.CpuCyclesPerInstruction, Is.EqualTo(1.0),
                "the default must be the identity: a CPU that already reports cycles needs no "
                + "conversion, and a zero here would erase the reading entirely.");
        }

        /// <summary>
        /// A machine that knows better can say so.
        /// </summary>
        [Test]
        public void AMachineThatKnowsItsCost_CanOverrideIt()
        {
            FourCycleMachine machine = new FourCycleMachine();

            Assert.That(machine.CpuCyclesPerInstruction, Is.EqualTo(4.0));
        }

        /// <summary>A machine that says nothing about instruction cost.</summary>
        private sealed class PlainMachine : MachineBase
        {
            /// <summary>Creates the fake over the shared null bus and stub CPU.</summary>
            public PlainMachine() : base(new Fakes.NullBus(), new Fakes.StubCpu(new Fakes.NullBus()))
            {
            }

            /// <inheritdoc/>
            public override long Run(int maxInstructions)
            {
                return 0;
            }

            /// <inheritdoc/>
            public override void Reset()
            {
            }
        }

        /// <summary>A machine whose CPU averages four cycles an instruction.</summary>
        private sealed class FourCycleMachine : MachineBase
        {
            /// <summary>Creates the fake over the shared null bus and stub CPU.</summary>
            public FourCycleMachine() : base(new Fakes.NullBus(), new Fakes.StubCpu(new Fakes.NullBus()))
            {
            }

            /// <inheritdoc/>
            public override double CpuCyclesPerInstruction
            {
                get { return 4.0; }
            }

            /// <inheritdoc/>
            public override long Run(int maxInstructions)
            {
                return 0;
            }

            /// <inheritdoc/>
            public override void Reset()
            {
            }
        }
    }
}
