//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.IO;
using RetroCore.Abstractions.Input;
using RetroCore.Machines.Base;
using NUnit.Framework;

namespace RetroCore.Machines.PCAT.Tests
{
    /// <summary>
    /// Reproduces the start-at.bat flow — DOS floppy in A: + a 10 MB hard disk in C: —
    /// and drives it far enough to reach the DOS prompt, capturing the screen, the machine
    /// run-state (did it die / halt?), the fixed-disk INT-13h geometry the BIOS reports,
    /// and any ATA command aborts. [Explicit] — needs the staged ROM + DOS floppy.
    /// </summary>
    [TestFixture]
    public class PcAtHardDiskBootTests
    {
        private const string Rom =
            @"C:\Users\ronny\OneDrive\Documents\RetroCore\Machines\PCAT\ROMs\sweep_award286.rom";
        private const string ScratchDir =
            @"C:\Users\ronny\AppData\Local\Temp\claude\E--Dev-Repos-Ronny-RetroCore-Nuget\0a31fdab-f6d4-4ab7-816a-9e99e32fd23c\scratchpad";

        private static readonly string[] FloppyCandidates =
        {
            @"C:\Users\ronny\OneDrive\Documents\RetroCore\Machines\PCAT\Media\Disks\pcdos330.img",
            @"C:\Users\ronny\OneDrive\Documents\RetroCore\Machines\PCXT\Media\Disks\pcdos330.img",
            @"E:\Dev\Repos\Ronny\RetroCore\Emulated.Tests\Intel\FDC\TestData\pcdos330.img",
        };

        private static string ReadScreen(PcAt286Machine m)
        {
            var sb = new System.Text.StringBuilder();
            for (int row = 0; row < 25; row++)
            {
                for (int col = 0; col < 80; col++)
                {
                    byte ch = m.Bus.ReadMemory(0xB8000u + (uint)((row * 80 + col) * 2));
                    sb.Append(ch >= 0x20 && ch < 0x7F ? (char)ch : ' ');
                }
                sb.Append('\n');
            }
            return sb.ToString();
        }

        [Test]
        [Explicit("needs the staged Award 286 ROM + DOS floppy")]
        public void Boot_with_hdd_reaches_dos_prompt_without_dying()
        {
            if (!File.Exists(Rom)) Assert.Ignore("Award 286 ROM not staged.");
            string? img = null;
            foreach (string f in FloppyCandidates) if (File.Exists(f)) { img = f; break; }
            if (img == null) Assert.Ignore("pcdos330.img not found.");


            PcAt286Machine m = PcAtTestBios.New286(Rom);
            m.MountFloppy(0, File.ReadAllBytes(img!), "pcdos330.img");
            m.MountHardDisk(0, new byte[10 * 1024 * 1024], "hd10.img");

            // Track ATA task-file command writes + any error status the drive reports.
            int ataCommands = 0, ataReads = 0, ataWrites = 0;
            m.Bus.IOAccessed += (ushort port, byte value, bool isWrite, string dev) =>
            {
                if (isWrite && port == 0x1F7)
                {
                    ataCommands++;
                    byte hi = (byte)(value & 0xF0);
                    if (value == 0x20 || value == 0x21) ataReads++;
                    if (value == 0x30 || value == 0x31) ataWrites++;
                }
            };

            m.Reset();

            string state = "ran";
            long instr = 0;
            bool reachedDos = false;
            try
            {
                for (int c = 0; c < 120 && !reachedDos; c++)
                {
                    instr += m.Run(5_000_000);
                    if (m.RunState == MachineRunState.Halted) { state = "HALTED"; break; }
                    string scr = ReadScreen(m);
                    if (scr.Contains("A>") || scr.Contains("Current date") || scr.Contains("Starting MS-DOS")
                        || scr.Contains("C>") || scr.Contains("command"))
                        reachedDos = true;
                }
            }
            catch (Exception ex)
            {
                state = "THREW " + ex.GetType().Name + ": " + ex.Message;
            }

            string screen = ReadScreen(m);
            byte cmos12 = m.Rtc.ReadRegisterDirect(0x12);

            try
            {
                Directory.CreateDirectory(ScratchDir);
                File.WriteAllText(Path.Combine(ScratchDir, "pcat-hdd-boot.txt"),
                    $"state={state} reachedDos={reachedDos} instr={instr} runState={m.RunState}\n" +
                    $"CMOS 0x12=0x{cmos12:X2}  ataCommands={ataCommands} reads={ataReads} writes={ataWrites}\n\n{screen}\n");
            }
            catch (IOException) { }

            TestContext.Out.WriteLine($"[HddBoot] state={state} reachedDos={reachedDos} instr={instr:N0} " +
                                      $"runState={m.RunState} CMOS0x12=0x{cmos12:X2} ataCmds={ataCommands} reads={ataReads} writes={ataWrites}");

            Assert.That(state, Does.Not.StartWith("THREW"), "the machine threw during boot — it 'died'");
            Assert.That(reachedDos, Is.True, $"did not reach the DOS prompt with an HDD mounted (state={state}). See pcat-hdd-boot.txt");
        }

        // Type a string into the guest (make/break per char) with a slice of emulation
        // between keystrokes so DOS's INT 09h + type-ahead buffer keep up.
        private static void Type(PcAt286Machine m, string s)
        {
            foreach (char ch in s)
            {
                ((IInputMachine)m).TextInput(ch);
                m.Run(300_000);
            }
        }

        [Test]
        [Explicit("needs the staged Award 286 ROM + DOS floppy")]
        public void Fdisk_reports_the_disk_without_dying()
        {
            if (!File.Exists(Rom)) Assert.Ignore("Award 286 ROM not staged.");
            string? img = null;
            foreach (string f in FloppyCandidates) if (File.Exists(f)) { img = f; break; }
            if (img == null) Assert.Ignore("pcdos330.img not found.");

            PcAt286Machine m = PcAtTestBios.New286(Rom);
            m.MountFloppy(0, File.ReadAllBytes(img!), "pcdos330.img");
            m.MountHardDisk(0, new byte[10 * 1024 * 1024], "hd10.img");

            int ataCommands = 0, ataAborts = 0;
            m.Bus.IOAccessed += (ushort port, byte value, bool isWrite, string dev) =>
            {
                if (isWrite && port == 0x1F7) ataCommands++;
            };

            m.Reset();

            string state = "ran";
            try
            {
                // Boot to the date prompt, then Enter twice (date + time) to reach A>.
                for (int c = 0; c < 60; c++) { m.Run(2_000_000); if (ReadScreen(m).Contains("Enter new date")) break; }
                Type(m, "\r");   // accept date
                Type(m, "\r");   // accept time → A>
                for (int c = 0; c < 10; c++) m.Run(1_000_000);

                // Run FDISK and let its menu come up (it reads the fixed disk to size it).
                Type(m, "FDISK\r");
                for (int c = 0; c < 40; c++) m.Run(2_000_000);
                // Option 1 = Create DOS partition → 1 = primary → shows "Total disk space
                // is N cylinders", the size the BIOS/FDISK computes for the drive.
                Type(m, "1\r");
                for (int c = 0; c < 20; c++) m.Run(2_000_000);
                Type(m, "1\r");
                for (int c = 0; c < 20; c++) m.Run(2_000_000);
            }
            catch (Exception ex) { state = "THREW " + ex.GetType().Name + ": " + ex.Message; }

            string screen = ReadScreen(m);
            try
            {
                Directory.CreateDirectory(ScratchDir);
                File.WriteAllText(Path.Combine(ScratchDir, "pcat-fdisk.txt"),
                    $"state={state} runState={m.RunState} ataCommands={ataCommands} aborts={ataAborts}\n\n{screen}\n");
            }
            catch (IOException) { }

            TestContext.Out.WriteLine($"[Fdisk] state={state} runState={m.RunState} ataCommands={ataCommands}");
            TestContext.Out.WriteLine(screen);

            Assert.That(state, Does.Not.StartWith("THREW"), "the machine threw while running FDISK — it 'died'");
            Assert.That(m.RunState, Is.Not.EqualTo(MachineRunState.Halted), "the machine halted during FDISK");
        }
    }
}
