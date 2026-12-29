//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using NUnit.Framework;
using RetroCore.Testing;

namespace RetroCore.Machines.Amiga.Tests
{
    /// <summary>
    /// Real Kickstarts take the keys and the mouse. Needs the ROM files as
    /// <see cref="Amiga500KickstartPictureTests"/> does.
    /// </summary>
    [TestFixture]
    [Explicit("Runs a real Kickstart for many emulated seconds.")]
    public sealed class AmigaRealRomInputTests
    {
        // Offsets in the system's structures, from its own include files: exec/execbase.h (LibList),
        // exec/nodes.h and intuition/intuitionbase.h (MouseY, MouseX).
        private const uint LibraryList = 378;
        private const uint NodeName = 10;
        private const uint PointerY = 0x44;
        private const uint PointerX = 0x46;

        /// <summary>
        /// The ROM answers the power-up codes, and a key pressed later.
        /// </summary>
        /// <param name="version">The Kickstart version.</param>
        /// <param name="slowRam">Slow memory in kilobytes.</param>
        /// <param name="seconds">How long the ROM runs before the key.</param>
        [TestCase("1.3", 512, 10)]
        [TestCase("3.1.4", 1536, 12)]
        public void Kickstart_AnswersEachKey(string version, int slowRam, int seconds)
        {
            Amiga500Machine machine = new Amiga500Machine(slowRam, Amiga500KickstartPictureTests.Kickstart(version));
            TestRom.RunClocks(machine, seconds * 1000L * KeyboardReader.ClocksPerMillisecond);
            Assert.That(machine.Keyboard.IsAtRest, Is.True, "the power-up codes are all answered");

            machine.PressKey(0x20);
            long pressed = machine.Cpu.TotalCycles;
            long low = 0;
            long high = 0;
            while (high == 0 && machine.Cpu.TotalCycles - pressed < 10 * KeyboardReader.ClocksPerMillisecond)
            {
                TestRom.RunClocks(machine, 20);
                bool pulled = (machine.Bus.ReadMemory(0xBFEE01) & 0x40) != 0;
                if (pulled && low == 0) low = machine.Cpu.TotalCycles;
                if (!pulled && low != 0) high = machine.Cpu.TotalCycles;
            }
            TestContext.Out.WriteLine($"Data line pulled low {(low - pressed) / 7.09379:F0} us after the key, for {(high - low) / 7.09379:F0} us");
            Assert.That((high - low) / 7.09379, Is.GreaterThan(85), "the manual's shortest answer, in microseconds");
            TestRom.RunClocks(machine, KeyboardReader.ClocksPerMillisecond);
            Assert.That(machine.Keyboard.IsAtRest, Is.True, "the ROM answers the key");
        }

        /// <summary>
        /// Ctrl-D stops the start-up script of the disk; what is typed then is a command, and its answer
        /// is on the screen. The mouse moves the pointer of Intuition.
        /// </summary>
        /// <param name="version">The Kickstart version.</param>
        /// <param name="slowRam">Slow memory in kilobytes.</param>
        /// <param name="disk">The Workbench disk, under the folder of the test disks.</param>
        /// <param name="seconds">For how many seconds of the start Ctrl-D is pressed.</param>
        [TestCase("1.3", 512, "amiga-workbench/workbench-1.3-r34.20-a500-a2000-gb-disk1of2-workbench.adf", 40, TestName = "TypedCommandAndPointer_1_3")]
        public void Workbench_TakesTypedCommands_AndMovesThePointer(string version, int slowRam, string disk, int seconds)
        {
            Amiga500Machine machine = new Amiga500Machine(slowRam, Amiga500KickstartPictureTests.Kickstart(version));
            Amiga500WorkbenchTests.InsertDisk(machine, disk);
            // Ctrl-D twice a second from the moment the script can be running.
            for (int i = 0; i < seconds * 2; i++)
            {
                TestRom.RunClocks(machine, 500 * KeyboardReader.ClocksPerMillisecond);
                if (i < 10) continue;
                machine.PressKey(0x63);
                machine.SendKeyCode(0x22);
                TestRom.RunClocks(machine, 60 * KeyboardReader.ClocksPerMillisecond);
                machine.ReleaseKey(0x63);
                if (i % 20 == 0) OsTestReport.Current!.SaveScreen(machine.Display, "second " + (i / 2));
            }
            TestRom.RunClocks(machine, 1000 * KeyboardReader.ClocksPerMillisecond);
            OsTestReport.Current!.SaveScreen(machine.Display, "the script is stopped");
            int before = ScreenSum(machine);
            TestRom.RunClocks(machine, 1000 * KeyboardReader.ClocksPerMillisecond);
            Assert.That(ScreenSum(machine), Is.EqualTo(before), "nothing moves on the screen by itself");
            string command = "echo RetroCore\r";
            for (int i = 0; i < command.Length; i++) machine.TextInput(command[i]);
            TestRom.RunClocks(machine, 10_000 * KeyboardReader.ClocksPerMillisecond);
            OsTestReport.Current!.SaveScreen(machine.Display, "after the command");
            Assert.That(ScreenSum(machine), Is.Not.EqualTo(before), "the typed command is on the screen");

            uint intuition = FindLibrary(machine, "intuition.library");
            (int x, int y) = Pointer(machine, intuition);
            machine.MovePointer(60, 40, false, false);
            TestRom.RunClocks(machine, 200 * KeyboardReader.ClocksPerMillisecond);
            (int newX, int newY) = Pointer(machine, intuition);
            OsTestReport.Current!.SaveScreen(machine.Display, "after the move");
            TestContext.Out.WriteLine($"Pointer {x},{y} -> {newX},{newY}");
            Assert.That(newX, Is.GreaterThan(x));
            Assert.That(newY, Is.GreaterThan(y));
        }

        /// <summary>
        /// The 3.1.4 Workbench disk alone stops at a requester. A key answers it, and so does a click.
        /// </summary>
        /// <param name="withMouse">Click on Cancel; otherwise left Amiga and B are pressed.</param>
        [TestCase(false, TestName = "Requester_3_1_4_TakesAKey")]
        [TestCase(true, TestName = "Requester_3_1_4_TakesAClick")]
        public void Requester_IsAnswered(bool withMouse)
        {
            Amiga500Machine machine = new Amiga500Machine(1536, Amiga500KickstartPictureTests.Kickstart("3.1.4"));
            Amiga500WorkbenchTests.InsertDisk(machine, "amigaos-3.1.4/Workbench3_1_4.adf");
            TestRom.RunClocks(machine, 40_000 * KeyboardReader.ClocksPerMillisecond);
            OsTestReport.Current!.SaveScreen(machine.Display, "the requester");
            int before = ScreenSum(machine);
            TestRom.RunClocks(machine, 1000 * KeyboardReader.ClocksPerMillisecond);
            Assert.That(ScreenSum(machine), Is.EqualTo(before), "nothing moves on the screen by itself");

            if (withMouse)
            {
                // The middle of Cancel, measured on the saved picture: 286 dots and 108 lines from the
                // corner where the pointer starts.
                machine.MovePointer(286, 108, false, false);
                TestRom.RunClocks(machine, 500 * KeyboardReader.ClocksPerMillisecond);
                (int x, int y) = Pointer(machine, FindLibrary(machine, "intuition.library"));
                TestContext.Out.WriteLine($"Pointer at {x},{y}");
                OsTestReport.Current!.SaveScreen(machine.Display, "on Cancel");
                before = ScreenSum(machine);
                machine.MovePointer(0, 0, true, false);
                TestRom.RunClocks(machine, 200 * KeyboardReader.ClocksPerMillisecond);
                machine.MovePointer(0, 0, false, false);
            }
            else
            {
                machine.PressKey(0x66);
                TestRom.RunClocks(machine, 60 * KeyboardReader.ClocksPerMillisecond);
                machine.SendKeyCode(0x35);
                TestRom.RunClocks(machine, 100 * KeyboardReader.ClocksPerMillisecond);
                machine.ReleaseKey(0x66);
            }
            // The system may ask the same again at once, so the picture is looked at all the time.
            int changes = 0;
            for (int i = 0; i < 40; i++)
            {
                TestRom.RunClocks(machine, 100 * KeyboardReader.ClocksPerMillisecond);
                int now = ScreenSum(machine);
                if (now == before) continue;
                changes++;
                before = now;
                OsTestReport.Current!.SaveScreen(machine.Display, "change " + changes);
            }
            Assert.That(changes, Is.GreaterThan(0), "the requester is answered");
        }

        // One number for the whole picture, so that a failure does not print every dot.
        private static int ScreenSum(AmigaMachineBase machine)
        {
            uint[] picture = machine.Display.GetDisplayBuffer()!;
            HashCode sum = default;
            for (int i = 0; i < picture.Length; i++) sum.Add(picture[i]);
            return sum.ToHashCode();
        }

        internal static (int X, int Y) Pointer(AmigaMachineBase machine, uint intuition)
        {
            return ((short)machine.Bus.ReadMemory16(intuition + PointerX), (short)machine.Bus.ReadMemory16(intuition + PointerY));
        }

        internal static uint FindLibrary(AmigaMachineBase machine, string name)
        {
            uint exec = machine.Bus.ReadMemory32(4);
            uint node = machine.Bus.ReadMemory32(exec + LibraryList);
            for (int i = 0; i < 100 && machine.Bus.ReadMemory32(node) != 0; i++)
            {
                if (HasName(machine, machine.Bus.ReadMemory32(node + NodeName), name)) return node;
                node = machine.Bus.ReadMemory32(node);
            }
            throw new InvalidOperationException(name + " is not in the system's list of libraries.");
        }

        private static bool HasName(AmigaMachineBase machine, uint address, string name)
        {
            for (int i = 0; i < name.Length; i++)
            {
                if (machine.Bus.ReadMemory(address + (uint)i) != name[i]) return false;
            }
            return machine.Bus.ReadMemory(address + (uint)name.Length) == 0;
        }
    }
}
