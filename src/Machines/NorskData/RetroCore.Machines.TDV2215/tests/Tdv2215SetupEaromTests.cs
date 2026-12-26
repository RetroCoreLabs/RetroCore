//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Text;
using RetroCore.Abstractions.Input;
using NUnit.Framework;

namespace RetroCore.Machines.TDV2215.Tests
{
    /// <summary>
    /// What the setup screens do to the setup memory. A saved image from a real session had parameter
    /// byte 3 as 0xE1 instead of the factory 0x23, which takes the line out of online mode (the U33
    /// routine at 0x40B2 derives the line mode from it) so no key is ever sent. These tests tell
    /// whether the firmware rewrites parameters on its own, on leaving setup, or only when keys are
    /// pressed inside the menus.
    /// </summary>
    [TestFixture]
    public class Tdv2215SetupEaromTests
    {
        private static void Chord(TDV2215Machine machine, HostKey key)
        {
            machine.KeyDown(HostKey.LeftAlt);
            machine.KeyDown(key);
            machine.KeyUp(key);
            machine.KeyUp(HostKey.LeftAlt);
        }

        private static void Tap(TDV2215Machine machine, HostKey key, int instructions)
        {
            machine.KeyDown(key);
            machine.KeyUp(key);
            machine.Run(instructions);
        }

        private static string Parameters(TDV2215Machine machine)
        {
            StringBuilder text = new StringBuilder();
            for (int i = 0; i < 12; i++)
            {
                text.Append(machine.Earom.ReadPackedByte(i).ToString("X2")).Append(' ');
            }
            return text.ToString();
        }

        private static TDV2215Machine InSetup()
        {
            TDV2215Machine machine = TestMachine.New();
            machine.ProgramFactorySetupMemory();
            machine.Reset();
            machine.Run(3_000_000);
            Chord(machine, HostKey.M);
            machine.Run(300_000);
            Chord(machine, HostKey.M);
            machine.Run(6_000_000);
            Assert.That(machine.Display.GetRowText(7), Does.Contain("C O N F I G U R A T I O N"), "setup menu not open");
            return machine;
        }

        [Test]
        public void BootAlone_LeavesTheParametersAsProgrammed()
        {
            TDV2215Machine machine = TestMachine.New();
            machine.ProgramFactorySetupMemory();
            string before = Parameters(machine);
            machine.Reset();
            machine.Run(20_000_000);
            Assert.That(Parameters(machine), Is.EqualTo(before));
        }

        [Test]
        public void EnterAndLeaveSetup_WithEscape_LeavesTheParametersAsProgrammed()
        {
            TDV2215Machine machine = InSetup();
            string before = Parameters(machine);
            Tap(machine, HostKey.Escape, 6_000_000);
            TestContext.Out.WriteLine("before: " + before + "\nafter:  " + Parameters(machine));
            Assert.That(Parameters(machine), Is.EqualTo(before), "leaving setup with ESC must not rewrite the setup memory");
        }

        [Test]
        public void TypingLettersInTheSetupMenu_ReportsWhatChanges()
        {
            TDV2215Machine machine = InSetup();
            string before = Parameters(machine);

            // The keys a person types while thinking they are online: letters, ENTER, a few digits.
            HostKey[] keys = { HostKey.F, HostKey.D, HostKey.S, HostKey.A, HostKey.NumPadEnter, HostKey.P, HostKey.E, HostKey.D, HostKey.NumPadEnter, HostKey.D3, HostKey.NumPadEnter, HostKey.Escape, HostKey.Escape };
            for (int i = 0; i < keys.Length; i++)
            {
                Tap(machine, keys[i], 800_000);
            }
            machine.Run(6_000_000);

            StringBuilder screen = new StringBuilder();
            for (int row = 0; row < 25; row++)
            {
                screen.Append(row.ToString("D2")).Append(": ").Append(machine.Display.GetRowText(row).TrimEnd('.')).Append('\n');
            }
            TestContext.Out.WriteLine("before: " + before + "\nafter:  " + Parameters(machine) + "\n" + screen);
            Assert.That(Parameters(machine), Is.EqualTo(before), "typing in the setup menus changed the setup memory");
        }
    }
}
