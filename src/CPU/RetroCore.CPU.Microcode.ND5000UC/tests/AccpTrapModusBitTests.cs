//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using System.IO;
using RetroCore.CPU.Microcode.ND5000UC.OctobusStub;
using NUnit.Framework;

namespace RetroCore.CPU.Microcode.ND5000UC.Tests
{
    /// <summary>
    /// ACCPTRAP is modus WRITE bit 23 (the microcode's BM27), not bit 17. Pinned against the real
    /// B30 words rather than a constant: the ACCP command wrapper ACCP_RDYW (017073-017100) sets it
    /// before ACCP_WRITE and clears it after, and the doorbell path GIVEINT1 (025440) -> ACCP_WRITE
    /// writes AIB with the running modus untouched. With bit 17 the RUNNING modus (0x00420047, read
    /// by LOCK_COM1 on every queue lock) looked like "ACCPTRAP set", so the octobus station turned
    /// every microcode doorbell into a bogus ACCP command and SINTRAN never got the interrupt for a
    /// message the microcode had answered (ND5000UC run673/run674, 2026-09-09).
    /// </summary>
    [TestFixture]
    public class AccpTrapModusBitTests
    {
        private const int AccpRdyw = 0x1E3B;      // 017073
        private const int AccpRdywSet = 0x1E3D;   // 017075 MOD := SC3 OR BM27
        private const int AccpRdywClr = 0x1E40;   // 017100 MOD := SC3 ANDCA BM27
        private const int Giveint1 = 0x2B20;      // 025440
        private const int Sc10 = 19, Sc11 = 20, Sc12 = 21;
        private const uint RunningModus = 0x00420047u;   // LOCK_COM1+1 reads this on the ladder

        private static CpuND5000UC Create(out StubAccpController accp)
        {
            CpuND5000UC cpu = new CpuND5000UC();
            cpu.Cs.LoadImage(Path.Combine(TestContext.CurrentContext.TestDirectory, "MC", "MICRO-5800-B30.DATA"));
            cpu.Memory = new ArrayMicroMemory(64 * 1024);
            accp = new StubAccpController(cpu.Regs.Access);
            cpu.Regs.Mod = RunningModus;
            cpu.Regs.Access.AccpTrap = false;
            return cpu;
        }

        [Test]
        public void TheRunningModus_DoesNotReadAsAccptrap()
        {
            Assert.That(AccessModule.AccpTrapModusBit, Is.EqualTo(23), "BM27 (octal) = bit 23 - ACCP_RDYW 017075/017100");
            Assert.That((RunningModus >> AccessModule.AccpTrapModusBit) & 1u, Is.EqualTo(0u),
                "the modus the microcode runs with (0x00420047) must NOT carry ACCPTRAP, or every doorbell becomes a command");
            Assert.That((RunningModus >> 17) & 1u, Is.EqualTo(1u),
                "bit 17 IS set in the running modus - which is exactly why it cannot be ACCPTRAP");
        }

        [Test]
        public void AccpRdyw_SetsAccptrapForTheCommand_AndClearsItAfter()
        {
            CpuND5000UC cpu = Create(out StubAccpController accp);
            cpu.Regs.Wrf[Sc11] = 0x0002;              // the ACCP command the wrapper sends (GetStatus)
            accp.EnqueueAobReply(0x1234, trap: false); // ACCP_WAITI after the command wants an answer word
            accp.EnqueueAobReply(0x5678, trap: false);
            cpu.State.Mpc = AccpRdyw;

            bool trapAtWrite = false;
            bool wrote = false;
            cpu.Regs.Access.OnAibWritten += v => { wrote = true; trapAtWrite = cpu.Regs.Access.AccpTrap; };

            bool sawSet = false, passedClear = false;
            for (int t = 0; t < 400 && !passedClear; t++)
            {
                cpu.Tick();
                if (cpu.State.Mpc == AccpRdywSet + 1 && cpu.Regs.Access.AccpTrap) sawSet = true;
                if (cpu.State.Mpc == AccpRdywClr + 1) passedClear = true;
            }

            TestContext.Out.WriteLine($"sawSet={sawSet} wrote={wrote} trapAtWrite={trapAtWrite} passedClear={passedClear} "
                + $"Mod=0x{cpu.Regs.Mod:X8} Mpc=0o{System.Convert.ToString(cpu.State.Mpc, 8)}");
            Assert.That(sawSet, Is.True, "017075 MOD := SC3 OR BM27 must set ACCPTRAP");
            Assert.That(wrote, Is.True, "the wrapper must reach ACCP_WRITE");
            Assert.That(trapAtWrite, Is.True, "the command word is written with ACCPTRAP set (command mode)");
            Assert.That(passedClear, Is.True, "the wrapper must reach 017100");
            Assert.That(cpu.Regs.Access.AccpTrap, Is.False, "017100 MOD := SC3 ANDCA BM27 must clear ACCPTRAP again");
            Assert.That(cpu.Regs.Mod, Is.EqualTo(RunningModus), "and restore the modus exactly");
        }

        [Test]
        public void Giveint1_Doorbell_IsWrittenWithAccptrapClear()
        {
            CpuND5000UC cpu = Create(out StubAccpController accp);
            cpu.Regs.Wrf[Sc10] = 0x0800;   // SC10 as GIVEINT leaves it (run672 trace: SC10 := RF2 = 0x800)
            cpu.Regs.Wrf[Sc12] = 0x001E;
            cpu.State.Mpc = Giveint1;

            List<(uint value, bool trap)> writes = new List<(uint, bool)>();
            cpu.Regs.Access.OnAibWritten += v => writes.Add((v, cpu.Regs.Access.AccpTrap));

            for (int t = 0; t < 200 && writes.Count == 0; t++) cpu.Tick();

            Assert.That(writes.Count, Is.EqualTo(1), "GIVEINT1 -> ACCP_WRITE must write exactly one AIB word");
            TestContext.Out.WriteLine($"doorbell=0x{writes[0].value:X4} accptrap={writes[0].trap} Mod=0x{cpu.Regs.Mod:X8}");
            Assert.That(writes[0].value, Is.EqualTo(0x8801u), "the doorbell frame the ladder trace shows (SC12 := SARG|SC10, then SARG|SC12)");
            Assert.That(writes[0].trap, Is.False, "the doorbell goes to the octobus: ACCPTRAP must be CLEAR at the write");
            Assert.That(cpu.Regs.Mod, Is.EqualTo(RunningModus), "GIVEINT never touches the modus");
        }
    }
}
