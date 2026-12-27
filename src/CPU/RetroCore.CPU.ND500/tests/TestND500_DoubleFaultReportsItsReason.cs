//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs - https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.CPU.Base; using RetroCore.CPU.Base.Registers; using RetroCore.Abstractions; using RetroCore.Abstractions.Bus; using RetroCore.Debugger.Abstractions; using RetroCore.Debugger.Symbols; using RetroCore.CPU.ND100.OldFramework.CPU;   // StopMode
using RetroCore.CPU.ND500;
using NUnit.Framework;

namespace RetroCore.CPU.ND500.Tests
{
    /// <summary>
    /// A DOUBLE FAULT must say why it stopped, like every other stop path.
    /// </summary>
    /// <remarks>
    /// <para><b>What went wrong</b></para>
    /// <c>RaiseTrap</c>'s double-fault arm used to do a bare
    /// <c>regs.stopMode |= StopMode.CRASHED; return;</c> - setting the flag and returning WITHOUT
    /// calling <c>StopCpuWithReason</c>. That made a double fault the ONE stop class that never
    /// records <c>LastStopReason</c> or <c>LastFaultingPC</c> and never emits the
    /// "[ND-500] CPU STOPPED ... Reason:" pair, in any tool - the harnesses, the debugger, DAP.
    /// Its only account went to <c>Logger</c> at Error level, and NOTHING from Logger reaches a
    /// test harness or RetroCore's stdout (established by presence test).
    /// <para>
    /// The result was a CPU that had crashed with no managed exception, no dump and no stated
    /// reason - which is also exactly what a concurrent-build collision looks like from outside.
    /// Two independent producers of one signature, and this one was self-inflicted.
    /// </para>
    /// <para><b>Measured 2026-08-28</b></para>
    /// LINKAGE-LOAD-H02 under real SINTRAN ended <c>stopMode=CRASHED</c> having made 32 page-fault
    /// attempts against 31 posted records - the 32nd raised while the 31st was still dispatching -
    /// and no stop reason appeared anywhere in a 1.1 MB capture.
    /// <para><b>Why this asserts the REASON and not the flag</b></para>
    /// <c>stopMode</c> is a FLAGS field accumulated with <c>|=</c> and only ever cleared by
    /// assignment in ProcessControl, so the CRASHED bit is STICKY - a test asserting it could pass
    /// on a bit set earlier in the fixture's own life. <c>LastStopReason</c> and
    /// <c>LastFaultingPC</c> are written only by this event, so they are what date-stamps the
    /// assertion. Same lesson as asserting a resolved address rather than the data read through it.
    /// <para><b>How the condition is reproduced</b></para>
    /// The arm is NOT poked directly. Translation is turned on with the real
    /// <c>MMUConfiguration.CreateMinimalConfig()</c> (which maps domain 0 / segment 0 only), THA is
    /// pointed at an address that configuration does not map, and a trap is raised. Inside
    /// <c>RaiseTrap</c>, <c>GetTrapHandlerAddress</c> translates in order to fetch the vector, that
    /// read faults at <c>_trapDispatchDepth == 1</c>, and the re-entry IS the double fault.
    /// Fixture route supplied by the ND-500 session.
    /// </remarks>
    [TestFixture]
    [Category("ND500")]
    [Category("Trap")]
    public class TestND500_DoubleFaultReportsItsReason : ND500InstructionTestBase
    {
        /// <summary>THA pointed somewhere CreateMinimalConfig does not map (it maps segment 0).</summary>
        private const uint UnmappedTha = 0xB0001628;

        /// <summary>A value this path would never write, so "never written" is visible.</summary>
        private const uint PoisonPc = 0xDEADBEEF;

        [Test]
        public void DoubleFault_RecordsAStopReasonAndTheFaultingPc()
        {
            cpu.ApplyMMUConfiguration(MMUConfiguration.CreateMinimalConfig());

            // TURNING THE MMU ON IS A SEPARATE ACT FROM CONFIGURING IT.
            //
            // MMUConfiguration.MMUEnabled is NOT what enables translation - ApplyToCpu only LOGS
            // it ("MMU Enabled: True") and never calls EnableMMU/EnableDataMMU. The real switch is
            // the CPU's own dataMMUEnabled field, which the guest sets with DMON/DMOF. With it
            // clear, TranslateVirtualAddress returns the virtual address UNCHANGED
            // (CpuND500.MMU.cs:632) - every address "translates", nothing can ever fault, and this
            // whole fixture would be inert while its config said MMU Enabled: True.
            //
            // Only the DATA MMU is enabled, not the program MMU: the trap-vector fetch this test
            // needs to fail is GetTrapHandlerAddress's ReadVirtualMemory32(THA + trapNumber*4),
            // which is a data read. Leaving the program MMU alone keeps the fixture minimal.
            cpu.EnableDataMMU();

            // AND SWITCH OFF DEMAND SEGMENTS, or nothing in domain 0 can fail to translate.
            //
            // A zero DATA capability is normally NOT a fault here: CpuND500.MMU.cs demand-allocates
            // a backed segment for domain 0, segments 1..30, because SINTRAN and NDIX both touch
            // work-segments they never allocated (MON 422B GSWSP, the segment-29 u-area) and rely on
            // that. CreateMinimalConfig sets InitialDomain = 0, so CED = 0 and segment 22 is inside
            // that range - the vector fetch was being silently BACKED, translating fine, and no
            // double fault could ever occur.
            //
            // Segment 22 is kept rather than moved outside the range because it is the segment the
            // real failure used - LINKER-B01 and LINKAGE-LOAD-H02 both live at Seg[22]. Turning the
            // allocator off is the smaller, more honest change: it makes the unmapped segment stay
            // unmapped instead of picking an address chosen for being untouched by anything.
            cpu.DemandSegments = false;

            // The dispatch branch that can double-fault is guarded by
            //   TrapDispatchEnabled && locallyEnabled && regs.THA != 0 && !pcb.InsideTrapHandler
            // so all three reachable conditions have to hold or the trap takes the ordinary halt
            // path and this test would pass without ever entering the arm under test.
            cpu.TrapDispatch = true;
            regs.OTE1 = 0xFFFFFFFF;   // enable every locally-enablable trap; bits 8..0 are masked
            regs.OTE2 = 0xFFFFFFFF;   // off by RaiseTrap itself, which is fine - PGF is not one.
            regs.THA = UnmappedTha;

            // POSITIVE CONTROL ON THE FIXTURE ITSELF.
            //
            // The whole test rests on THA being UNMAPPED under the applied config, and that is a
            // property of CreateMinimalConfig (which maps domain 0 / segment 0) rather than of
            // anything this test controls. 0xB0001628 >> 27 = segment 22, so it is outside that
            // mapping today - but if the shared fixture is ever extended to map more segments,
            // this address silently becomes mapped, the vector fetch succeeds, no double fault
            // occurs, and the test would go quietly green while proving nothing.
            //
            // So PROVE the precondition instead of assuming it, using the inspection translate,
            // which reports failure rather than raising. A zero result from an instrument means
            // nothing until the instrument is shown able to produce a non-zero one - the lesson
            // this codebase keeps re-teaching.
            bool translated = cpu.TryTranslateDataForInspection(UnmappedTha, out uint _);
            Assert.That(translated, Is.False,
                $"FIXTURE BROKEN, not the code under test: THA 0x{UnmappedTha:X8} must be UNMAPPED "
                + "under CreateMinimalConfig for the trap-vector fetch to fault. It now translates, "
                + "so no double fault can occur and every assertion below would be vacuous. Pick an "
                + "address outside whatever the config maps.");

            cpu.Registers.LastStopReason = null;      // poison: a missing write must be visible
            cpu.Registers.LastFaultingPC = PoisonPc;

            const uint faultingPc = TEST_CODE_ADDRESS;

            // THE RECORDED PC IS THE **NESTED** TRAP'S TRAPPING P, AND IN THIS FIXTURE IT IS 0.
            //
            // Measured, and it corrected this test rather than the code. The arm hands
            // StopCpuWithReason the trapAddress of the trap IN FLIGHT WHEN THE DOUBLE FAULT WAS
            // DETECTED - here the protect violation on the vector fetch. TriggerProtectionViolation
            // reports against _currentInstructionAddress (the trapping P1, per ND-05.017.01 ch.6
            // STEP 2), NOT regs.PC, and nothing has executed in this fixture, so that address is
            // legitimately 0. Setting regs.PC does not change it and would only look like it should.
            //
            // So the assertion below checks that a location was RECORDED AT ALL - the poison value
            // is gone - rather than claiming a specific address the fixture cannot honestly produce.
            // _currentInstructionAddress is private and stays private: widening production API to
            // decorate a test assertion would be the test damaging the code it checks.

            // A page fault is the trap the live failure used. RaiseTrap will try to dispatch it,
            // translate THA + 4*trapnum to fetch the vector, fault on that read, and re-enter.
            try
            {
                cpu.RaiseTrap(CpuND500.TrapCondition.PGF, faultingPc, 0x00001000, "double-fault fixture");
            }
            catch (CPUException)
            {
                // A fatal classification may still throw on the way out; the recorded state below
                // is what this test is about, and it is written before any throw.
            }

            Assert.That(cpu.LastDoubleFault, Is.Not.Null,
                "the double-fault arm was never reached - THA must be unmapped UNDER THE APPLIED "
                + "MMU CONFIG and trap dispatch must be enabled, or RaiseTrap takes the ordinary "
                + "halt path and this test proves nothing about double faults");

            Assert.That(cpu.LastDoubleFault, Does.Contain("DOUBLE FAULT"),
                "LastDoubleFault should name the condition");

            // THE POINT OF THE TEST. Before the fix these were never written on this path.
            //
            // REPORTED TOGETHER, not one-at-a-time. NUnit stops at the first bare failing Assert,
            // so a broken build would only ever show ONE of the two discriminators and the other
            // would be untested-by-omission on every red run. Assert.Multiple runs all of them and
            // reports every failure, which is what makes the red run evidence about both.
            // Read ONCE and null-coalesce for the substring check. Does.Contain THROWS
            // ArgumentException on a null actual, and a throw inside Assert.Multiple ABORTS the
            // block instead of collecting - so on a broken build the substring assertion killed
            // the run before the LastFaultingPC discriminator was ever evaluated, which is the
            // exact untested-by-omission this block exists to prevent. Measured on the red run.
            string reason = cpu.Registers.LastStopReason;

            Assert.Multiple(() =>
            {
                Assert.That(reason, Is.Not.Null,
                    "a double fault must record WHY the CPU stopped. A bare `stopMode |= CRASHED` "
                    + "leaves every tool - harness, debugger, DAP - with a crashed CPU and no reason.");

                Assert.That(reason ?? string.Empty, Does.Contain("DOUBLE FAULT"),
                    "the recorded stop reason must be the double-fault account, not a generic string");

                Assert.That(cpu.Registers.LastFaultingPC, Is.Not.EqualTo(PoisonPc),
                    $"LastFaultingPC still holds the poison 0x{PoisonPc:X8}, so this path recorded NO "
                    + "location at all. See the note above for why the value itself is 0 here and why "
                    + "that is correct rather than a second defect.");

                // WHICH TRAP WAS BEING DELIVERED - not which one was raised.
                //
                // These are two different traps and only the outer one is diagnostic. The inner
                // one is PGF in every double fault of this shape, because an unmapped vector cell
                // is what a page fault IS; naming it tells a reader nothing they did not already
                // know from the word "double". 38 is 0o46, T_PGF, and it is the trap THIS fixture
                // asked to deliver.
                Assert.That(cpu.LastDoubleFault ?? string.Empty, Does.Contain("trap 38 (0o46)"),
                    "the message must name the trap whose vector fetch faulted, not only the trap "
                    + "that the fetch raised - otherwise every double fault of this class reads as "
                    + "the same undiagnostic PGF-inside-PGF");

                // THE GATE INPUT, WITH A VALUE THIS FIXTURE CONTROLS.
                //
                // Asserting merely that the words "local-trap-enable mask" appear would pass on a
                // format string with no data behind it. The fixture sets OTE1 = OTE2 = 0xFFFFFFFF
                // and leaves MTE at zero, so the OR is all ones and nothing else in the run could
                // produce that number. This is also WHY the fixture double-faults: with the mask
                // clear, the gate refuses and no vector is read.
                Assert.That(cpu.LastDoubleFault ?? string.Empty,
                    Does.Contain("local-trap-enable mask 0xFFFFFFFFFFFFFFFF"),
                    "the message must carry the ACTUAL (OTE | MTE) mask - it is the input that "
                    + "decides between reporting the fault to the ND-100 and reading a vector "
                    + "SINTRAN never installed");

                // Checked last and deliberately not relied on: the flag is sticky, so it is weak
                // evidence alone. The reason string is what could only come from this event.
                Assert.That(regs.stopMode.HasFlag(StopMode.CRASHED), Is.True,
                    "a double fault must still stop the CPU - the fix must not have changed that");
            });
        }
    }
}
