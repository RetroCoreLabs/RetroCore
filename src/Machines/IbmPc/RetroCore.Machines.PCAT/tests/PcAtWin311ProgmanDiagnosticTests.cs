//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;
using System.Text;
using RetroCore.Abstractions.Paths;
using RetroCore.Machines.Base;
using NUnit.Framework;
using RetroCore.Testing;

namespace RetroCore.Machines.PCAT.Tests
{
    /// <summary>
    /// Diagnostic (run by name): the processor faults Windows 3.11 takes in standard mode up to
    /// the "PROGMAN: An error has occurred in your application" box, on the 486 CS4031 board.
    /// </summary>
    /// <remarks>
    /// Seen 2026-11-09, in the front end and in this test: win /s puts up that box; after Ignore
    /// Windows runs. Windows takes some faults on purpose (a segment not present, 0Bh, is how
    /// it loads code when first called), so every fault is logged in order, and the last ones
    /// before the box are the ones to read. Written to retrocore-win311-progman-faults.txt in
    /// the temp folder: vector, CS:EIP, the 12 code bytes there and the registers.
    /// </remarks>
    [TestFixture]
    public class PcAtWin311ProgmanDiagnosticTests
    {
        [Test]
        [Explicit("diagnostic OS start; needs unittest-msdos-6.22-windows-3.11-ami486.img, an installed Windows 3.11, in the PC/AT HardDisks folder")]
        public void Diagnose_Win311_ProgmanFault_OnAmi486Board()
        {
            RunWindows("win /s\r", "retrocore-win311-progman", 20000);
        }

        /// <summary>
        /// Diagnostic (run by name): plain win, 386 enhanced mode, up to Program Manager.
        /// </summary>
        /// <remarks>
        /// <para>Enhanced mode runs DOS in virtual-8086 mode and takes a fault for every I/O port
        /// and privileged instruction there, so only the LAST faults are kept (a ring of 4000),
        /// and each switch of protected mode on or off (CR0 bit 0) is logged. Written to
        /// retrocore-win311-enhanced-faults.txt and retrocore-win311-enhanced.png in the temp
        /// folder, with the screen at the end.</para>
        /// <para>Until 2026-11-09 plain win showed the logo and went back to DOS: the trapped
        /// instructions saved the address of the instruction after them, so Windows emulated
        /// the wrong one. To trace a failure, pass a window to RunWindows (traceFrom, traceTo):
        /// it steps from traceFrom and stops at the instruction that switches protected mode
        /// off.</para>
        /// </remarks>
        [Test]
        [Explicit("diagnostic OS start; needs unittest-msdos-6.22-windows-3.11-ami486.img, an installed Windows 3.11, in the PC/AT HardDisks folder")]
        public void Diagnose_Win311_EnhancedMode_OnAmi486Board()
        {
            RunWindows("win\r", "retrocore-win311-enhanced", 4000);
        }

        // Starts DOS from the Windows disk, types the command and logs the processor faults
        // (vectors 0-1Fh in protected mode), keeping the last ringSize of them.
        private static void RunWindows(string command, string outputName, int ringSize, long traceFrom = 0, long traceTo = 0)
        {
            string disk = Path.Combine(RetroCorePaths.GetMachineMediaRoot(typeof(PcAt386Machine)), "HardDisks", "unittest-msdos-6.22-windows-3.11-ami486.img");
            Assert.That(File.Exists(disk), Is.True, "missing " + disk);

            PcAt486Cs4031Machine machine = AmiCs4031Setup.PreparedBoard("1.44", disk);
            string copy = Path.Combine(Path.GetTempPath(), outputName + "-" + Guid.NewGuid().ToString("N") + ".img");
            File.Copy(disk, copy);
            OsTestReport.Current?.Media("disk image (the run used a temp copy)", disk);
            File.SetAttributes(copy, FileAttributes.Normal);
            string[] ring = new string[ringSize];
            long lines = 0;
            StringBuilder marks = new StringBuilder();
            StringBuilder steps = new StringBuilder();
            string screen = string.Empty;
            try
            {
                Assert.That(machine.MountHardDiskFile(0, copy), Is.True);
                machine.Reset();
                screen = AmiCs4031Setup.RunUntil(machine, "C:\\>", 400);
                Assert.That(screen.Contains("C:\\>"), Is.True, "DOS prompt. Screen:\n" + screen);

                RetroCore.CPU.Intelx86.Cpu8086.DebugVectorRaised = (byte vector) =>
                {
                    ref RetroCore.CPU.Intelx86.CpuState8086 st = ref machine.Cpu80x86.Registers.State;
                    // Protected mode, the vectors the processor raises (0-1Fh). The master
                    // interrupt controller may keep its real-mode base 08h, so a timer or
                    // keyboard interrupt can show here as 08h or 09h; the code at CS:EIP says.
                    if ((st.CR0 & 1u) == 0 || vector >= 0x20)
                    {
                        return;
                    }
                    StringBuilder line = new StringBuilder();
                    line.Append(st.TotalInstructionsExecuted.ToString().PadLeft(11)).Append(" vector ").Append(vector.ToString("X2"))
                        .Append(st.Vm ? " V86" : " PM ")
                        .Append(" at ").Append(st.CS.ToString("X4")).Append(':').Append(st.InstructionStartEip.ToString("X8"))
                        .Append(" (CS base ").Append(st.CsBase.ToString("X8")).Append(") code");
                    for (uint b = 0; b < 12; b++)
                    {
                        line.Append(' ').Append(PcAtXenixDiagnosticTests.ReadLinear(machine, st.CsBase + st.InstructionStartEip + b).ToString("X2"));
                    }
                    line.Append(" | AX=").Append(st.EAX.ToString("X8")).Append(" BX=").Append(st.EBX.ToString("X8"))
                        .Append(" CX=").Append(st.ECX.ToString("X8")).Append(" DX=").Append(st.EDX.ToString("X8"))
                        .Append(" SI=").Append(st.ESI.ToString("X8")).Append(" DI=").Append(st.EDI.ToString("X8"))
                        .Append(" BP=").Append(st.EBP.ToString("X8")).Append(" SP=").Append(st.ESP.ToString("X8"))
                        .Append(" DS=").Append(st.DS.ToString("X4")).Append(" ES=").Append(st.ES.ToString("X4"))
                        .Append(" SS=").Append(st.SS.ToString("X4")).Append(" FS=").Append(st.FS.ToString("X4"))
                        .Append(" GS=").Append(st.GS.ToString("X4")).Append(" CR0=").Append(st.CR0.ToString("X8"))
                        .Append(" EFLAGS=").Append(machine.Cpu80x86.Registers.EFLAGS.ToString("X8"))
                        .Append(" ESP at start ").Append(st.InstructionStartEsp.ToString("X8")).Append(" stack");
                    // Ten dwords from the stack top the instruction started with (an IRET's
                    // frame: EIP, CS, EFLAGS, then ESP, SS, ES, DS, FS, GS for a return to
                    // virtual-8086 mode).
                    for (uint w = 0; w < 10; w++)
                    {
                        uint a = st.SsBase + st.InstructionStartEsp + w * 4;
                        uint v = (uint)(PcAtXenixDiagnosticTests.ReadLinear(machine, a)
                            | (PcAtXenixDiagnosticTests.ReadLinear(machine, a + 1) << 8)
                            | (PcAtXenixDiagnosticTests.ReadLinear(machine, a + 2) << 16)
                            | (PcAtXenixDiagnosticTests.ReadLinear(machine, a + 3) << 24));
                        line.Append(' ').Append(v.ToString("X8"));
                    }
                    ring[lines % ringSize] = line.ToString();
                    lines++;
                };

                IInputMachine input = machine;
                for (int i = 0; i < command.Length; i++)
                {
                    input.TextInput(command[i]);
                    machine.Run(200_000);
                }
                bool wasProtected = false;
                bool traced = false;
                for (int chunk = 0; chunk < 4000; chunk++)
                {
                    if (traceTo > 0 && !traced && machine.Cpu80x86.Registers.State.TotalInstructionsExecuted + 100_000 >= traceFrom)
                    {
                        // Step one instruction at a time from traceFrom, keep the last
                        // StepRing of them, and stop at traceTo or at the instruction that
                        // switches protected mode off (CR0 bit 0 going from 1 to 0), whichever
                        // comes first. The check every 100 000 instructions only says roughly
                        // when the switch happened; this finds the instruction.
                        traced = true;
                        long gap = traceFrom - (long)machine.Cpu80x86.Registers.State.TotalInstructionsExecuted;
                        if (gap > 0)
                        {
                            machine.Run((int)gap);
                        }
                        const int StepRing = 6000;
                        string[] stepRing = new string[StepRing];
                        long stepCount = 0;
                        StringBuilder one = new StringBuilder();
                        bool peBefore = (machine.Cpu80x86.Registers.State.CR0 & 1u) != 0;
                        while ((long)machine.Cpu80x86.Registers.State.TotalInstructionsExecuted < traceTo)
                        {
                            one.Clear();
                            TraceLine(machine, one);
                            stepRing[stepCount % StepRing] = one.ToString();
                            stepCount++;
                            machine.Run(1);
                            bool peNow = (machine.Cpu80x86.Registers.State.CR0 & 1u) != 0;
                            if (peBefore && !peNow)
                            {
                                one.Clear();
                                TraceLine(machine, one);
                                stepRing[stepCount % StepRing] = "  (protected mode is now OFF)" + one.ToString();
                                stepCount++;
                                break;
                            }
                            peBefore = peNow;
                        }
                        long firstStep = stepCount > StepRing ? stepCount - StepRing : 0;
                        for (long i = firstStep; i < stepCount; i++)
                        {
                            steps.Append(stepRing[i % StepRing]);
                        }
                        continue;
                    }
                    // Small steps, so a switch of mode is placed closely.
                    machine.Run(100_000);
                    ref RetroCore.CPU.Intelx86.CpuState8086 st = ref machine.Cpu80x86.Registers.State;
                    bool isProtected = (st.CR0 & 1u) != 0;
                    if (isProtected != wasProtected)
                    {
                        marks.Append(st.TotalInstructionsExecuted.ToString().PadLeft(11)).Append(isProtected ? " protected mode ON" : " protected mode OFF")
                            .Append(" at ").Append(st.CS.ToString("X4")).Append(':').Append(st.EIP.ToString("X8"))
                            .Append(" (faults so far ").Append(lines).Append(")\n");
                        wasProtected = isProtected;
                    }
                }
                screen = AmiCs4031Setup.ReadScreen(machine);
            }
            finally
            {
                RetroCore.CPU.Intelx86.Cpu8086.DebugVectorRaised = null;
                machine.UnmountHardDisk(0);
                try { File.Delete(copy); } catch (IOException) { }
                StringBuilder log = new StringBuilder();
                log.Append(lines).Append(" faults in all; the last ").Append(Math.Min(lines, ringSize)).Append(" follow\n");
                long first = lines > ringSize ? lines - ringSize : 0;
                for (long i = first; i < lines; i++)
                {
                    log.Append(ring[i % ringSize]).Append('\n');
                }
                log.Append("\nprotected mode switches (checked every 100 000 instructions):\n").Append(marks);
                log.Append("\ninstructions stepped one at a time (count, CS:EIP, code, registers, stack):\n").Append(steps);
                log.Append("\nscreen at the end:\n").Append(screen).Append('\n');
                File.WriteAllText(Path.Combine(Path.GetTempPath(), outputName + "-faults.txt"), log.ToString());
                RetroCore.Machines.Sun4m.Tests.FrameProof.WritePng(Path.Combine(Path.GetTempPath(), outputName + ".png"),
                    machine.Video.GetDisplayBuffer()!, machine.Video.Capabilities.Width, machine.Video.Capabilities.Height);
            }
            TestContext.Progress.WriteLine(lines + " faults logged");
        }

        // One stepped instruction: where it is, its bytes, the registers and the stack top.
        private static void TraceLine(PcAtMachineBase machine, StringBuilder steps)
        {
            ref RetroCore.CPU.Intelx86.CpuState8086 st = ref machine.Cpu80x86.Registers.State;
            steps.Append(st.TotalInstructionsExecuted.ToString().PadLeft(11)).Append(st.Vm ? " V86 " : ((st.CR0 & 1u) != 0 ? " PM  " : " RM  "))
                .Append(st.CS.ToString("X4")).Append(':').Append(st.EIP.ToString("X8")).Append(' ');
            for (uint b = 0; b < 8; b++)
            {
                steps.Append(PcAtXenixDiagnosticTests.ReadLinear(machine, st.CsBase + st.EIP + b).ToString("X2"));
            }
            steps.Append(" EAX=").Append(st.EAX.ToString("X8")).Append(" EBX=").Append(st.EBX.ToString("X8"))
                .Append(" ECX=").Append(st.ECX.ToString("X8")).Append(" EDX=").Append(st.EDX.ToString("X8"))
                .Append(" ESI=").Append(st.ESI.ToString("X8")).Append(" EDI=").Append(st.EDI.ToString("X8"))
                .Append(" EBP=").Append(st.EBP.ToString("X8")).Append(" SS=").Append(st.SS.ToString("X4"))
                .Append(" SSbase=").Append(st.SsBase.ToString("X8")).Append(" ESP=").Append(st.ESP.ToString("X8"))
                .Append(" DS=").Append(st.DS.ToString("X4")).Append(" ES=").Append(st.ES.ToString("X4"))
                .Append(" CR0=").Append(st.CR0.ToString("X8")).Append(" stack");
            for (uint w = 0; w < 4; w++)
            {
                uint a = st.SsBase + st.ESP + w * 4;
                uint v = (uint)(PcAtXenixDiagnosticTests.ReadLinear(machine, a)
                    | (PcAtXenixDiagnosticTests.ReadLinear(machine, a + 1) << 8)
                    | (PcAtXenixDiagnosticTests.ReadLinear(machine, a + 2) << 16)
                    | (PcAtXenixDiagnosticTests.ReadLinear(machine, a + 3) << 24));
                steps.Append(' ').Append(v.ToString("X8"));
            }
            steps.Append('\n');
        }
    }
}
