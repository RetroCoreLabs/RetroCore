//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;
using RetroCore.CPU.Microcode.ND5000UC.OctobusStub;
using NUnit.Framework;

namespace RetroCore.CPU.Microcode.ND5000UC.Tests
{
    /// <summary>
    /// CALIBRATION: what does the REAL B30 microcode INIT actually compute for its mailbox
    /// extension-block base (srf[0x40F] = #CPUDF, srf 0o2017)?
    /// </summary>
    /// <remarks>
    /// <para>
    /// This test answers the "which base does the microword poll" question directly, by
    /// running INIT from the SAMSON reset vector (Mpc = 0) with the two control-store
    /// configuration constants patched to known values, then reading srf[0x40F] once the
    /// microcode parks in IDLE.
    /// </para>
    /// <para><b>The microcode, decoded from INIT_ADRP (CS 025646-025655, MICRO-5800-B30):</b></para>
    /// <list type="number">
    /// <item><description>025646 INIT_ADRP: push a call to ADR_#CPUDF (017367) - points DPA at
    ///   the #CPUDF SRF cell (srf 0o2017 = 0x40F), the store destination.</description></item>
    /// <item><description>025647: EXUC sneaks SAMSON_CPU (CS word 000025 LARG) into SC13.</description></item>
    /// <item><description>025650-025653: four <c>ALU,A+B,*2</c> steps compute
    ///   SC12 := SAMSON_CPU * 256 (each step is *4: SC13*4, *16, *64, *256). The last word
    ///   EXUC-sneaks START_MESS (CS word 000026 LARG) into SC13.</description></item>
    /// <item><description>025655: <c>RF2 := SC12 + SC13</c> = START_MESS + SAMSON_CPU*256,
    ///   stored into #CPUDF (srf[0x40F]).</description></item>
    /// </list>
    /// <para>
    /// So the base is a WINDOW BYTE OFFSET = <c>START_MESS + SAMSON_CPU*256</c>. START_MESS is
    /// the global-header offset (SINTRAN patches it before the ACCP burns the store); SAMSON_CPU
    /// is this CPU's ext-block index. This matches the carve
    /// <c>ext = X500DF + (cpu+1)*5EXTDFSIZE</c> when START_MESS is the patched header and
    /// SAMSON_CPU = the 1-based CPU number, and 5EXTDFSIZE = 0o200 = 256.
    /// </para>
    /// </remarks>
    [TestFixture]
    public class MailboxBaseInitCalibrationTests
    {
        /// <summary>IDLE mailbox-poll entry (octal 24670) - the boot end state.</summary>
        private const int IdleAddress = 0x29B8;

        // CS word octal 000026 = 0x16 (START_MESS), octal 000025 = 0x15 (SAMSON_CPU).
        // LARG is microword bits 31-0 (the low 32 bits of ControlStore.Lo).
        private const int StartMessWord = 0x16;
        private const int SamsonCpuWord = 0x15;

        /// <summary>
        /// Boots INIT with START_MESS and SAMSON_CPU patched to <paramref name="startMess"/> /
        /// <paramref name="samsonCpu"/> and returns the mailbox base the microcode computed into
        /// srf[0x40F]. Throws (via the assert) if INIT never reaches IDLE.
        /// </summary>
        private static uint RunInitAndReadBase(uint startMess, uint samsonCpu)
        {
            CpuND5000UC cpu = new CpuND5000UC();
            cpu.Cs.LoadImage(Path.Combine(
                TestContext.CurrentContext.TestDirectory, "MC", "MICRO-5800-B30.DATA"));

            // Patch the two configuration constants in place, preserving the upper control bits
            // of each microword and only rewriting the LARG (bits 31-0). WriteWord fires
            // OnWordWritten so the pre-decoded microword cache is invalidated.
            ulong startHi = cpu.Cs.Hi[StartMessWord];
            ulong startLo = (cpu.Cs.Lo[StartMessWord] & ~0xFFFFFFFFUL) | startMess;
            cpu.Cs.WriteWord(StartMessWord, startHi, startLo);

            ulong cpuHi = cpu.Cs.Hi[SamsonCpuWord];
            ulong cpuLo = (cpu.Cs.Lo[SamsonCpuWord] & ~0xFFFFFFFFUL) | samsonCpu;
            cpu.Cs.WriteWord(SamsonCpuWord, cpuHi, cpuLo);

            // 16 MB so a K-pack-class START_MESS (window offset ~0x7E6800) still lands inside
            // the backing store when INIT touches the header region.
            ArrayMicroMemory mem = new ArrayMicroMemory(16 * 1024 * 1024);
            cpu.Memory = mem;
            StubAccpController stub = new StubAccpController(cpu.Regs.Access);
            for (int i = 0; i < 8; i++)
            {
                stub.EnqueueAobReply(0, trap: false);
            }

            cpu.State.Mpc = 0;
            bool reachedIdle = false;
            for (int tick = 0; tick < 200000; tick++)
            {
                cpu.Tick();
                if (cpu.State.Mpc == IdleAddress)
                {
                    reachedIdle = true;
                    break;
                }
            }

            Assert.That(reachedIdle, Is.True,
                $"INIT must reach IDLE for START_MESS=0x{startMess:X} SAMSON_CPU={samsonCpu}; " +
                $"ended at CS {Convert.ToString(cpu.State.Mpc, 8)}");
            return cpu.Regs.Srf[0x40F];
        }

        // The image-shipped values (START_MESS = 0o20000 = 0x2000, SAMSON_CPU = 0) plus patched
        // K-pack-class cases. Expected = START_MESS + SAMSON_CPU*256, as a window byte offset.
        [TestCase(0x2000u, 0u, 0x2000u, TestName = "shipped default: base = START_MESS (cpu 0 adds 0)")]
        [TestCase(0x2000u, 1u, 0x2100u, TestName = "cpu 1 adds one 256-byte stride")]
        [TestCase(0x8800u, 1u, 0x8900u, TestName = "live boot START_MESS 0x8800 cpu 1 -> 0x8900")]
        [TestCase(0x8800u, 0u, 0x8800u, TestName = "cpu 0 fallback adds NOTHING (microword uses SAMSON_CPU verbatim)")]
        [TestCase(0x7E6800u, 1u, 0x7E6900u, TestName = "K-pack-class 32-bit START_MESS is a full window byte offset")]
        [TestCase(0x2000u, 2u, 0x2200u, TestName = "cpu 2 adds two strides (stride = 256 bytes)")]
        public void Init_MailboxBase_EqualsStartMessPlusSamsonCpuTimes256(
            uint startMess, uint samsonCpu, uint expectedBase)
        {
            uint actual = RunInitAndReadBase(startMess, samsonCpu);
            TestContext.Out.WriteLine(
                $"START_MESS=0x{startMess:X}  SAMSON_CPU={samsonCpu}  -> srf[0x40F]=0x{actual:X}");
            Assert.That(actual, Is.EqualTo(expectedBase),
                "srf[0x40F] must be START_MESS + SAMSON_CPU*256 (window byte offset)");
        }

        /// <summary>
        /// REGRESSION GUARD for the fix goal: when the mailbox base (srf[0x40F]) points at a
        /// K-pack-class HIGH window offset that is properly armed (X5ACT = 0 = work) and carries
        /// a queued 3RMICV message, the microword idle-polls THAT base and ANSWERS (N5STA := 3),
        /// instead of trapping to the DUMMY band. Proves the base VALUE is honored end-to-end at
        /// a high address, so pointing srf[0x40F] at where SINTRAN actually posts is sufficient
        /// to make the microword answer. Geometry mirrors MailboxIdleTests, relocated high.
        /// </summary>
        [Test]
        public void KpackClassBase_ArmedAndQueued_MicrowordAnswers_NotDummy()
        {
            // A K-pack-class extension-block base (well above the 0xFFFF 16-bit boundary that the
            // truncated-halfword read used to clamp to). 12 MB backing store holds it.
            const uint ExtBlock = 0xB90600;   // ext-block byte offset (srf[0x40F])
            const uint HeaderBase = 0x2000;   // X500DF global header - image-baked START_MESS
            const uint Message = 0xB91000;    // queued message byte offset
            const uint RingBase = 0xB92000;   // X5FIF ring byte offset

            CpuND5000UC cpu = new CpuND5000UC();
            cpu.Cs.LoadImage(Path.Combine(
                TestContext.CurrentContext.TestDirectory, "MC", "MICRO-5800-B30.DATA"));
            ArrayMicroMemory mem = new ArrayMicroMemory(16 * 1024 * 1024);
            cpu.Memory = mem;
            StubAccpController stub = new StubAccpController(cpu.Regs.Access);

            // Comm block: #CPUDF (0o2017 -> 0x40F) = ext base, FIFOB (0o2002 -> 0x402) = ring,
            // srf 0o2001 (0x401) = ring capacity, SYSPAR word1 (0o2006 -> 0x406) = 0.
            cpu.Regs.Srf[0x40F] = ExtBlock;
            cpu.Regs.Srf[0x402] = RingBase;
            cpu.Regs.Srf[0x401] = 8;
            cpu.Regs.Srf[0x406] = 0;

            // Extension block: X5BEX (word 0) = message; X5ACT (halfword 5, byte +0x0A) = 0 (work).
            mem.Write(ExtBlock + 0, 4, Message);
            mem.Write(ExtBlock + 0x0A, 2, 0);
            // Global header (X5SEM lock free, X5FYL 0, X5MXF capacity 8).
            mem.Write(HeaderBase + 0, 4, 0);
            mem.Write(HeaderBase + 6, 2, 0);
            mem.Write(HeaderBase + 8, 2, 0);
            mem.Write(HeaderBase + 10, 2, 8);
            // Message: LINK = -1, N5STA = 1 (MSGN500), MICFU = 1 (3RMICV).
            mem.Write(Message + 0, 4, 0xFFFFFFFF);
            mem.Write(Message + 4, 2, 1);
            mem.Write(Message + 12, 2, 1);

            cpu.State.Mpc = IdleAddress;
            bool answered = false;
            for (int tick = 0; tick < 40000; tick++)
            {
                cpu.Tick();
                if (mem.Read(Message + 4, 2) == 3)
                {
                    answered = true;
                    break;
                }
            }

            TestContext.Out.WriteLine(
                $"ext=0x{ExtBlock:X} N5STA=0x{mem.Read(Message + 4, 2):X} " +
                $"ver=0x{mem.Read(Message + 14, 2):X} Mpc={Convert.ToString(cpu.State.Mpc, 8)}");
            Assert.That(answered, Is.True, "microword must answer the 3RMICV at the high base");
            Assert.That(mem.Read(Message + 14, 2), Is.EqualTo(0x2E9Au), "version halfword (B30) in HW7");
        }

        /// <summary>
        /// Demonstrates the reported failure mode: when srf[0x40F] points at an EMPTY (all-zero)
        /// mailbox base, X5ACT reads 0 - which the IDLE poll treats as "work available" - so the
        /// microword walks a bogus X5BEX = 0 chain and never answers, visiting the DUMMY trap band
        /// (CS 000103-000106, i.e. Mpc = 0o105 in the observed integrated run) rather than staying
        /// in the healthy IDLE band (0o24670-0o24723). This is why a WRONG base (empty in memory)
        /// traps instead of answering.
        /// </summary>
        [Test]
        public void EmptyBase_IdlePoll_NeverAnswers_AndVisitsDummyBand()
        {
            const uint ExtBlock = 0x40000;    // ext base into all-zero memory (nothing posted)

            CpuND5000UC cpu = new CpuND5000UC();
            cpu.Cs.LoadImage(Path.Combine(
                TestContext.CurrentContext.TestDirectory, "MC", "MICRO-5800-B30.DATA"));
            ArrayMicroMemory mem = new ArrayMicroMemory(2 * 1024 * 1024);
            cpu.Memory = mem;
            _ = new StubAccpController(cpu.Regs.Access);

            cpu.Regs.Srf[0x40F] = ExtBlock;   // base points at empty memory
            cpu.Regs.Srf[0x402] = 0x50000;
            cpu.Regs.Srf[0x401] = 8;
            cpu.Regs.Srf[0x406] = 0;
            // Deliberately post NOTHING: X5BEX = 0, X5ACT = 0 (empty memory reads as zero).

            cpu.State.Mpc = IdleAddress;
            bool sawHealthyIdle = false;   // Mpc in the IDLE band 0o24670-0o24723 (0x29B8-0x29D3)
            bool sawDummyBand = false;     // Mpc in the DUMMY trap band 0o103-0o106 (0x43-0x46)
            for (int tick = 0; tick < 40000; tick++)
            {
                cpu.Tick();
                int mpc = cpu.State.Mpc;
                if (mpc >= 0x29B8 && mpc <= 0x29D3) sawHealthyIdle = true;
                if (mpc >= 0x43 && mpc <= 0x46) sawDummyBand = true;
            }

            TestContext.Out.WriteLine(
                $"empty base 0x{ExtBlock:X}: sawDummyBand={sawDummyBand} " +
                $"sawHealthyIdle={sawHealthyIdle} finalMpc={Convert.ToString(cpu.State.Mpc, 8)}");
            Assert.That(sawDummyBand, Is.True,
                "an empty base makes the IDLE poll fall into the DUMMY trap band (0o103-0o106)");
        }
    }
}
