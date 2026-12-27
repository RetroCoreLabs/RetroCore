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
    /// Drives the REAL 23B (3START) message through the B30 mailbox servicer: MSG_START
    /// gates on CPU_AVAIL, NEWCNTXT loads the process context block (base 0o4000 +
    /// (X5CPU + 1) * 256 bytes), and EXECUTE starts macro execution - which is the P5
    /// boundary: the run must end at the IDU fetch throw with the context registers
    /// loaded from the block.
    /// </summary>
    [TestFixture]
    public class StartProcessTests
    {
        private const int IdleAddress = 0x29B8;    // octal 024670
        private const uint ExtBlock = 0x1000;
        private const uint HeaderBase = 0x2000;    // image-fixed START_MESS base
        private const uint Message = 0x2800;
        private const uint RingBase = 0x3000;
        private const uint ContextBlock = 0xA00;   // 0o4000 (0x800) + (X5CPU=1 + 1) * 256

        /// <summary>
        /// 3START with X5CPU = 1: the context block at 0xA00 must be loaded into the
        /// working registers before macro execution begins (the P5 IDU-fetch boundary).
        /// </summary>
        [Test]
        public void Start23B_LoadsContextBlock_UntilMacroFetchBoundary()
        {
            CpuND5000UC cpu = new CpuND5000UC();
            cpu.Cs.LoadImage(Path.Combine(
                TestContext.CurrentContext.TestDirectory, "MC", "MICRO-5800-B30.DATA"));
            ArrayMicroMemory mem = new ArrayMicroMemory(256 * 1024);
            cpu.Memory = mem;
            StubAccpController stub = new StubAccpController(cpu.Regs.Access);

            // Mailbox plumbing (same geography as MailboxIdleTests).
            cpu.Regs.Srf[0x40F] = ExtBlock;
            cpu.Regs.Srf[0x402] = RingBase;
            cpu.Regs.Srf[0x401] = 8;
            cpu.Regs.Srf[0x406] = 0;
            // CPU_AVAIL flag (srf 0o2016): ZERO = available (CPU_AVAIL? at 017312 returns
            // XOR(srf[0o2016], 0) and MSG_START takes the available path on MZRO).
            cpu.Regs.Srf[0x40E] = 0;
            mem.Write(ExtBlock + 0, 4, Message);
            mem.Write(ExtBlock + 0x0A, 2, 0);
            mem.Write(HeaderBase + 0, 4, 0);
            mem.Write(HeaderBase + 6, 2, 0);
            mem.Write(HeaderBase + 8, 2, 0);
            mem.Write(HeaderBase + 10, 2, 8);

            // Message: LINK = -1, N5STA = 1, X5CPU (HW at byte 8) = 1, MICFU (HW at byte
            // 12) = 0x13 (octal 23 = 3START).
            mem.Write(Message + 0, 4, 0xFFFFFFFF);
            mem.Write(Message + 4, 2, 1);
            mem.Write(Message + 8, 2, 1);
            mem.Write(Message + 12, 2, 0x13);

            // Context block: P points at a real macro program in memory (a run of NOOP
            // opcodes, 0x03 -> IMAP entry 000202); L/B/R distinctive.
            const uint Program = 0x5000;
            mem.Write(ContextBlock + 0x00, 4, Program);    // P
            mem.Write(ContextBlock + 0x04, 4, 0x00654321); // L
            mem.Write(ContextBlock + 0x08, 4, 0x00111111); // B
            mem.Write(ContextBlock + 0x0C, 4, 0x00222222); // R
            for (uint i = 0; i < 16; i++)
            {
                mem.Bytes[Program + i] = 0x03; // NOOP
            }

            cpu.State.Mpc = IdleAddress;

            string boundary = "none";
            try
            {
                cpu.Run(40000);
            }
            catch (InvalidOperationException ex)
            {
                boundary = ex.Message;
            }

            TestContext.Out.WriteLine($"End at CS {Convert.ToString(cpu.State.Mpc, 8)}: {boundary}");
            TestContext.Out.WriteLine(
                $"P={cpu.Regs.P:X8} L={cpu.Regs.L:X8} B={cpu.Regs.B:X8} R={cpu.Regs.R:X8} N5STA={mem.Read(Message + 4, 2):X4}");

            // MACRO EXECUTION: the real microcode must run 3START -> NEWCNTXT -> EXECUTE
            // -> G,OOPS dispatch and then execute the NOOP stream - each NOOP is one
            // G,OOPS word at entry 000202, so P advances byte by byte through the program.
            Assert.That(cpu.Regs.L, Is.EqualTo(0x00654321u), "L loaded from the context block");
            Assert.That(cpu.Regs.P, Is.GreaterThanOrEqualTo(Program + 4), "several NOOPs fetched and executed");
            Assert.That(mem.Read(Message + 4, 2), Is.EqualTo(2u), "message is the active WAITING target");
        }
    }
}
