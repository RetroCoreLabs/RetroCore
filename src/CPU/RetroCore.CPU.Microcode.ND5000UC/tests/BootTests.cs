//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;
using RetroCore.CPU.Microcode.ND5000UC.Accp;
using RetroCore.CPU.Microcode.ND5000UC.OctobusStub;
using NUnit.Framework;

namespace RetroCore.CPU.Microcode.ND5000UC.Tests
{
    /// <summary>
    /// Boots the REAL B30 microcode from control-store address 0 (the SAMSON reset
    /// vector) and validates that the startup/init sequence (INIT_ND5000 at CS 014517)
    /// runs to completion: SRF cleared, status/trap registers cleared, register-file
    /// constants installed, page-table base registers programmed, the CPU_READ ACCP
    /// handshake performed, and the sequencer parked in the IDLE mailbox poll loop.
    /// </summary>
    [TestFixture]
    public class BootTests
    {
        /// <summary>IDLE mailbox-poll entry (octal 24670) - the boot end state.</summary>
        private const int IdleAddress = 0x29B8;

        /// <summary>
        /// Full cold boot: microprogram counter 0, all registers zero, mailbox geography
        /// present in memory. The startup code must reach the IDLE loop by itself.
        /// </summary>
        [Test]
        public void Boot_FromAddressZero_ReachesIdle()
        {
            CpuND5000UC cpu = new CpuND5000UC();
            cpu.Cs.LoadImage(Path.Combine(
                TestContext.CurrentContext.TestDirectory, "MC", "MICRO-5800-B30.DATA"));
            ArrayMicroMemory mem = new ArrayMicroMemory(256 * 1024);
            cpu.Memory = mem;
            StubAccpController stub = new StubAccpController(cpu.Regs.Access);

            // Boot's CPU_READ interrogates the ACCP with a command/response handshake
            // (the same shape as CpuReadRoutineTests) - script zero replies for each
            // command the startup code sends.
            for (int i = 0; i < 8; i++)
            {
                stub.EnqueueAobReply(0, trap: false);
            }

            // Cold reset: microprogram counter at the SAMSON vector, CS word 000000.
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
            for (int i = 0; i < stub.Log.Count; i++)
            {
                TestContext.Out.WriteLine($"  ACCP {stub.Log[i].Direction} {stub.Log[i].Value:X8}");
            }

            Assert.That(reachedIdle, Is.True, $"boot must park in IDLE; ended at CS {Convert.ToString(cpu.State.Mpc, 8)} ({end})");

            // The observed [V] boot conversation: three ACCP interrogation commands
            // (2 = ASTS_BADAP with a three-word reply, 1, 3), then the CPUPAR multibyte
            // frame carrying the baked model byte 0x38 between SOMB 0x8030 and
            // EOMB 0x8020.
            int commandIndex = 0;
            uint[] expectedCommands = new uint[] { 2, 1, 3 };
            bool sawSomb = false;
            bool sawModelByte = false;
            bool sawEomb = false;
            for (int i = 0; i < stub.Log.Count; i++)
            {
                if (stub.Log[i].Direction != AccpDirection.ToAccp)
                {
                    continue;
                }
                uint v = stub.Log[i].Value;
                if (commandIndex < expectedCommands.Length)
                {
                    Assert.That(v, Is.EqualTo(expectedCommands[commandIndex]),
                        $"boot ACCP command {commandIndex}");
                    commandIndex++;
                }
                else if (v == 0x8030)
                {
                    sawSomb = true;
                }
                else if (sawSomb && v == 0x38)
                {
                    sawModelByte = true;
                }
                else if (sawModelByte && v == 0x8020)
                {
                    sawEomb = true;
                }
            }
            Assert.That(commandIndex, Is.EqualTo(3), "all three interrogation commands sent");
            Assert.That(sawSomb, Is.True, "CPUPAR frame SOMB 0x8030 sent");
            Assert.That(sawModelByte, Is.True, "CPUPAR frame carries model byte 0x38");
            Assert.That(sawEomb, Is.True, "CPUPAR frame EOMB 0x8020 sent");

            // Startup register-state fingerprints: INIT_CLRSTS loads MISTS with
            // (1 << 8) - 1 = 0xFF (CS 014614), and INIT_REG installs the math-constant
            // bank in SRF1/SRF2 (CS 014622/014624).
            Assert.That(cpu.Regs.MicMists, Is.EqualTo(0xFFu), "MISTS = 0xFF after INIT_CLRSTS");
            Assert.That(cpu.Regs.Srf[1], Is.EqualTo(0x66666666u), "SRF1 math constant");
            Assert.That(cpu.Regs.Srf[2], Is.EqualTo(0x60000000u), "SRF2 math constant");

            // Cold-boot INIT DOES populate the mailbox pointer the idle poll needs: srf[0x40F]
            // (#CPUDF ext/header base) = START_MESS (image-baked 0o20000 = 0x2000). The ring base
            // (srf[0x402]) and capacity (srf[0x401]) stay 0 - those are set later / read from the
            // header for GIVEINT, not the poll. This is why the booted microword CPU (Mpc forced to
            // IDLE, INIT skipped) has an all-zero comm block and never finds the mailbox. [measured 2026-08-11]
            Assert.That(cpu.Regs.Srf[0x40F], Is.EqualTo(0x2000u),
                "INIT populates srf[0x40F] (mailbox base) from START_MESS - the poll needs it");
        }
    }
}
