//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using NUnit.Framework;

namespace RetroCore.CPU.Microcode.ND500UC.Tests
{
    /// <summary>
    /// When a DIVIDE's divisor read hits an unmapped page, does the REAL microcode divide by the
    /// zero it could not fetch, or does it stop the instruction?
    /// </summary>
    /// <remarks>
    /// <para><b>Why this test exists.</b> On the SINTRAN linkage-loader lane the emulator traps
    /// <c>DZ</c> at PSEG <c>0x1C78D</c>. Measured 2026-08-29, the divisor read at that instruction
    /// faulted <c>PFZ2</c> (zero second-level entry - the page was simply not resident) and
    /// returned zero, and <c>DIV</c> then divided by it. The claim under test is that <b>the DZ is
    /// spurious</b> - manufactured by our engine continuing an instruction it had already marked
    /// aborted, and never produced by the real machine at all.</para>
    /// <para><b>Why it must be measured and not reasoned.</b> That claim is currently derived from
    /// two things: a code comment saying this engine "does NOT unwind", and a count that 27 of 244
    /// instruction handlers check <c>InstructionAborted</c> (DIV is not one). Both are facts about
    /// OUR code. Neither is evidence about the hardware, and our functional decoder cannot be its
    /// own oracle. The microcode can answer directly, so it should.</para>
    /// <para><b>The discriminator.</b> The dividend is 100 and the divisor cell is on a page with
    /// no index entry, so the fetch cannot succeed:</para>
    /// <list type="bullet">
    /// <item>If the microcode behaves as our engine does, the divisor reads as 0, the divide is
    ///   by zero, and the answered record carries the DZ trap number.</item>
    /// <item>If the microcode stops the instruction at the fault, the record carries <c>46B</c>
    ///   (page fault), the quotient is never written, and restart P names the DIV itself so the
    ///   instruction re-runs once the page arrives.</item>
    /// </list>
    /// <para>These cannot be confused, and they need no interpretation of intermediate state.</para>
    /// <para><b>The sibling already in this suite.</b>
    /// <c>WriteProtectMilestoneTests.Real3Start_StoreToReadOnlyPage_ReadWorks_StoreAnswers44B</c>
    /// establishes the same shape for a protect violation - its assertions read "P (hw 14-15) =
    /// same - the store never completed". This asks whether a PAGE fault on a READ behaves the
    /// same way, which is the case the loader actually hits.</para>
    /// </remarks>
    [TestFixture]
    public class DivideOnFaultedOperandTests
    {
        private const int IdleLow = 0x120C;         // 011014B
        private const int IdleHigh = 0x1211;        // 011021B
        private const uint MsgBase = 0x40;

        private const ushort X5Cpu = 2;
        private const uint CtxBase = (uint)(X5Cpu + 1) * 0x100;

        private const uint ProgramBase = 0x600;     // physical program (IPROCC.PON = 0)

        // Classic MM tables, PSTBASE = 0 - identical layout to the milestone-6 translation tests
        // and to WriteProtectMilestoneTests, so any difference in outcome is the FAULT and not the
        // table setup.
        private const uint Ps = 1;
        private const uint DitPage = 2;
        private const uint Psn = 3;
        private const uint IndexPage = 1;

        /// <summary>A logical page WITH an index entry - proves the tables themselves work.</summary>
        private const uint MappedLaPage = 4;
        private const uint MappedPhysPage = 6;

        /// <summary>
        /// A logical page with NO index entry. Its second-level slot stays zero, which is exactly
        /// the <c>PFZ2</c> the loader hit - the ordinary "page not resident" case, not an exotic
        /// protection condition.
        /// </summary>
        private const uint UnmappedLaPage = 5;

        private const uint DividendValue = 100;

        /// <summary>Divisor address on the UNMAPPED page - the read that cannot complete.</summary>
        private const uint DivisorLa = UnmappedLaPage * 2048 + 0x20;    // logical 0x2820

        /// <summary>Trap numbers, ND-05.009.4. 46B = page fault; 44B = protect violation.</summary>
        private const ushort TrapnPageFault = 0x26;                     // 46B

        /// <summary>
        /// Boots to IDLE and stages a translated 3START with one mapped data page and one
        /// deliberately unmapped one.
        /// </summary>
        private static CpuND500UC ActivatedStart(byte[] program, out Nd3022Model nd3022, out ArrayMicroMemory mem)
        {
            CpuND500UC cpu = new CpuND500UC(TestImage.LoadStore());
            cpu.Reset();
            nd3022 = new Nd3022Model();
            cpu.IoSink = nd3022;

            Assert.That(cpu.RunUntil(IdleLow, IdleHigh, 200), Is.True, "init path must reach IDLE first");
            cpu.Run(10);

            mem = new ArrayMicroMemory(16 * 1024);
            cpu.Memory = mem;

            mem.Write(Ps * 2, 2, DitPage);                  // PST[1] = direct -> DIT page
            mem.Write(Psn * 2, 2, 0x4000u | IndexPage);     // PST[3] = single-index
            // DIT dom 0, DATA cap seg 0: PSN with WPM set - writes ARE permitted, so nothing here
            // can be mistaken for the write-protect case.
            mem.Write(DitPage * 2048 + 64, 2, 0x8000u | Psn);
            // ONLY the mapped page gets an index entry. UnmappedLaPage is left at zero on purpose.
            mem.Write(IndexPage * 2048 + MappedLaPage * 2, 2, MappedPhysPage);

            mem.Write(CtxBase + 0, 4, ProgramBase);         // slot 1: P
            mem.Write(CtxBase + 16, 4, DividendValue);      // slot 5: X#0 = W1 = the dividend
            mem.Write(CtxBase + 4 * 18, 4, (MmsChannel.ProccPon << 16) | Ps);   // AL#17: data paging on
            mem.Write(CtxBase + 4 * 23, 4, 0);              // AM#15 main domain
            mem.Write(CtxBase + 4 * 24, 4, 0);              // AM#14 alternative domain

            for (uint i = 0; i < program.Length; i++)
            {
                mem.Bytes[ProgramBase + i] = program[i];
            }

            ushort[] m = nd3022.Nd100Memory;
            m[MsgBase + 0] = 0xFFFF;
            m[MsgBase + 1] = 0xFFFF;
            m[MsgBase + 2] = 1;                     // N5STA = 1
            m[MsgBase + 4] = X5Cpu;
            m[MsgBase + 6] = 0x13;                  // MICFU = 23B 3START
            for (uint i = 7; i < 32; i++)
            {
                m[MsgBase + i] = 0;
            }

            nd3022.Activate(MsgBase);
            cpu.Regs.S2 = 1u << 5;
            return cpu;
        }

        private static void RunToIdle(CpuND500UC cpu)
        {
            const int ActivateEntry = 0xF78;        // 007570B
            bool reached = false;
            for (int i = 0; i < 20 && !reached; i++)
            {
                cpu.Tick();
                reached = cpu.State.Mpc == ActivateEntry;
            }
            Assert.That(reached, Is.True, "activate never dispatched");
            Assert.That(cpu.RunUntil(IdleLow, IdleHigh, 20000), Is.True,
                $"must run back to IDLE; parked at CS {Convert.ToString(cpu.State.Mpc, 8)}B");
        }

        /// <summary>
        /// THE MEASUREMENT: <c>w1 / $0x2820</c> where logical page 5 has no index entry.
        /// </summary>
        [Test]
        public void Real3Start_DivisorReadPageFaults_AnswersPageFault_NotDivideByZero()
        {
            // 0x78 0xE1 <4-byte absolute> - the loader's own opcode and operand byte. The mode is
            // pinned on this same microcode by DivOperandModeOracleTests: the divisor IS the word
            // at the absolute address, so this instruction must FETCH that word to proceed.
            byte[] program =
            {
                0x78, 0xE1, 0x00, 0x00, 0x28, 0x20,     // w1 / $0x2820  (page 5 - NOT MAPPED)
                0x00,
            };
            CpuND500UC cpu = ActivatedStart(program, out Nd3022Model nd3022, out ArrayMicroMemory mem);
            RunToIdle(cpu);

            ushort[] m = nd3022.Nd100Memory;
            ushort trapn = m[MsgBase + 14];
            uint restartP = ((uint)m[MsgBase + 10] << 16) | m[MsgBase + 11];
            uint stoppedP = ((uint)m[MsgBase + 12] << 16) | m[MsgBase + 13];

            // Print BEFORE asserting, so a failing run still reports what the microcode actually
            // did rather than only that it disagreed.
            TestContext.Out.WriteLine($"TRAPN   = 0x{trapn:X2} ({Convert.ToString(trapn, 8)}B)");
            TestContext.Out.WriteLine($"restart P = 0x{restartP:X8}  P = 0x{stoppedP:X8}  (DIV is at 0x{ProgramBase:X8})");
            TestContext.Out.WriteLine($"W1 = 0x{cpu.Regs.X[0]:X8} (seeded {DividendValue})");
            TestContext.Out.WriteLine($"N5STA = {m[MsgBase + 2]}  STOPR = {m[MsgBase + 9]}");

            Assert.That(m[MsgBase + 2], Is.EqualTo((ushort)3), "N5STA = 3 - answered in place");
            Assert.That(m[MsgBase + 9], Is.EqualTo((ushort)2), "STOPR = 2 (TRAPCODE)");

            // THE DISCRIMINATOR. A page fault means the instruction stopped at the failed fetch.
            Assert.That(trapn, Is.EqualTo(TrapnPageFault),
                $"the divisor fetch must answer 46B (page fault), not divide by what it could not read"
                + $" - got {Convert.ToString(trapn, 8)}B");

            // The instruction must be RESTARTABLE: both P slots name the DIV itself, exactly as the
            // protect-violation sibling asserts for its store.
            Assert.That(restartP, Is.EqualTo(ProgramBase), "restart P = the DIV's own start");
            Assert.That(stoppedP, Is.EqualTo(ProgramBase), "P = same - the DIV never completed");

            // And no quotient was produced. 100/0 would not leave the dividend intact.
            Assert.That(cpu.Regs.X[0], Is.EqualTo(DividendValue),
                "W1 untouched - the divide never ran, so nothing was written back");
        }
    }
}
