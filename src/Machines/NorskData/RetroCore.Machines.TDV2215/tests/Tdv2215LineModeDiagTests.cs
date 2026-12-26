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
    /// Which setup parameter bit takes the line out of online mode. A saved setup memory had parameter
    /// byte 3 = 0xE1 (factory 0x23) and the firmware's line-mode byte at 0x5DF8 read 0, so every key
    /// was dropped. The U33 routine at 0x40B2 derives that byte from the parameters; this boots with
    /// each differing bit flipped and reads the result, then opens the Communication Switches page to
    /// name the switches.
    /// </summary>
    [TestFixture]
    public class Tdv2215LineModeDiagTests
    {
        private const ushort LineModeCell = 0x5DF8;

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

        private static string Screen(TDV2215Machine machine)
        {
            StringBuilder screen = new StringBuilder();
            for (int row = 0; row < 25; row++)
            {
                screen.Append(row.ToString("D2")).Append(": ").Append(machine.Display.GetRowText(row).TrimEnd('.')).Append('\n');
            }
            return screen.ToString();
        }

        private static byte LineModeAfterBoot(byte parameterByte3)
        {
            TDV2215Machine machine = TestMachine.New();
            machine.ProgramFactorySetupMemory();
            machine.Earom.ProgramPackedByte(3, parameterByte3);
            machine.Reset();
            machine.Run(6_000_000);
            return machine.MemoryMap.PeekByte(LineModeCell);
        }

        [Test]
        public void FactoryParameters_BootLocal()
        {
            // 1 = local: keys echo on the screen and nothing goes out. Online (2) is a setup choice.
            Assert.That(LineModeAfterBoot(0x23), Is.EqualTo(1), "factory parameters boot the line in local mode (1)");
        }

        [Test]
        public void OnlineSwitch_SetToOnline_BootsOnline()
        {
            // Communication Switches, row "Online": choices "Online" / "Toggle" (factory Toggle).
            // ENTER opens the choice list on row 24, Left picks "Online", ENTER takes it, ESC ESC
            // leaves setup and the U33 routine recomputes the line mode.
            TDV2215Machine machine = TestMachine.New();
            machine.ProgramFactorySetupMemory();
            machine.Reset();
            machine.Run(3_000_000);
            Chord(machine, HostKey.M);
            machine.Run(300_000);
            Chord(machine, HostKey.M);
            machine.Run(6_000_000);
            Tap(machine, HostKey.Down, 1_000_000);
            Tap(machine, HostKey.Down, 1_000_000);
            Tap(machine, HostKey.NumPadEnter, 6_000_000);
            Assert.That(machine.Display.GetRowText(0), Does.Contain("C o m m u n i c a t i o n"));
            Tap(machine, HostKey.Down, 600_000);
            Tap(machine, HostKey.Down, 600_000);
            Tap(machine, HostKey.NumPadEnter, 3_000_000);
            Tap(machine, HostKey.Left, 1_000_000);
            Tap(machine, HostKey.NumPadEnter, 3_000_000);
            string picked = machine.Display.GetRowText(4).TrimEnd('.');
            TestContext.Out.WriteLine("picked: " + picked);
            // ESC from the page returns to the CONFIGURATION MENU, ESC again shows the CONFIGURATION
            // EXIT menu; "Make Switches Permanent" (its first item) writes the setup memory and
            // leaves setup.
            Tap(machine, HostKey.Escape, 3_000_000);
            Tap(machine, HostKey.Escape, 3_000_000);
            TestContext.Out.WriteLine("after ESC ESC: mode " + machine.MemoryMap.PeekByte(LineModeCell) + " screen row 7: " + machine.Display.GetRowText(7).TrimEnd('.'));
            Tap(machine, HostKey.NumPadEnter, 40_000_000);
            TestContext.Out.WriteLine("after ENTER on the EXIT menu: mode " + machine.MemoryMap.PeekByte(LineModeCell) + " parameter byte 3 = 0x"
                + machine.Earom.ReadPackedByte(3).ToString("X2") + " screen row 7: " + machine.Display.GetRowText(7).TrimEnd('.'));
            Tap(machine, HostKey.Escape, 6_000_000);
            TestContext.Out.WriteLine("after a further ESC: mode " + machine.MemoryMap.PeekByte(LineModeCell) + " screen row 7: " + machine.Display.GetRowText(7).TrimEnd('.'));
            byte mode = machine.MemoryMap.PeekByte(LineModeCell);
            TestContext.Out.WriteLine("line mode after Online=Online: " + mode + "\n" + Screen(machine));
            Assert.That(picked, Does.Contain("Online").And.Not.Contain("Toggle"), "the Online switch must now read Online");
            Assert.That(mode, Is.EqualTo(2), "with the Online switch at Online the line mode must be online (2)");
        }

        [Test]
        public void WhichBitOfParameterByte3_KillsTheLineMode()
        {
            StringBuilder report = new StringBuilder();
            report.Append("byte3=0x23 (factory): line mode ").Append(LineModeAfterBoot(0x23)).Append('\n');
            report.Append("byte3=0xE1 (saved):   line mode ").Append(LineModeAfterBoot(0xE1)).Append('\n');
            // The three bits that differ: bit 1 cleared, bits 6 and 7 set.
            report.Append("bit1 cleared only:    line mode ").Append(LineModeAfterBoot(0x21)).Append('\n');
            report.Append("bit6 set only:        line mode ").Append(LineModeAfterBoot(0x63)).Append('\n');
            report.Append("bit7 set only:        line mode ").Append(LineModeAfterBoot(0xA3)).Append('\n');
            report.Append("bits6+7 set:          line mode ").Append(LineModeAfterBoot(0xE3)).Append('\n');
            TestContext.Out.WriteLine(report.ToString());
            Assert.That(LineModeAfterBoot(0xE1), Is.Not.EqualTo(2), "the saved image was expected to leave online mode");
        }

        [Test]
        [Explicit("Diagnostic: prints the Communication Switches page of the setup menu.")]
        public void CommunicationSwitchesPage_Printed()
        {
            TDV2215Machine machine = TestMachine.New();
            machine.ProgramFactorySetupMemory();
            machine.Reset();
            machine.Run(3_000_000);
            Chord(machine, HostKey.M);
            machine.Run(300_000);
            Chord(machine, HostKey.M);
            machine.Run(6_000_000);
            TestContext.Out.WriteLine("main menu:\n" + Screen(machine));

            Tap(machine, HostKey.Down, 1_000_000);
            Tap(machine, HostKey.Down, 1_000_000);
            Tap(machine, HostKey.NumPadEnter, 6_000_000);
            TestContext.Out.WriteLine("after Down, Down, ENTER:\n" + Screen(machine));

            Tap(machine, HostKey.Down, 1_000_000);
            Tap(machine, HostKey.NumPadEnter, 6_000_000);
            TestContext.Out.WriteLine("after Down, ENTER:\n" + Screen(machine));
        }
    }
}
