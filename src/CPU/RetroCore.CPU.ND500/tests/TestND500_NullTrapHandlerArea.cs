//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs - https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.CPU.ND500;
using NUnit.Framework;

namespace RetroCore.CPU.ND500.Tests
{
    /// <summary>
    /// A THA of zero means the domain has NO trap handler vector - it must not be read as a
    /// vector table sitting at address 0.
    /// </summary>
    /// <remarks>
    /// <para><b>The failure this comes from</b></para>
    /// MEASURED 2026-08-28 on the classic 3022 lane, running LINKAGE-LOAD-H02 under real SINTRAN.
    /// The program printed its banner, then:
    /// <code>
    /// DOUBLE FAULT: PV at PC=0xB001C78D addr=0x00000030 raised while fetching the THA vector
    /// for trap 12 (0o14). THA=0x00000000
    /// </code>
    /// Trap 12 is DZ, an ignorable trap, and 0 + 4*12 = 0x30. The dispatch read low memory,
    /// took a protection violation on it, and that fault arrived while the first was still being
    /// dispatched - a double fault, and the end of the run.
    /// <para><b>Why the guard belongs in GetTrapHandlerAddress</b></para>
    /// The non-ignorable dispatch path already refuses a zero THA (its condition includes
    /// <c>regs.THA != 0</c>); the ignorable path and the domain-propagation path do not. Three
    /// call sites, one rule, and two copies of it missing is exactly how they came to disagree.
    /// <para><b>What this test does NOT claim</b></para>
    /// It does not claim a zero THA is a defect. An earlier version of this remark said it was -
    /// that we read THA from a context slot the microcode never touches - and carving the classic
    /// store refuted it: THA is register AL#7, saved at 010411 and restored at 010451, both at
    /// ctx+0x58, the slot we read. A zero THA there means the process genuinely has no trap
    /// handler area, which the machine has a trap number for (T_THM, 45B). This test locks the
    /// machine's response to a missing vector, and that response is correct rather than a
    /// workaround.
    /// </remarks>
    [TestFixture]
    [Category("ND500")]
    [Category("Trap")]
    public class TestND500_NullTrapHandlerArea : ND500InstructionTestBase
    {
        /// <summary>An address that is NOT mapped under CreateMinimalConfig (segment 22).</summary>
        private const uint UnmappedTha = 0xB0001628;

        /// <summary>DZ, divide by zero - the trap the live failure dispatched.</summary>
        private const int DivideByZeroTrap = 12;

        /// <summary>
        /// Shared fixture state: translation on, demand segments off.
        /// </summary>
        /// <remarks>
        /// Named distinctly rather than [SetUp] so it cannot silently override or be overridden by
        /// the base fixture's own setup - each test calls it as its first line, which also keeps
        /// the preconditions visible at the place they matter.
        /// </remarks>
        private void ArmTranslation()
        {
            cpu.ApplyMMUConfiguration(MMUConfiguration.CreateMinimalConfig());
            // Only the DATA MMU: the vector fetch is a data read. See the sibling double-fault
            // fixture for why enabling it explicitly is required rather than implied by the config.
            cpu.EnableDataMMU();
            // Without this, domain 0 segments 1..30 are demand-allocated and nothing can fail to
            // translate - the negative control below would be inert.
            cpu.DemandSegments = false;
        }

        [Test]
        public void ZeroTrapHandlerArea_ReportsNoHandler_WithoutReadingMemory()
        {
            ArmTranslation();
            regs.THA = 0;

            // FIXTURE PRECONDITION, and it is not redundant. The base fixture captures `regs` in
            // its own [SetUp]; if anything in ArmTranslation replaced the CPU's register object,
            // the line above would write to a detached copy and the guard under test would read a
            // different THA. Prove the value the CODE will see, not the one the test just set.
            Assert.That(cpu.Registers.THA, Is.EqualTo(0u),
                $"FIXTURE BROKEN: wrote regs.THA=0x{regs.THA:X8} but the CPU reads "
                + $"cpu.Registers.THA=0x{cpu.Registers.THA:X8} - the two are different objects.");

            uint handler = cpu.GetTrapHandlerAddress(0, DivideByZeroTrap);

            Assert.That(handler, Is.EqualTo(0u),
                "a zero THA means the domain has no trap handler vector, so the answer must be "
                + "'no handler' - not whatever happens to sit at 0x30");

            // THE POINT: no memory was touched, so nothing could fault while faulting.
            Assert.That(cpu.LastDoubleFault, Is.Null,
                "reading a vector out of a null THA is what produced the LINKAGE-LOAD-H02 double "
                + "fault. Answering 'no handler' must not touch memory at all.");
        }

        /// <summary>
        /// NEGATIVE CONTROL - the guard must discriminate, not short-circuit everything.
        /// </summary>
        /// <remarks>
        /// Without this, an implementation that returned 0 unconditionally would pass the test
        /// above and would silently disable trap dispatch for every domain in the emulator. The
        /// same call with a NON-zero THA must still go to memory - proved here by pointing it at
        /// an address that cannot translate, so the attempt is visible as a fault instead of
        /// needing a mapped table to be built.
        /// </remarks>
        [Test]
        public void NonZeroTrapHandlerArea_StillReadsTheVector()
        {
            ArmTranslation();

            Assert.That(cpu.TryTranslateDataForInspection(UnmappedTha, out uint _), Is.False,
                $"FIXTURE BROKEN, not the code under test: THA 0x{UnmappedTha:X8} must be unmapped "
                + "under CreateMinimalConfig, or the read below succeeds quietly and this control "
                + "proves nothing about whether the vector was fetched.");

            regs.THA = UnmappedTha;

            // The read is attempted, faults, and the CPU records it. WHICH of those it does is not
            // this test's business - that an attempt happened at all is.
            try
            {
                cpu.GetTrapHandlerAddress(0, DivideByZeroTrap);
            }
            catch (CPUException)
            {
                // A fatal classification may throw on the way out; the attempt is what matters.
            }

            Assert.That(cpu.LastPageFault != null || cpu.LastProtectionViolation != null, Is.True,
                "with a NON-zero THA the vector fetch must still reach memory. If this passes only "
                + "because the method returned 0 without trying, the guard is unconditional and "
                + "trap dispatch is dead everywhere.");
        }
    }
}
