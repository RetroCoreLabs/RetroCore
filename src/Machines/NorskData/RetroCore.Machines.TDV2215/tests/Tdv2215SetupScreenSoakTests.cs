//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Abstractions.Input;
using NUnit.Framework;

namespace RetroCore.Machines.TDV2215.Tests
{
    /// <summary>
    /// The setup screen under a long run and under the keys a person presses in it. Written for the
    /// report "the Avalonia app crashes when I press Alt+M twice": the host shows a machine that
    /// throws out of Run() as a stopped-machine screen, so any exception here is that crash.
    /// </summary>
    [TestFixture]
    public class Tdv2215SetupScreenSoakTests
    {
        /// <summary>
        /// Instructions per emulated second: Run() counts instructions, and an 8085 instruction
        /// averages about four T-states at 4.9152 MHz.
        /// </summary>
        private const int InstructionsPerSecond = (int)(TDV2215Machine.CpuHz / 4);

        private static TDV2215Machine NewMachineInSetup()
        {
            TDV2215Machine machine = TestMachine.New();
            machine.ProgramFactorySetupMemory();
            machine.Reset();
            machine.Run(3_000_000);
            Chord(machine, HostKey.M);
            machine.Run(300_000);
            Chord(machine, HostKey.M);
            machine.Run(3_000_000);
            Assert.That(machine.Display.GetRowText(2), Does.Contain("T D V   2 2 1 5"), "the setup screen did not open");
            return machine;
        }

        private static void Chord(TDV2215Machine machine, HostKey key)
        {
            machine.KeyDown(HostKey.LeftAlt);
            machine.KeyDown(key);
            machine.KeyUp(key);
            machine.KeyUp(HostKey.LeftAlt);
        }

        private static void Tap(TDV2215Machine machine, HostKey key, int cyclesAfter)
        {
            machine.KeyDown(key);
            machine.KeyUp(key);
            machine.Run(cyclesAfter);
        }

        private static string Screen(TDV2215Machine machine)
        {
            System.Text.StringBuilder screen = new System.Text.StringBuilder();
            for (int row = 0; row < 25; row++)
            {
                screen.Append(row.ToString("D2")).Append(": ").Append(machine.Display.GetRowText(row).TrimEnd('.')).Append('\n');
            }
            return screen.ToString();
        }

        [Test]
        public void SetupScreen_SurvivesTwentyEmulatedSeconds()
        {
            TDV2215Machine machine = NewMachineInSetup();
            Assert.DoesNotThrow(() => machine.Run(20 * InstructionsPerSecond), "the firmware threw while idling in the setup screen");
            TestContext.Out.WriteLine(Screen(machine));
            Assert.That(machine.Display.GetRowText(2), Does.Contain("T D V   2 2 1 5"), "the setup screen went away:\n" + Screen(machine));
        }

        [Test]
        public void SetupScreen_SurvivesTheKeysAPersonPresses()
        {
            TDV2215Machine machine = NewMachineInSetup();
            HostKey[] keys =
            {
                HostKey.Down, HostKey.Down, HostKey.Up, HostKey.Right, HostKey.Left,
                HostKey.Return, HostKey.NumPadEnter, HostKey.D1, HostKey.D2, HostKey.Return,
                HostKey.Tab, HostKey.Space, HostKey.Escape, HostKey.Back, HostKey.Home,
                HostKey.F1, HostKey.F8, HostKey.A, HostKey.Z, HostKey.NumPadEnter,
            };
            for (int i = 0; i < keys.Length; i++)
            {
                HostKey key = keys[i];
                Assert.DoesNotThrow(() => Tap(machine, key, 500_000), "the firmware threw after " + key + " in the setup screen:\n" + Screen(machine));
            }
            // MODE again, twice more: leave and re-enter the setup screen.
            Assert.DoesNotThrow(() =>
            {
                Chord(machine, HostKey.M);
                machine.Run(300_000);
                Chord(machine, HostKey.M);
                machine.Run(3_000_000);
                Chord(machine, HostKey.M);
                machine.Run(300_000);
                Chord(machine, HostKey.M);
                machine.Run(3_000_000);
            }, "the firmware threw on leaving and re-entering the setup screen:\n" + Screen(machine));
            TestContext.Out.WriteLine(Screen(machine));
            Assert.DoesNotThrow(() => machine.Run(2 * InstructionsPerSecond));
        }

        [Test]
        public void ModeChord_WithAltHeldAcrossBothPresses_AtHostSpeed()
        {
            // The window delivers Alt down, M down, M up, M down, M up, Alt up, with the two M
            // presses only a few frames apart.
            TDV2215Machine machine = TestMachine.New();
            machine.ProgramFactorySetupMemory();
            machine.Reset();
            machine.Run(3_000_000);
            machine.KeyDown(HostKey.LeftAlt);
            machine.KeyDown(HostKey.M);
            machine.KeyUp(HostKey.M);
            machine.Run(20_000);
            machine.KeyDown(HostKey.M);
            machine.KeyUp(HostKey.M);
            machine.KeyUp(HostKey.LeftAlt);
            Assert.DoesNotThrow(() => machine.Run(5 * InstructionsPerSecond));
            TestContext.Out.WriteLine(Screen(machine));
        }
    }
}
