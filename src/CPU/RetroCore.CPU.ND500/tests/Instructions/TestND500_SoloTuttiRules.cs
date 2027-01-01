//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs - https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.CPU.ND500;
using NUnit.Framework;

namespace RetroCore.CPU.ND500.Tests.Instructions
{
    /// <summary>
    /// Regression tests for the four SOLO/TUTTI rules.
    /// </summary>
    /// <remarks>
    /// Every one of these was MISSING here until 2026-08-17, while PSD was being set and
    /// cleared - so the pair compiled, ran, and meant nothing. Ported from nd500x, which
    /// carries the same rules with the same reasoning:
    ///
    ///   1. On the ND-5000 a repeat SOLO must NOT trap immediately and must NOT restart the clock. On the ND-500 it is a switch error (002670B).
    ///      Solo.cs raised DT the moment unprivileged code executed SOLO inside an open
    ///      region - two instructions into a region ch.16.1 allows to run for 256.
    ///   2. The 256-cycle DT timeout must exist. ProcessSwitchTimeoutCounter was written
    ///      in two places and read in none.
    ///   3. DE must be raised ALONGSIDE a non-ignorable trap taken while PSD is set.
    ///   4. Ignorable traps must be suppressed while PSD is set.
    ///
    /// Sources are the manual (ch.16.1-16.2, ch.6.5.4) and the ND-5000 control store, not
    /// the other emulator: SOLO_0 at 004524 arms a modus bit with an OR, TUTTI clears it at
    /// 004536, and DEL_TRAP at 012540-012542 tests bit 4 then ORs in bit 31.
    ///
    /// SOLO is opcode 0xFE00 and TUTTI 0xFE01 - both bare two-byte opcodes, no operands.
    /// </remarks>
    [TestFixture]
    [Category("ND500")]
    [Category("Instructions")]
    [Category("Traps")]
    public class TestND500_SoloTuttiRules : ND500InstructionTestBase
    {
        private static readonly byte[] SOLO = { 0xFE, 0x00 };
        private static readonly byte[] TUTTI = { 0xFE, 0x01 };
        private static readonly byte[] NEG = { 0x90 };     // W1 NEG, and W1 is 0

        /// <summary>Run SOLO once at the standard test address, unprivileged.</summary>
        private void RunSolo() => Run(SOLO);

        private void Run(byte[] instruction)
        {
            WriteInstruction(TEST_CODE_ADDRESS, instruction);
            ExecuteInstruction(TEST_CODE_ADDRESS);
        }

        /// <summary>
        /// Run instructions until the region times out. There is no trap handler here (THA is 0), so the
        /// time-out, which is non-ignorable, stops the processor.
        /// </summary>
        private void RunUntilTimeOut(byte[] filler)
        {
            Assert.Throws<CPUException>(() =>
            {
                for (int i = 0; i < 300; i++)
                {
                    Run(filler);
                }
            }, "the region must time out, and a switch time-out is non-ignorable");
        }

        private void RunTutti()
        {
            WriteInstruction(TEST_CODE_ADDRESS, TUTTI);
            ExecuteInstruction(TEST_CODE_ADDRESS);
        }

        [Test]
        public void Solo_SetsPsd_AndTutti_ClearsIt()
        {
            regs.ST.PIA = false;              // unprivileged
            regs.ST.PSD = false;

            RunSolo();
            Assert.That(regs.ST.PSD, Is.True, "SOLO must set PSD (status bit 4)");

            RunTutti();
            Assert.That(regs.ST.PSD, Is.False, "TUTTI must clear PSD");
        }

        /// <summary>
        /// SOLO is NOT privileged, and neither is TUTTI. Ch.16.1's rule that unprivileged
        /// users may not run in SOLO for more than 256 cycles is dead text if unprivileged
        /// code cannot execute the pair at all, and the microcode has no privilege test.
        /// </summary>
        [Test]
        public void Solo_And_Tutti_AreNotPrivileged()
        {
            regs.ST.PIA = false;
            regs.ST.IIC = false;

            RunSolo();
            Assert.That(regs.ST.IIC, Is.False, "SOLO must not raise Illegal Instruction Code when unprivileged");

            RunTutti();
            Assert.That(regs.ST.IIC, Is.False, "TUTTI must not raise Illegal Instruction Code when unprivileged");
        }

        /// <summary>
        /// RULE 1. The bug: a nested SOLO raised DT immediately. It must not - the region is
        /// allowed 256 cycles however many SOLOs are executed inside it. ND-5000.
        /// </summary>
        [Test]
        public void RepeatSolo_DoesNotTrapImmediately()
        {
            cpu.Generation = RetroCore.CPU.ND500.Servicer.Nd500Generation.ND5000;
            regs.ST.PIA = false;
            regs.ST.PSD = false;
            regs.ST.DT = false;

            RunSolo();
            RunSolo();      // the repeat

            Assert.That(regs.ST.DT, Is.False,
                "a repeated SOLO must not raise DT on the spot - the timeout is what catches it");
            Assert.That(regs.ST.PSD, Is.True, "and the region is still open");
        }

        /// <summary>
        /// RULE 1 on the ND-500: the repeat is a switch error at once, bit 31, and the region stays open (002661B, 002662B, 002667B, 002670B).
        /// </summary>
        [Test]
        public void RepeatSolo_OnTheNd500_IsASwitchError()
        {
            regs.ST.PIA = false;
            RunSolo();
            Assert.Throws<CPUException>(() => RunSolo());

            Assert.That(regs.ST.DE, Is.True);
            Assert.That(regs.ST.DT, Is.False);
            Assert.That(regs.ST.PSD, Is.True);
        }

        /// <summary>
        /// RULE 1, second half, ND-5000. The repeat must not RESTART the clock either: if it did,
        /// unprivileged code could hold the process switch disabled forever by issuing SOLO
        /// every 200 instructions, which is precisely what ch.16.1 forbids. An OR is a level
        /// set and there is no counter reset anywhere in the microcode's SOLO path.
        /// </summary>
        [Test]
        public void RepeatSolo_DoesNotRestartTheClock()
        {
            cpu.Generation = RetroCore.CPU.ND500.Servicer.Nd500Generation.ND5000;
            regs.ST.PIA = false;
            regs.ST.PSD = false;
            regs.ST.DT = false;

            RunSolo();

            // Burn most of the allowance with TUTTI-free filler, then repeat SOLO.
            // NOOP-equivalent: re-executing SOLO is itself the filler here, so run the
            // region right up to the limit and check the repeat did not buy more time.
            RunUntilTimeOut(SOLO);

            Assert.That(regs.ST.DT, Is.True,
                "the region must still time out despite the repeats - the clock runs from the FIRST SOLO");
        }

        /// <summary>
        /// RULE 2. An unprivileged region that overruns 256 macroinstructions raises DT. PSD
        /// stays on until the ENTT of the handler (ND-500 011736B, ND-5000 014134B), so that the
        /// region is open again after RETT.
        /// </summary>
        [Test]
        public void UnprivilegedSoloRegion_TimesOutAfter256Cycles()
        {
            regs.ST.PIA = false;
            regs.ST.PSD = false;
            regs.ST.DT = false;

            RunSolo();

            // TUTTI would end the region, so the filler must be something else, and SOLO again
            // is an error on the ND-500 (see RepeatSolo tests). Any other instruction counts as a
            // macroinstruction, which is what the limit is measured in.
            RunUntilTimeOut(NEG);

            Assert.That(regs.ST.DT, Is.True, "DT must be raised once the region passes 256 cycles");
            Assert.That(regs.ST.PSD, Is.True, "ENTT of the handler clears PSD, not the time-out: the saved status has it");
        }

        /// <summary>
        /// RULE 2, the privileged exemption. A kernel sits in SOLO across context switches and
        /// interrupt entry for far longer than 256 instructions and must not trap for it.
        /// </summary>
        [Test]
        public void PrivilegedSoloRegion_NeverTimesOut()
        {
            regs.ST.PIA = true;               // privileged
            regs.ST.PSD = false;
            regs.ST.DT = false;

            RunSolo();
            for (int i = 0; i < 400; i++)
            {
                Run(NEG);
            }

            Assert.That(regs.ST.DT, Is.False, "a privileged SOLO region has no time limit");
            Assert.That(regs.ST.PSD, Is.True, "and stays open");
        }

        /// <summary>
        /// RULE 3. DE is raised ALONGSIDE the provoking trap, not instead of it: the bit
        /// records that the fault happened where the machine could not afford to switch.
        /// </summary>
        [Test]
        public void NonIgnorableTrapInsideSoloRegion_AlsoSetsDE()
        {
            regs.ST.PIA = false;
            regs.ST.PSD = true;               // inside a SOLO region
            regs.ST.DE = false;

            // PGF (page fault) is non-ignorable. Raise it directly rather than provoking a real
            // fault: this test is about the DE rule, not about the MMU.
            //
            // No trap handler is installed in this harness (THA is 0), so RaiseTrap takes its
            // halt path and throws - that is the "no handler installed" behaviour, not a
            // failure of the rule under test. The DE bit is set from the status word before any
            // of that, which is exactly what is asserted after.
            try
            {
                cpu.RaiseTrap(CpuND500.TrapCondition.PGF, TEST_CODE_ADDRESS, 0, "test");
            }
            catch (CPUException)
            {
            }

            Assert.That(regs.ST.DE, Is.True,
                "a non-ignorable trap taken while the process switch is disabled must also set DE");
        }

        /// <summary>
        /// RULE 3, the re-entry guard. DE is itself non-ignorable, so raising DE must not
        /// recurse into raising DE again.
        /// </summary>
        [Test]
        public void RaisingDEInsideSoloRegion_DoesNotRecurse()
        {
            regs.ST.PIA = false;
            regs.ST.PSD = true;

            // DE is non-ignorable and there is no handler here, so the processor stops with it. It
            // stops once, with DE and nothing else.
            CPUException stop = Assert.Throws<CPUException>(
                () => cpu.RaiseTrap(CpuND500.TrapCondition.DE, TEST_CODE_ADDRESS, 0, "test"));

            Assert.That(stop, Is.Not.Null);
            Assert.That(regs.ST.DE, Is.True);
            Assert.That(regs.ST.DT, Is.False, "DE must not re-trigger the DE rule on itself");
        }

        /// <summary>
        /// RULE 4. Ch.6.5.4: "Ignorable trap conditions are ignored in SOLO-TUTTI sequences
        /// regardless of enabling of these traps." The status bits still accumulate - the
        /// instructions set them - they simply must not DISPATCH until TUTTI, because a
        /// handler call is exactly the process switch SOLO exists to prevent.
        /// </summary>
        [Test]
        public void IgnorableTrapInsideSoloRegion_DoesNotDispatch()
        {
            regs.ST.PIA = false;
            regs.ST.PSD = true;               // inside a SOLO region
            regs.THA = 0x40000;               // a handler table exists

            // Overflow (O) is ignorable. Set the bit and run an instruction: the end-of-
            // instruction check must not vector anywhere while PSD is set.
            // SOLO again leaves O alone, and on the ND-5000 it is no error.
            cpu.Generation = RetroCore.CPU.ND500.Servicer.Nd500Generation.ND5000;
            regs.OTE1 = 1u << 9;
            regs.ST.O = true;
            RunSolo();

            Assert.That(regs.ST.PSD, Is.True, "still inside the region");
            Assert.That(regs.ST.O, Is.True, "the status bit accumulates - it is not cleared, just not dispatched");
            Assert.That(regs.PC, Is.Not.EqualTo(0x40000u),
                "execution must not have vectored to a trap handler while the process switch was disabled");
        }
    }
}
