//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;
using NUnit.Framework;

namespace RetroCore.Machines.PCAT.Tests
{
    /// <summary>
    /// Diagnostic (run by name): the 486 CS4031 board started the way the app starts it, with
    /// a CMOS the app saved, then reset, as the machine.reset command does.
    /// </summary>
    /// <remarks>
    /// Seen 2026-11-09 in the app: after machine.reset the AMI BIOS sat in its memory test at
    /// F000:14E8-151A for minutes, POST code 15h, a black screen, and address 0 read FFFF (no
    /// memory there). The saved CMOS had 80h in byte 0Fh. This prints, after each step, the
    /// POST code, the CPU position and whether address 0 holds memory.
    /// </remarks>
    [TestFixture]
    public class PcAtAmiBoardRestartDiagnosticTests
    {
        [Test]
        [Explicit("diagnostic; needs the CMOS file the app saved, copied to retrocore-cmos-live.bin in the temp folder")]
        public void Diagnose_AmiBoard_ResetWithSavedCmos()
        {
            string cmosFile = Path.Combine(Path.GetTempPath(), "retrocore-cmos-live.bin");
            Assert.That(File.Exists(cmosFile), Is.True, "missing " + cmosFile);

            PcAt486Cs4031Machine machine = AmiCs4031Setup.NewBoard();
            Report(machine, "built");
            machine.Rtc.LoadNvramSnapshot(File.ReadAllBytes(cmosFile));
            machine.Reset();
            Report(machine, "CMOS loaded, reset");
            for (int step = 1; step <= 6; step++)
            {
                machine.Run(50_000_000);
                Report(machine, "after " + (step * 50) + " M instructions");
            }

            machine.Reset();
            Report(machine, "machine.reset");
            for (int step = 1; step <= 6; step++)
            {
                machine.Run(50_000_000);
                Report(machine, "after reset, " + (step * 50) + " M instructions");
            }
        }

        private static void Report(PcAt486Cs4031Machine machine, string when)
        {
            ref RetroCore.CPU.Intelx86.CpuState8086 s = ref machine.Cpu80x86.Registers.State;
            machine.Bus.WriteMemory(0, 0x5A);
            byte back = machine.Bus.ReadMemory(0);
            TestContext.Progress.WriteLine(when + ": POST " + machine.PostPort.LastPostCode.ToString("X2")
                + " at " + s.CS.ToString("X4") + ":" + s.InstructionStartEip.ToString("X4")
                + ", CMOS 0F = " + machine.Rtc.ReadRegisterDirect(0x0F).ToString("X2")
                + ", address 0 " + (back == 0x5A ? "holds memory" : "reads " + back.ToString("X2")));
        }
    }
}
