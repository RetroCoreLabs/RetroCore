//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs - https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.IO;
using NUnit.Framework;

namespace RetroCore.CPU.Microcode.ND5000UC.Tests
{
    /// <summary>
    /// Executes the REAL B30 memory-management fault path for an L1 page-table entry that
    /// reads back as zero, and records where control goes and what it writes.
    /// </summary>
    /// <remarks>
    /// <para><b>Why this test exists</b></para>
    /// On the ND500 lane the linkage loader takes the same PS_ADI L1 page fault 88 times:
    /// segment 22, psn 12, L1 index 2, entry reads 0. The L1 table itself is fine - indices
    /// 0 and 1 hold live L2 pages - and the faulting address is 1,537 bytes before the end
    /// of the DSEG belonging to that same program, which the pack registers as 1067 pages
    /// while only 1024 are mapped. Every fault produces a real MON 377B round trip that
    /// real SINTRAN answers without extending the mapping.
    /// <para>
    /// The open question is what a page-in request is SUPPOSED to contain. Rather than
    /// derive it, ask the microcode - it is executable and it is the authority.
    /// </para>
    /// <para><b>The dispatch (octal, from MICRO-5800-B30.LABE)</b></para>
    ///  - <c>013016 MMS_SIX0</c> segment index zero, to 013044.
    ///  - <c>013031 MMS_PST0</c> PST entry zero, to 013042 then 013044.
    ///  - <c>013032 MMS_PSIX</c> and <c>013033 MMS_PST</c>, to 013044.
    ///  - <c>013035 MMS_LIX</c> L-index - THIS IS OUR LIVE CASE - to 013044.
    ///  - <c>013017</c> and <c>013024-013030</c> to PROTVIOL 013036.
    ///  - <c>013021-013023</c> to MMS_ERROR 013102.
    /// <para>
    /// The information chain is 013044 to PF_NORM 013051 to PF_PS 013055 / PF_PS_DATA
    /// 013062 / PF_PS_DOM 013064 to PF_PS_LA 013065 to PF_INFO_OK 013101 to TRAP_PGF0
    /// 013430.
    /// </para>
    /// <para><b>Why this is run and not read</b></para>
    /// The chain selects its destination slots with MARG/RFA1, and MARG is precisely the
    /// field <c>MICRO-5800-B30.md</c> mis-renders - the generator splits the overlapping
    /// 8-bit immediate. Executing the microcode decodes the raw word, so the recorded slots
    /// are the real ones.
    /// <para>
    /// The two runs are a CONTROL, not repetition. 013044 and 013045 mask SC14 with
    /// 0o30000000000 and XOR it, and 013046 branches on the result under the B30 one-word
    /// condition delay. Two seeds that reach the same destination would mean the routine
    /// never discriminated, and the run would describe our seeding rather than the machine.
    /// </para>
    /// </remarks>
    [TestFixture]
    public class MmsPageFaultPathTests
    {
        /// <summary>MMS_LIX (octal 013035) - the L-index arm, our live fault.</summary>
        private const int MmsLixAddress = 0x161D;

        /// <summary>MMS_SIX0 (octal 013044) - where every page-fault arm converges.</summary>
        private const int MmsSix0Address = 0x1624;

        /// <summary>PF_NORM (octal 013051).</summary>
        private const int PfNormAddress = 0x1629;

        /// <summary>PF_PS (octal 013055) - the present-segment arm that builds the full field set.</summary>
        private const int PfPsAddress = 0x162D;

        /// <summary>PF_PS_DATA (octal 013062) - the data-side arm of PF_PS.</summary>
        private const int PfPsDataAddress = 0x1632;

        /// <summary>PF_PS_DOM (octal 013064) - the own-domain arm.</summary>
        private const int PfPsDomAddress = 0x1634;

        /// <summary>PF_PS_LA (octal 013065) - where the logical address is assembled.</summary>
        private const int PfPsLaAddress = 0x1635;

        /// <summary>PF_INFO_OK (octal 013101) - the join before the trap.</summary>
        private const int PfInfoOkAddress = 0x1641;

        /// <summary>TRAP_PGF0 (octal 013430) - the page-fault trap proper.</summary>
        private const int TrapPgf0Address = 0x1718;

        /// <summary>PROTVIOL (octal 013036) - the other classification, must not be reached.</summary>
        private const int ProtviolAddress = 0x161E;

        /// <summary>MMS_ERROR (octal 013102) - the hard-error classification.</summary>
        private const int MmsErrorAddress = 0x1642;

        /// <summary>SC14 is Wrf[23] in A/B-operand encoding order (20-23 = SC11-SC14).</summary>
        private const int Sc14Index = 23;

        /// <summary>SC7 is Wrf[18] in A/B-operand encoding order (16-19 = SC5/SC6/SC7/SC10).</summary>
        private const int Sc7Index = 18;

        /// <summary>
        /// The SC14 seed that drives the PF_PS branch, read off the raw microwords.
        /// </summary>
        /// <remarks>
        /// <c>013051</c> masks SC14 with <c>0o03700000000</c> = <c>0x1F000000</c> into SC5,
        /// <c>013052</c> XORs that with <c>0o00600000000</c> = <c>0x06000000</c>, and
        /// <c>013053</c> branches to PF_PS on the zero flag - which, under the B30 one-word
        /// condition delay, is the flag the XOR at 013052 left. So the branch is taken exactly
        /// when <c>SC14 AND 0x1F000000</c> equals <c>0x06000000</c>. Bits 31:30 must also be
        /// clear or 013046 leaves for the direct arm before PF_NORM is ever reached.
        /// </remarks>
        private const uint PfPsSeed = 0x06000000u;

        /// <summary>
        /// Runs the L-index arm with the two SC14 seeds the routine discriminates on and
        /// reports the CS path plus every memory access.
        /// </summary>
        [Test]
        public void MmsLix_ZeroL1Entry_WhatDoesTheMicrocodeBuildAndWhereDoesItGo()
        {
            PathResult withBits = RunArm(MmsLixAddress, 0xC0000000u, "SC14 bits 31:30 SET");
            PathResult without = RunArm(MmsLixAddress, 0x00000000u, "SC14 bits 31:30 CLEAR");

            // THE CONTROL, ON THE RIGHT QUANTITY. An earlier version compared the FINAL Mpc,
            // which cannot work here: both arms of the branch converge on TRAP_PGF0 by design,
            // so a routine that discriminates perfectly still ends at one address. It printed
            // "did not discriminate" while PF_NORM was plainly visited by one seed and not the
            // other. Compare the PATHS - that is where the branch shows.
            bool differentPaths = !withBits.Visited.SetEquals(without.Visited);
            TestContext.Out.WriteLine(differentPaths
                ? "discriminated: YES - the two seeds walked different CS paths"
                : "discriminated: NO - identical paths, so this run describes the seeding "
                  + "and not the routine");
            Assert.That(differentPaths, Is.True,
                "the two SC14 seeds must take different paths through 013044-013046, or the "
                + "branch under test was never exercised and nothing recorded here is evidence "
                + "about the routine.");

            // An L1 entry of zero is a PAGE FAULT on this machine, not a protection violation
            // and not a hard error. Reaching either of those would mean the dispatch table has
            // been read wrongly.
            Assert.That(withBits.Visited.Contains(ProtviolAddress), Is.False,
                "MMS_LIX must not reach PROTVIOL (013036) - that is a different dispatch arm");
            Assert.That(withBits.Visited.Contains(MmsErrorAddress), Is.False,
                "MMS_LIX must not reach MMS_ERROR (013102) - a zero L1 entry is a fault, not an error");

            bool builtInfo = withBits.Visited.Contains(PfInfoOkAddress)
                          || without.Visited.Contains(PfInfoOkAddress);
            Assert.That(builtInfo, Is.True,
                "neither seed reached PF_INFO_OK (013101). Either the entry state is wrong or "
                + "the chain leaves earlier than the listing suggests - both are findings, and "
                + "the recorded CS path says which.");
        }

        /// <summary>
        /// Drives the PF_PS branch - the arm that assembles the FULL fault-information set -
        /// and records which slots it writes and which sub-arm each SC7 seed takes.
        /// </summary>
        /// <remarks>
        /// The other test's two seeds both skipped this chain: the SET seed leaves at 013047
        /// for the direct arm, and the CLEAR seed falls through 013054 straight to the join.
        /// Neither ever wrote the slot at <c>MARG=037</c>, which is where PF_PS_LA puts the
        /// assembled logical address. This seeds SC14 so 013053 actually takes the branch.
        /// <para>
        /// SC7 is seeded both ways because 013057 branches on the flags 013056 left, and 013056
        /// does nothing but run SC7 through the ALU - so SC7 is the discriminator between the
        /// <c>IMM</c> (instruction-side) and <c>DMM</c> (data-side) arms. Running only one value
        /// would record one arm and say nothing about the choice.
        /// </para>
        /// </remarks>
        [Test]
        public void PfPs_WhichSlotsDoesTheFullFaultInformationChainWrite()
        {
            PathResult sc7Zero = RunArm(MmsLixAddress, PfPsSeed, 0u, "PF_PS seed, SC7 = 0");
            PathResult sc7Set = RunArm(MmsLixAddress, PfPsSeed, 1u, "PF_PS seed, SC7 = 1");

            // The whole point of the seed. If PF_PS was not entered the run measured the same
            // fall-through as before and none of the slot numbers below mean anything.
            bool entered = sc7Zero.Visited.Contains(PfPsAddress) || sc7Set.Visited.Contains(PfPsAddress);
            Assert.That(entered, Is.True,
                "neither seed entered PF_PS (013055), so the 013051-013053 gate was read wrongly "
                + "and this run says nothing about the fault-information fields.");

            // The same control as the other test, on the same quantity: two SC7 seeds that walk
            // identical paths would mean 013057 never discriminated.
            bool differentPaths = !sc7Zero.Visited.SetEquals(sc7Set.Visited);
            TestContext.Out.WriteLine(differentPaths
                ? "SC7 discriminated: YES - the instruction-side and data-side arms differ"
                : "SC7 discriminated: NO - identical paths, so 013057 did not branch on SC7");
        }

        /// <summary>One run of a dispatch arm: where it went and what it touched.</summary>
        private sealed class PathResult
        {
            /// <summary>Microprogram counter when the run stopped.</summary>
            public int FinalMpc;

            /// <summary>Every CS address executed, for the reach tests.</summary>
            public HashSet<int> Visited = new HashSet<int>();

            /// <summary>Recorded memory writes, each tagged with the issuing CS address.</summary>
            public List<string> Writes = new List<string>();

            /// <summary>
            /// Recorded REGISTER-FILE changes, each tagged with the CS address that made it.
            /// </summary>
            /// <remarks>
            /// MEASURED 2026-08-28, and it is why this exists: the first version of this test
            /// recorded only guest memory and reported ZERO writes and ZERO reads for the whole
            /// path. That is correct and useless - the fault-information chain writes through
            /// <c>D,RFA1</c> and <c>D,RF1</c>, i.e. into the scratch register file, so a
            /// memory-only recorder cannot see any of the fields it was built to find. The
            /// empty log looked exactly like "the routine does nothing".
            /// </remarks>
            public List<string> RegWrites = new List<string>();
        }

        private static PathResult RunArm(int entry, uint sc14, string label)
        {
            return RunArm(entry, sc14, 0u, label);
        }

        private static PathResult RunArm(int entry, uint sc14, uint sc7, string label)
        {
            PathResult r = new PathResult();

            CpuND5000UC cpu = new CpuND5000UC();
            cpu.Cs.LoadImage(Path.Combine(
                TestContext.CurrentContext.TestDirectory, "MC", "MICRO-5800-B30.DATA"));

            ArrayMicroMemory inner = new ArrayMicroMemory(256 * 1024);
            RecordingMemory rec = new RecordingMemory(inner, cpu, r.Writes);
            rec.RecordReads = true;
            cpu.Memory = rec;

            cpu.Regs.Wrf[Sc14Index] = sc14;
            cpu.State.Mpc = (ushort)entry;

            // Snapshot of the scratch register file, diffed after every tick so each change
            // is attributed to the microword that made it. The register file IS where this
            // routine builds the fault information (D,RFA1 selects the slot, D,RF1 writes
            // it), so this - not the memory recorder - is the instrument that can see the
            // answer.
            // POISON THE REGISTER FILE FIRST. A diff cannot see a write of the value that is
            // already there, and both the file and this stub machine start at zero - so a
            // chain that dutifully writes zeros into its fault-information slots produces an
            // EMPTY diff that reads exactly like "the routine wrote nothing". Measured: that
            // is what the first register-recording run reported. With a poison value in every
            // cell, any write at all shows up, and the SLOT NUMBERS become readable - which
            // is the whole point, since those slots are chosen by MARG and MARG is the field
            // the rendered listing mis-renders.
            const uint Poison = 0xDEADBEEF;
            for (int i = 0; i < cpu.Regs.Srf.Length; i++) cpu.Regs.Srf[i] = Poison;

            // SC14 is seeded AFTER the poison, or the poison would overwrite the input.
            cpu.Regs.Wrf[Sc14Index] = sc14;
            cpu.Regs.Wrf[Sc7Index] = sc7;

            uint[] srfBefore = new uint[cpu.Regs.Srf.Length];
            Array.Copy(cpu.Regs.Srf, srfBefore, srfBefore.Length);

            string? stopped = null;
            try
            {
                for (int tick = 0; tick < 4000; tick++)
                {
                    int atMpc = cpu.State.Mpc;
                    r.Visited.Add(atMpc);
                    cpu.Tick();

                    for (int i = 0; i < srfBefore.Length; i++)
                    {
                        if (cpu.Regs.Srf[i] == srfBefore[i]) continue;
                        r.RegWrites.Add(
                            "CS " + Convert.ToString(atMpc, 8)
                            + ": SRF[0o" + Convert.ToString(i, 8) + "] "
                            + srfBefore[i].ToString("X8") + " -> " + cpu.Regs.Srf[i].ToString("X8"));
                        srfBefore[i] = cpu.Regs.Srf[i];
                    }

                    if (cpu.State.Mpc == TrapPgf0Address)
                    {
                        r.Visited.Add(TrapPgf0Address);
                        break;
                    }
                }
            }
            catch (Exception ex)
            {
                // An unimplemented microword is the finding, not a test bug: its mnemonic
                // names the next thing to implement, and where it stopped bounds how much of
                // the path below was actually measured.
                stopped = ex.GetType().Name + ": " + ex.Message;
            }

            r.FinalMpc = cpu.State.Mpc;

            TestContext.Out.WriteLine("=== MMS_LIX, " + label + " (SC14=0x" + sc14.ToString("X8")
                + " SC7=0x" + sc7.ToString("X8") + ") ===");
            TestContext.Out.WriteLine("final Mpc = " + Convert.ToString(r.FinalMpc, 8) + " (octal)");
            if (stopped != null) TestContext.Out.WriteLine("microcode stopped: " + stopped);
            TestContext.Out.WriteLine(
                "reached: MMS_SIX0=" + r.Visited.Contains(MmsSix0Address)
                + " PF_NORM=" + r.Visited.Contains(PfNormAddress)
                + " PF_INFO_OK=" + r.Visited.Contains(PfInfoOkAddress)
                + " TRAP_PGF0=" + r.Visited.Contains(TrapPgf0Address)
                + " PROTVIOL=" + r.Visited.Contains(ProtviolAddress)
                + " MMS_ERROR=" + r.Visited.Contains(MmsErrorAddress));
            TestContext.Out.WriteLine(
                "PF_PS chain: PF_PS=" + r.Visited.Contains(PfPsAddress)
                + " PF_PS_DATA=" + r.Visited.Contains(PfPsDataAddress)
                + " PF_PS_DOM=" + r.Visited.Contains(PfPsDomAddress)
                + " PF_PS_LA=" + r.Visited.Contains(PfPsLaAddress));
            TestContext.Out.WriteLine("--- " + r.RegWrites.Count + " register-file changes ---");
            for (int i = 0; i < r.RegWrites.Count; i++) TestContext.Out.WriteLine("RF: " + r.RegWrites[i]);
            TestContext.Out.WriteLine("--- " + r.Writes.Count + " memory writes ---");
            for (int i = 0; i < r.Writes.Count; i++) TestContext.Out.WriteLine("W: " + r.Writes[i]);
            TestContext.Out.WriteLine("--- " + rec.Reads.Count + " memory reads ---");
            for (int i = 0; i < rec.Reads.Count && i < 60; i++) TestContext.Out.WriteLine("R: " + rec.Reads[i]);

            return r;
        }
    }
}
