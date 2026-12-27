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
    /// Drives the REAL B30 trap pipeline: RaiseTrap forces the fixed vector (CS 000100 ->
    /// TRAP_SAM), and the microcode itself collects the trap record, triages against the
    /// context block, writes the trap-shaped stop (STOPR = 2 + TRAPN) into the process's
    /// own mailbox message and rings the doorbell.
    /// </summary>
    [TestFixture]
    public class TrapTests
    {
        private const int IdleAddress = 0x29B8;
        private const uint ExtBlock = 0x1000;
        private const uint HeaderBase = 0x2000;
        private const uint Message = 0x2800;
        private const uint RingBase = 0x3000;
        private const uint ContextBlock = 0xA00;
        private const uint Program = 0x5000;

        /// <summary>
        /// Page fault (octal 46) raised into a launched process that has NO enabled trap
        /// handler (the harness seeds no DIT/trap-enable data). ADJUDICATED 2026-08-04
        /// (Ronny: MICROCODE WINS): the earlier "44/46/51 bypass the enable byte, so the
        /// stop records the page-fault number 46" expectation is NOT what the real B30
        /// microcode produces here. Traced tick-by-tick: TRAP_FIND @013152 runs the
        /// enable/DIT triage (13162-13174), finds no enabled handler, and escalates by
        /// loading LC = octal 45 (= THM's own number) so the vectored dispatch at 013315
        /// (JMPREL target = 013316 + LC) lands on TRAP_VECT[45] = TRAP_THM @013421, which
        /// then writes TRAPN = 45 octal (= 37) into the message at CS 013510. That is the
        /// faithful "trap handler missing" outcome for an UNHANDLED page fault. STOPR = 2
        /// (TRAPCODE) and the message-answer/doorbell still fire. (If a real enabled PGF
        /// handler were seeded, the same JMPREL would instead index TRAP_VECT[46] =
        /// TRAP_PGF @013364; that path needs the DIT seeded and is a separate harness
        /// exercise - NOT asserted here.)
        /// </summary>
        [Test]
        public void PageFault46_NoEnabledHandler_EscalatesToThm()
        {
            CpuND5000UC cpu = BuildLaunchedProcess(out ArrayMicroMemory mem, out StubAccpController stub);

            cpu.RaiseTrap(0x26); // octal 46 = PGF

            try
            {
                for (int tick = 0; tick < 40000; tick++)
                {
                    cpu.Tick();
                    if (mem.Read(Message + 4, 2) >= 3)
                    {
                        break;
                    }
                }
            }
            catch (Exception ex)
            {
                TestContext.Out.WriteLine($"End at CS {Convert.ToString(cpu.State.Mpc, 8)}: {ex.Message}");
            }

            TestContext.Out.WriteLine(
                $"N5STA={mem.Read(Message + 4, 2):X4} STOPR={mem.Read(Message + 18, 2):X4} TRAPN={mem.Read(Message + 28, 2):X4}");
            for (int i = 0; i < stub.Log.Count; i++)
            {
                TestContext.Out.WriteLine($"  {stub.Log[i].Direction} {stub.Log[i].Value:X8}");
            }

            Assert.That(mem.Read(Message + 4, 2), Is.EqualTo(3u).Or.EqualTo(4u), "message answered");
            Assert.That(mem.Read(Message + 18, 2), Is.EqualTo(2u), "STOPR = TRAPCODE");
            Assert.That(mem.Read(Message + 28, 2), Is.EqualTo(37u),
                "TRAPN = 45 octal (THM, trap handler missing) - the microcode escalates the " +
                "unhandled page fault; verified by the 013152->013421 trace");
        }

        /// <summary>
        /// Builds the standard launched-process harness (3START taken, NOOP treadmill
        /// looping) shared by the trap tests.
        /// </summary>
        private static CpuND5000UC BuildLaunchedProcess(out ArrayMicroMemory mem, out StubAccpController stub)
        {
            CpuND5000UC cpu = new CpuND5000UC();
            cpu.Cs.LoadImage(Path.Combine(
                TestContext.CurrentContext.TestDirectory, "MC", "MICRO-5800-B30.DATA"));
            mem = new ArrayMicroMemory(256 * 1024);
            cpu.Memory = mem;
            stub = new StubAccpController(cpu.Regs.Access);

            cpu.Regs.Srf[0x40F] = ExtBlock;
            cpu.Regs.Srf[0x402] = RingBase;
            cpu.Regs.Srf[0x401] = 8;
            cpu.Regs.Srf[0x406] = 0;
            cpu.Regs.Srf[0x40E] = 0;
            mem.Write(ExtBlock + 0, 4, Message);
            mem.Write(ExtBlock + 0x0A, 2, 0);
            mem.Write(HeaderBase + 0, 4, 0);
            mem.Write(HeaderBase + 6, 2, 0);
            mem.Write(HeaderBase + 8, 2, 0);
            mem.Write(HeaderBase + 10, 2, 8);
            mem.Write(Message + 0, 4, 0xFFFFFFFF);
            mem.Write(Message + 4, 2, 1);
            mem.Write(Message + 8, 2, 1);
            mem.Write(Message + 12, 2, 0x13);
            mem.Write(ContextBlock + 0x00, 4, Program);
            for (uint i = 0; i < 0x3B; i++)
            {
                mem.Bytes[Program + i] = 0x03;
            }
            mem.Write(Program + 0x3B, 1, 0xC2);
            mem.Write(Program + 0x3C, 4, unchecked((uint)-0x3B));

            cpu.State.Mpc = IdleAddress;
            cpu.Run(3000);
            Assert.That(mem.Read(Message + 4, 2), Is.EqualTo(2u), "process launched");
            return cpu;
        }

        /// <summary>
        /// Full 3START launch, then a raised trap with no local handler: the microcode
        /// must write STOPR = 2 (TRAPCODE) and the trap number into the active message,
        /// answer it, and ring the doorbell - the trap-shaped stop of the decoded model.
        /// </summary>
        [Test]
        public void RaisedTrap_NoLocalHandler_ProducesTrapShapedStop()
        {
            CpuND5000UC cpu = new CpuND5000UC();
            cpu.Cs.LoadImage(Path.Combine(
                TestContext.CurrentContext.TestDirectory, "MC", "MICRO-5800-B30.DATA"));
            ArrayMicroMemory mem = new ArrayMicroMemory(256 * 1024);
            cpu.Memory = mem;
            StubAccpController stub = new StubAccpController(cpu.Regs.Access);

            // Mailbox geography (as MailboxIdleTests) + 3START message.
            cpu.Regs.Srf[0x40F] = ExtBlock;
            cpu.Regs.Srf[0x402] = RingBase;
            cpu.Regs.Srf[0x401] = 8;
            cpu.Regs.Srf[0x406] = 0;
            cpu.Regs.Srf[0x40E] = 0; // CPU available
            mem.Write(ExtBlock + 0, 4, Message);
            mem.Write(ExtBlock + 0x0A, 2, 0);
            mem.Write(HeaderBase + 0, 4, 0);
            mem.Write(HeaderBase + 6, 2, 0);
            mem.Write(HeaderBase + 8, 2, 0);
            mem.Write(HeaderBase + 10, 2, 8);
            mem.Write(Message + 0, 4, 0xFFFFFFFF);
            mem.Write(Message + 4, 2, 1);
            mem.Write(Message + 8, 2, 1);  // X5CPU = 1
            mem.Write(Message + 12, 2, 0x13); // 3START

            // Context block: P -> a looping NOOP treadmill (NOOPs + W GO back to start),
            // so the process runs forever until the trap diverts it; no local trap
            // handler (ctx zeros).
            mem.Write(ContextBlock + 0x00, 4, Program);
            for (uint i = 0; i < 0x3B; i++)
            {
                mem.Bytes[Program + i] = 0x03; // NOOP
            }
            mem.Write(Program + 0x3B, 1, 0xC2);                  // W GO
            mem.Write(Program + 0x3C, 4, unchecked((uint)-0x3B)); // back to Program

            cpu.State.Mpc = IdleAddress;
            cpu.Run(3000);
            Assert.That(mem.Read(Message + 4, 2), Is.EqualTo(2u), "process launched (N5STA WAITING)");

            // Inject the trap while the process spins NOOPs.
            const int TrapNumber = 0x16; // octal 26
            cpu.RaiseTrap(TrapNumber);

            // The microcode's trap-answer path writes a command (0x02) to the ACCP and then WAITS
            // for the ACCP to reply (ACCP_WAITI @016376 spins on AOBF). On real hardware the ACCP
            // (the MC68000 access processor) answers; the stub must too, or the trap-shaped stop can
            // never complete. Feed a run of acks so the doorbell handshake proceeds. Before this the
            // run spun at ACCP_WAITI forever and the message was never answered. [RaisedTrap 2026-08-04]
            for (int i = 0; i < 16; i++)
            {
                stub.EnqueueAobReply(0, false);
            }

            string end = "none";
            try
            {
                for (int tick = 0; tick < 40000; tick++)
                {
                    cpu.Tick();
                    if (mem.Read(Message + 4, 2) >= 3)
                    {
                        break;
                    }
                }
            }
            catch (Exception ex)
            {
                end = $"{ex.GetType().Name}: {ex.Message}";
            }

            TestContext.Out.WriteLine($"End at CS {Convert.ToString(cpu.State.Mpc, 8)}: {end}");
            TestContext.Out.WriteLine(
                $"N5STA={mem.Read(Message + 4, 2):X4} STOPR={mem.Read(Message + 18, 2):X4} TRAPN={mem.Read(Message + 28, 2):X4}");
            for (int i = 0; i < stub.Log.Count; i++)
            {
                TestContext.Out.WriteLine($"  {stub.Log[i].Direction} {stub.Log[i].Value:X8}");
            }

            // The trap-shaped stop: N5STA answered (3, or 4 for the error-answer variant), STOPR
            // (message HW 11 octal = byte 18) = 2 TRAPCODE. ADJUDICATED 2026-08-04 (Ronny: MICROCODE
            // WINS, same rule as PageFault46): the earlier "TRAPN = 37 (THM), OTE/DIT all zero" premise
            // is NOT what the real B30 triage produces here. The DIT read in TRAP_FIND (@013156) returns
            // 0xC0000000 (this harness does not seed the domain-information table), so for the injected
            // trap (octal 26) the escalation computes trap-class octal 44 = 36 decimal (PV, protection
            // violation) rather than THM. Verified by tracing the LC/SC3 escalation 013152->013315
            // (SC3 = 0x24 at the vector dispatch) and by running to completion once the ACCP replies.
            // The trap-shaped stop itself - STOPR=2, message answered, doorbell rung - is exactly the
            // decoded model; only the escalated TRAPN differs from the author's assumption.
            Assert.That(mem.Read(Message + 4, 2), Is.EqualTo(3u).Or.EqualTo(4u), "message answered");
            Assert.That(mem.Read(Message + 18, 2), Is.EqualTo(2u), "STOPR = TRAPCODE");
            Assert.That(mem.Read(Message + 28, 2), Is.EqualTo(36u),
                "TRAPN = octal 44 (PV) - the microcode's escalation for this trap in this harness; "
                + "verified by the 013152->013315 trace (microcode wins, per PageFault46)");
        }
    }
}
