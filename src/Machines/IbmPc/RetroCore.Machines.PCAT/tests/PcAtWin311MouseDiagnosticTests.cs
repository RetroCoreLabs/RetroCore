//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;
using System.Text;
using RetroCore.Abstractions.Machines;
using RetroCore.Abstractions.Paths;
using RetroCore.Machines.Base;
using NUnit.Framework;
using RetroCore.Testing;

namespace RetroCore.Machines.PCAT.Tests
{
    /// <summary>
    /// Diagnostic (run by name): what Windows 3.11 does on the serial ports while it looks for a
    /// mouse, on the 486 CS4031 board with the Microsoft serial mouse on COM1.
    /// </summary>
    /// <remarks>
    /// Seen 2026-11-09: Windows Setup reported "No mouse or other pointing device" and Windows'
    /// own mouse driver drew no pointer, with the mouse on COM1, where QNX 4 finds it. A first run
    /// showed Windows never touching COM1, only COM2. This boots a copy of the installed disk,
    /// types win /s and writes, from power-on, every access to COM1 (3F8-3FF) and COM2
    /// (2F8-2FF) in order, with the instruction count and the code that made it, plus the BIOS
    /// serial port table at the DOS prompt, to retrocore-win311-mouse-probe.txt in the temp
    /// folder. The same access repeated from the same code is folded into one line.
    /// </remarks>
    [TestFixture]
    public class PcAtWin311MouseDiagnosticTests
    {
        [Test]
        [Explicit("diagnostic OS start; needs unittest-msdos-6.22-windows-3.11-ami486.img, an installed Windows 3.11, in the PC/AT HardDisks folder")]
        public void Diagnose_Win311_SerialMouseProbe_OnAmi486Board()
        {
            string disk = Path.Combine(RetroCorePaths.GetMachineMediaRoot(typeof(PcAt386Machine)), "HardDisks", "unittest-msdos-6.22-windows-3.11-ami486.img");
            Assert.That(File.Exists(disk), Is.True, "missing " + disk);

            PcAt486Cs4031Machine machine = AmiCs4031Setup.PreparedBoard("1.44", disk);
            Assert.That(machine.SerialConnectionOf(0), Is.EqualTo("mouse"), "the board comes with the mouse on COM1");

            string copy = Path.Combine(Path.GetTempPath(), "retrocore-win311-mouse-" + Guid.NewGuid().ToString("N") + ".img");
            File.Copy(disk, copy);
            OsTestReport.Current?.Media("disk image (the run used a temp copy)", disk);
            File.SetAttributes(copy, FileAttributes.Normal);
            StringBuilder log = new StringBuilder();
            int lines = 0;
            string last = string.Empty;
            int repeats = 0;
            try
            {
                Assert.That(machine.MountHardDiskFile(0, copy), Is.True);

                machine.Bus.IOAccessed += (ushort port, byte value, bool isWrite, string dev) =>
                {
                    bool com1 = port >= 0x3F8 && port <= 0x3FF;
                    bool com2 = port >= 0x2F8 && port <= 0x2FF;
                    if ((!com1 && !com2) || lines >= 30000)
                    {
                        return;
                    }
                    ref RetroCore.CPU.Intelx86.CpuState8086 s = ref machine.Cpu80x86.Registers.State;
                    string key = (isWrite ? "OUT " : "IN  ") + port.ToString("X3") + " " + value.ToString("X2") + "  "
                        + s.CS.ToString("X4") + ":" + s.InstructionStartEip.ToString("X4") + ((s.CR0 & 1u) != 0 ? " prot" : " real");

                    // The same access again from the same code is a polling loop: count it, do not repeat it.
                    if (key == last)
                    {
                        repeats++;
                        return;
                    }
                    if (repeats > 0)
                    {
                        log.Append("            (the line above ").Append(repeats).Append(" more times)\n");
                        repeats = 0;
                    }
                    last = key;
                    lines++;
                    log.Append(s.TotalInstructionsExecuted.ToString().PadLeft(11)).Append(' ').Append(key).Append('\n');
                };

                machine.Reset();
                string screen = AmiCs4031Setup.RunUntil(machine, "C:\\>", 400);
                Assert.That(screen.Contains("C:\\>"), Is.True, "DOS prompt. Screen:\n" + screen);

                // The BIOS's table of serial port addresses (0040:0000, four words) and the
                // equipment word (0040:0010), as DOS and Windows see them.
                log.Append("BIOS serial table at the DOS prompt:");
                for (uint a = 0x400; a < 0x408; a += 2)
                {
                    log.Append(' ').Append(((machine.Bus.ReadMemory(a + 1) << 8) | machine.Bus.ReadMemory(a)).ToString("X4"));
                }
                log.Append(", equipment word ").Append(((machine.Bus.ReadMemory(0x411) << 8) | machine.Bus.ReadMemory(0x410)).ToString("X4")).Append('\n');


                IInputMachine input = machine;
                string command = "win /s\r";
                for (int i = 0; i < command.Length; i++)
                {
                    input.TextInput(command[i]);
                    machine.Run(200_000);
                }
                for (int chunk = 0; chunk < 600; chunk++)
                {
                    // Once Windows has had time to start, move the mouse now and then: the
                    // driver should take an interrupt and read three bytes from COM1 each time.
                    if (chunk >= 300 && chunk % 50 == 0)
                    {
                        uint[] before = CopyFrame(machine);
                        if (chunk == 300)
                        {
                            WriteFrame(machine, before, "retrocore-win311-mouse-before.png");
                        }
                        log.Append("MOVE 10,10 at instr ").Append(machine.Cpu80x86.Registers.State.TotalInstructionsExecuted).Append('\n');
                        machine.MovePointer(10, 10, button1: false, button2: false);
                        machine.Run(1_000_000);
                        chunk++;
                        uint[] after = CopyFrame(machine);
                        int changed = 0;
                        int minX = int.MaxValue, minY = int.MaxValue, maxX = -1, maxY = -1;
                        int width = machine.Video.Capabilities.Width;
                        for (int i = 0; i < after.Length && i < before.Length; i++)
                        {
                            if (after[i] != before[i])
                            {
                                changed++;
                                int x = i % width;
                                int y = i / width;
                                if (x < minX) minX = x;
                                if (y < minY) minY = y;
                                if (x > maxX) maxX = x;
                                if (y > maxY) maxY = y;
                            }
                        }
                        log.Append("  frame ").Append(width).Append('x').Append(machine.Video.Capabilities.Height)
                            .Append(": ").Append(changed).Append(" pixels changed");
                        if (changed > 0)
                        {
                            log.Append(", inside ").Append(minX).Append(',').Append(minY).Append(" to ").Append(maxX).Append(',').Append(maxY);
                        }
                        log.Append('\n');
                    }
                    machine.Run(1_000_000);
                }
                WriteFrame(machine, CopyFrame(machine), "retrocore-win311-mouse-after.png");
                if (repeats > 0)
                {
                    log.Append("            (the line above ").Append(repeats).Append(" more times)\n");
                }
                log.Append("END instr ").Append(machine.Cpu80x86.Registers.State.TotalInstructionsExecuted).Append(", COM1 is ")
                    .Append(machine.SerialConnectionOf(0)).Append('\n');
            }
            finally
            {
                machine.UnmountHardDisk(0);
                try { File.Delete(copy); } catch (IOException) { }
                File.WriteAllText(Path.Combine(Path.GetTempPath(), "retrocore-win311-mouse-probe.txt"), log.ToString());
            }
            TestContext.Progress.WriteLine(lines + " serial port accesses logged");
        }

        // The frame as it is now, copied (the card may reuse its buffer).
        private static uint[] CopyFrame(PcAtMachineBase machine)
        {
            uint[]? frame = machine.Video.GetDisplayBuffer();
            Assert.That(frame, Is.Not.Null, "the card returned no frame");
            int count = machine.Video.Capabilities.Width * machine.Video.Capabilities.Height;
            uint[] copy = new uint[count];
            Array.Copy(frame!, copy, count);
            return copy;
        }

        // Writes the frame as a PNG in the temp folder.
        private static void WriteFrame(PcAtMachineBase machine, uint[] frame, string name)
        {
            RetroCore.Machines.Sun4m.Tests.FrameProof.WritePng(Path.Combine(Path.GetTempPath(), name), frame,
                machine.Video.Capabilities.Width, machine.Video.Capabilities.Height);
        }
    }
}
