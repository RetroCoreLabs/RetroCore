//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;
using RetroCore.CPU.Microcode.ND5000UC.Accp;
using NUnit.Framework;

namespace RetroCore.CPU.Microcode.ND5000UC.Tests
{
    /// <summary>
    /// Drives the REAL B30 microcode against the packaged <see cref="AccpController"/>
    /// component (not the dev stub): the controller must answer the boot interrogation
    /// commands from its built-in defaults and assemble the CPUPAR multibyte frame the
    /// microprogram transmits.
    /// </summary>
    [TestFixture]
    public class AccpControllerTests
    {
        /// <summary>IDLE mailbox-poll entry (octal 24670) - the boot end state.</summary>
        private const int IdleAddress = 0x29B8;

        /// <summary>
        /// Cold boot from CS 0 with the component defaults: the controller answers
        /// commands 2/1/3 by itself and captures the CPUPAR frame as a parsed payload
        /// (framing markers stripped), with the baked model byte 0x38 in position.
        /// </summary>
        [Test]
        public void Boot_WithAccpController_AssemblesCpuparFrame()
        {
            CpuND5000UC cpu = new CpuND5000UC();
            cpu.Cs.LoadImage(Path.Combine(
                TestContext.CurrentContext.TestDirectory, "MC", "MICRO-5800-B30.DATA"));
            cpu.Memory = new ArrayMicroMemory(256 * 1024);
            AccpController accp = new AccpController(cpu.Regs.Access);

            cpu.State.Mpc = 0;

            bool reachedIdle = false;
            string end = "none";
            try
            {
                for (int tick = 0; tick < 200000; tick++)
                {
                    cpu.Tick();
                    if (cpu.State.Mpc == IdleAddress)
                    {
                        reachedIdle = true;
                        break;
                    }
                }
            }
            catch (Exception ex)
            {
                end = $"{ex.GetType().Name}: {ex.Message}";
            }

            TestContext.Out.WriteLine($"End at CS {Convert.ToString(cpu.State.Mpc, 8)}: {end}");
            for (int i = 0; i < accp.Log.Count; i++)
            {
                TestContext.Out.WriteLine($"  ACCP {accp.Log[i].Direction} {accp.Log[i].Value:X8}");
            }

            Assert.That(reachedIdle, Is.True, $"boot must park in IDLE; ended at CS {Convert.ToString(cpu.State.Mpc, 8)} ({end})");

            // Exactly one complete frame - the CPUPAR report - with the [V] observed
            // payload: 04 06 83 01 00 38 0B D3 (the 0x38 is the baked model byte).
            Assert.That(accp.ReceivedFrames.Count, Is.EqualTo(1), "one CPUPAR frame assembled");
            uint[] payload = accp.ReceivedFrames[0];
            uint[] expected = new uint[] { 0x04, 0x06, 0x83, 0x01, 0x00, 0x38, 0x0B, 0xD3 };
            Assert.That(payload.Length, Is.EqualTo(expected.Length), "CPUPAR payload length");
            for (int i = 0; i < expected.Length; i++)
            {
                Assert.That(payload[i], Is.EqualTo(expected[i]), $"CPUPAR payload word {i}");
            }
        }

        /// <summary>
        /// A real 3START mailbox launch driven through the component: IDLE picks up the
        /// message, launches the process, and every CPU-to-ACCP transfer of the launch
        /// lands in the component's log.
        /// </summary>
        [Test]
        public void MailboxLaunch_WithAccpController_LaunchesProcess()
        {
            const uint ExtBlock = 0x1000;
            const uint HeaderBase = 0x2000;
            const uint Message = 0x2800;
            const uint RingBase = 0x3000;
            const uint ContextBlock = 0xA00;
            const uint Program = 0x5000;

            CpuND5000UC cpu = new CpuND5000UC();
            cpu.Cs.LoadImage(Path.Combine(
                TestContext.CurrentContext.TestDirectory, "MC", "MICRO-5800-B30.DATA"));
            ArrayMicroMemory mem = new ArrayMicroMemory(256 * 1024);
            cpu.Memory = mem;
            AccpController accp = new AccpController(cpu.Regs.Access);

            // Mailbox geography (as MailboxIdleTests/TrapTests) + a 3START message.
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
            mem.Write(Message + 8, 2, 1);     // X5CPU = 1
            mem.Write(Message + 12, 2, 0x13); // 3START
            mem.Write(ContextBlock + 0x00, 4, Program);
            // Looping NOOP treadmill (NOOPs + W GO back to start) so the launched
            // process runs forever instead of falling off the program end.
            for (uint i = 0; i < 0x3B; i++)
            {
                mem.Bytes[Program + i] = 0x03;
            }
            mem.Write(Program + 0x3B, 1, 0xC2);
            mem.Write(Program + 0x3C, 4, unchecked((uint)-0x3B));

            cpu.State.Mpc = IdleAddress;
            cpu.Run(3000);

            TestContext.Out.WriteLine($"N5STA={mem.Read(Message + 4, 2):X4}");
            for (int i = 0; i < accp.Log.Count; i++)
            {
                TestContext.Out.WriteLine($"  ACCP {accp.Log[i].Direction} {accp.Log[i].Value:X8}");
            }

            Assert.That(mem.Read(Message + 4, 2), Is.EqualTo(2u), "process launched (N5STA WAITING)");
        }
    }
}
