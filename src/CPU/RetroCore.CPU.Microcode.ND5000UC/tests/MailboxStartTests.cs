//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using RetroCore.CPU.Microcode.ND5000UC.OctobusStub;
using NUnit.Framework;

namespace RetroCore.CPU.Microcode.ND5000UC.Tests
{
    /// <summary>
    /// The load-and-run milestone (LOAD-AND-RUN-PLAN-2026-07-21.md): send a MSG_START (MICFU
    /// 0o23) through the mailbox so NEWCNTXT loads a process context from a hand-built PCB and
    /// EXECUTE begins macro execution of a loaded program. This is the calibration instrument for
    /// the context-load path, same method as MailboxCopyTests was for the copy engine.
    /// </summary>
    /// <remarks>
    /// PCB geometry decoded from B30 CNTXTLOAD (014742-015011):
    ///   base = SRF17 * 256 + 0x800   (the x256 scaling + OFFSET constant 0o4000)
    ///   SRF17 = X5CPU + 1             (dispatch prologue 015211)
    ///   +0x04 = P, +0x08 = L, +0x0C = SC5, +0x10 = SC6,
    ///   +0x14..0x20 = X1..X4, +0x24..0x30 = A1..A4, +0x34..0x40 = E1..E4, then PS/DOM/MOD block.
    /// All PCB access is RD,POF/WR,POF - the same physical path the copy engine uses.
    /// </remarks>
    [TestFixture]
    public class MailboxStartTests
    {
        private const int IdleAddress = 0x29B8;
        private const uint ExtBlock = 0x1000;
        private const uint HeaderBase = 0x2000;
        private const uint Message = 0x2800;
        private const uint RingBase = 0x3000;
        private const uint AddrA = 0x4000;     // copy DESTINATION param (SC3)
        private const uint AddrB = 0x5000;     // copy SOURCE param (SC7)
        private const uint Program = 0x6000;   // loaded macro program (physical, IMEMWR dest)
        private const uint ProgSrc = 0x7000;   // program bytes staged for the octobus copy

        /// <summary>
        /// END-TO-END: a MSG_START message loads a process context from a hand-built PCB
        /// (P -> a loaded program, X1 preset) and EXECUTE runs the loaded macro code. The
        /// program's single `1 CLR` clears X1 - observing X1 go from 0xDEADBEEF to 0 proves the
        /// full path: octobus START -> NEWCNTXT/CNTXTLOAD -> EXECUTE -> macro execution.
        /// </summary>
        [Test]
        public void Start_LoadsContext_AndExecutesLoadedProgram()
        {
            ArrayMicroMemory mem = new ArrayMicroMemory(256 * 1024);

            // --- mailbox geography (mirrors MailboxIdleTests) ---
            mem.Write(ExtBlock + 0, 4, Message);
            mem.Write(ExtBlock + 0x0A, 2, 0);
            mem.Write(HeaderBase + 0, 4, 0);
            mem.Write(HeaderBase + 6, 2, 0);
            mem.Write(HeaderBase + 8, 2, 0);
            mem.Write(HeaderBase + 10, 2, 8);
            mem.Write(Message + 0, 4, 0xFFFFFFFF); // LINK = -1
            mem.Write(Message + 4, 2, 1);          // N5STA = MSGN500
            mem.Write(Message + 8, 2, 0);          // X5CPU = 0 -> SRF17 = 1 -> PCB base 0x900
            mem.Write(Message + 12, 2, 0x13);      // MICFU = 0o23 START

            // --- PCB for context 1 at 1*256 + 0x800 = 0x900 ---
            // Offset convention is ORCON-4 (verified vs the copy engine): CNTXTLOAD reads P at
            // ORCON=0x04 -> base+0, L at ORCON=0x08 -> base+4, X1 at ORCON=0x14 -> base+0x10.
            uint pcb = 0x900;
            for (uint off = 0; off <= 0x40; off += 4)
            {
                mem.Write(pcb + off, 4, 0);
            }
            mem.Write(pcb + 0x00, 4, Program);     // P -> loaded program
            mem.Write(pcb + 0x10, 4, 0xDEADBEEF);  // X1 preset (cleared by the loaded 1 CLR)

            // --- loaded program: 1 CLR then a field of NOOPs (0x03) so it never runs off end ---
            mem.Write(Program, 1, 0x84);           // 1 CLR -> X1 := 0
            for (uint i = 1; i < 0x100; i++)
            {
                mem.Write(Program + i, 1, 0x03);   // NOOP
            }

            CpuND5000UC cpu = new CpuND5000UC();
            cpu.Cs.LoadImage(System.IO.Path.Combine(
                TestContext.CurrentContext.TestDirectory, "MC", "MICRO-5800-B30.DATA"));
            cpu.Memory = mem;
            _ = new StubAccpController(cpu.Regs.Access);
            cpu.Regs.Srf[0x40F] = ExtBlock;
            cpu.Regs.Srf[0x402] = RingBase;
            cpu.Regs.Srf[0x401] = 8;
            cpu.Regs.Srf[0x406] = 0;
            cpu.Regs.Srf[0x40B] = 0xFFFFFFFF; // SRF11 = no current process (skip CNTXTSAVE)

            cpu.State.Mpc = IdleAddress;
            bool reachedProgram = false;
            for (int tick = 0; tick < 2000; tick++)
            {
                cpu.Tick();
                if (cpu.Regs.P >= Program && cpu.Regs.P < Program + 0x100)
                {
                    reachedProgram = true;
                }
                // Stop once the observable effect has happened and a couple of NOOPs ran.
                if (reachedProgram && cpu.Regs.Wrf[0] == 0 && cpu.Regs.P > Program + 1)
                {
                    break;
                }
            }

            Assert.That(reachedProgram, Is.True,
                $"context must load and EXECUTE must reach the loaded program (P={cpu.Regs.P:X8})");
            Assert.That(cpu.Regs.Wrf[0], Is.EqualTo(0u),
                "the loaded 1 CLR ran: X1 (0xDEADBEEF) is now 0");
        }

        /// <summary>
        /// CHAINED END-TO-END: the two milestones joined. First a real IMEMWR octobus message
        /// copies the macro program from a staging buffer into I-space (no direct memory write -
        /// the bytes travel through the same block-copy engine the ND-100 uses to load code),
        /// THEN a MSG_START message loads the context and EXECUTE runs the just-loaded program.
        /// Proves the whole ND-100 -> ND-5000 path: LOAD over octobus, then RUN over octobus.
        /// </summary>
        [Test]
        public void Load_ProgramViaImemwr_ThenStart_RunsIt()
        {
            ArrayMicroMemory mem = new ArrayMicroMemory(256 * 1024);

            // Stage the program bytes in a plain buffer (this is what the ND-100 would DMA into
            // the 5MPM window). IMEMWR will block-copy it into I-space at Program.
            mem.Write(ProgSrc, 1, 0x84);           // 1 CLR -> X1 := 0
            for (uint i = 1; i < 0x100; i++)
            {
                mem.Write(ProgSrc + i, 1, 0x03);   // NOOP field so it never runs off the end
            }

            // --- MESSAGE 1: IMEMWR copies ProgSrc -> Program via the real copy engine ---
            ArmCopyMessage(mem, 0x1D /* IMEMWR */, addrA: Program, addrB: ProgSrc, byteCount: 0x100);
            RunServicerToAnswer(mem);
            // The program is now in I-space at Program, delivered by the octobus block-copy.
            Assert.That(mem.Read(Program, 1), Is.EqualTo(0x84u),
                "IMEMWR delivered the program's first byte (1 CLR) into I-space");

            // --- PCB for context 1 at 1*256 + 0x800 = 0x900 (same geometry as the direct test) ---
            uint pcb = 0x900;
            for (uint off = 0; off <= 0x40; off += 4)
            {
                mem.Write(pcb + off, 4, 0);
            }
            mem.Write(pcb + 0x00, 4, Program);     // P -> the loaded program
            mem.Write(pcb + 0x10, 4, 0xDEADBEEF);  // X1 preset (the loaded 1 CLR will clear it)

            // --- MESSAGE 2: MSG_START loads the context and EXECUTE runs the loaded code ---
            ArmStartMessage(mem);
            CpuND5000UC cpu = BootServicer(mem);
            cpu.Regs.Srf[0x40B] = 0xFFFFFFFF;      // SRF11 = no current process (skip CNTXTSAVE)

            bool reachedProgram = false;
            for (int tick = 0; tick < 2000; tick++)
            {
                cpu.Tick();
                if (cpu.Regs.P >= Program && cpu.Regs.P < Program + 0x100)
                {
                    reachedProgram = true;
                }
                if (reachedProgram && cpu.Regs.Wrf[0] == 0 && cpu.Regs.P > Program + 1)
                {
                    break;
                }
            }

            Assert.That(reachedProgram, Is.True,
                $"context must load and EXECUTE must reach the IMEMWR-loaded program (P={cpu.Regs.P:X8})");
            Assert.That(cpu.Regs.Wrf[0], Is.EqualTo(0u),
                "the octobus-loaded 1 CLR ran: X1 (0xDEADBEEF) is now 0");
        }

        /// <summary>Arms the mailbox for a block-copy MICFU with the calibrated 3-param header.</summary>
        private static void ArmCopyMessage(ArrayMicroMemory mem, int micfu, uint addrA, uint addrB, uint byteCount)
        {
            mem.Write(ExtBlock + 0, 4, Message);
            mem.Write(ExtBlock + 0x0A, 2, 0);
            mem.Write(HeaderBase + 0, 4, 0);
            mem.Write(HeaderBase + 6, 2, 0);
            mem.Write(HeaderBase + 8, 2, 0);
            mem.Write(HeaderBase + 10, 2, 8);
            mem.Write(Message + 0, 4, 0xFFFFFFFF); // LINK = -1
            mem.Write(Message + 4, 2, 1);          // N5STA = MSGN500
            mem.Write(Message + 8, 2, 0);          // X5CPU = 0
            mem.Write(Message + 12, 2, (uint)micfu);
            mem.Write(Message + 14, 4, addrA);     // -> SC3 (copy dest)
            mem.Write(Message + 18, 4, addrB);     // -> SC7 (copy source)
            mem.Write(Message + 22, 2, byteCount); // -> SC4 (count in bytes)
        }

        /// <summary>Arms the mailbox for a MSG_START (X5CPU=0 -> SRF17=1 -> PCB base 0x900).</summary>
        private static void ArmStartMessage(ArrayMicroMemory mem)
        {
            mem.Write(ExtBlock + 0, 4, Message);
            mem.Write(ExtBlock + 0x0A, 2, 0);
            mem.Write(HeaderBase + 0, 4, 0);
            mem.Write(HeaderBase + 6, 2, 0);
            mem.Write(HeaderBase + 8, 2, 0);
            mem.Write(HeaderBase + 10, 2, 8);
            mem.Write(Message + 0, 4, 0xFFFFFFFF); // LINK = -1
            mem.Write(Message + 4, 2, 1);          // N5STA = MSGN500
            mem.Write(Message + 8, 2, 0);          // X5CPU = 0
            mem.Write(Message + 12, 2, 0x13);      // MICFU = 0o23 START
        }

        /// <summary>Boots a fresh CPU on the given mailbox memory with the servicer SRFs set.</summary>
        private static CpuND5000UC BootServicer(ArrayMicroMemory mem)
        {
            CpuND5000UC cpu = new CpuND5000UC();
            cpu.Cs.LoadImage(System.IO.Path.Combine(
                TestContext.CurrentContext.TestDirectory, "MC", "MICRO-5800-B30.DATA"));
            cpu.Memory = mem;
            _ = new StubAccpController(cpu.Regs.Access);
            cpu.Regs.Srf[0x40F] = ExtBlock;
            cpu.Regs.Srf[0x402] = RingBase;
            cpu.Regs.Srf[0x401] = 8;
            cpu.Regs.Srf[0x406] = 0;
            cpu.State.Mpc = IdleAddress;
            return cpu;
        }

        /// <summary>Boots a servicer and ticks until the armed message is answered (N5STA=3).</summary>
        private static void RunServicerToAnswer(ArrayMicroMemory mem)
        {
            CpuND5000UC cpu = BootServicer(mem);
            for (int tick = 0; tick < 40000; tick++)
            {
                cpu.Tick();
                if (mem.Read(Message + 4, 2) == 3)
                {
                    return;
                }
            }
            Assert.Fail($"servicer did not answer; parked at CS {Convert.ToString(cpu.State.Mpc, 8)}");
        }
    }
}
