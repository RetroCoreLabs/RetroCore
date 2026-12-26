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
    /// Which Communication Switch selects the line mode. On the switch page ENTER opens a choice list
    /// on the bottom row, a cursor key moves the choice, ENTER takes it; leaving setup with ESC makes
    /// the U33 routine recompute the line-mode byte at 0x5DF8 (1 = local, 2 = online, 0 = keys are
    /// dropped). Diagnostic: prints the mode each choice of the first switches produces.
    /// </summary>
    [TestFixture]
    public class Tdv2215SwitchMapDiagTests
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

        private static TDV2215Machine OnCommunicationPage()
        {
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
            Assert.That(machine.Display.GetRowText(0), Does.Contain("C o m m u n i c a t i o n"), "Communication Switches page not open");
            return machine;
        }

        [Test]
        [Explicit("Diagnostic: prints the line mode each choice of the first Communication Switches produces.")]
        public void FirstSwitches_ChoicesAndTheLineModeTheyGive()
        {
            StringBuilder report = new StringBuilder();
            HostKey[] movers = { HostKey.Right, HostKey.Down };
            for (int row = 0; row < 3; row++)
            {
                for (int m = 0; m < movers.Length; m++)
                {
                    for (int steps = 1; steps <= 2; steps++)
                    {
                        TDV2215Machine machine = OnCommunicationPage();
                        string label = machine.Display.GetRowText(2 + row).TrimEnd('.');
                        for (int i = 0; i < row; i++)
                        {
                            Tap(machine, HostKey.Down, 600_000);
                        }
                        Tap(machine, HostKey.NumPadEnter, 3_000_000);
                        string choices = machine.Display.GetRowText(24).TrimEnd('.');
                        for (int i = 0; i < steps; i++)
                        {
                            Tap(machine, movers[m], 1_000_000);
                        }
                        Tap(machine, HostKey.NumPadEnter, 3_000_000);
                        string picked = machine.Display.GetRowText(2 + row).TrimEnd('.');
                        Tap(machine, HostKey.Escape, 3_000_000);
                        Tap(machine, HostKey.Escape, 6_000_000);
                        byte mode = machine.MemoryMap.PeekByte(LineModeCell);
                        report.Append("row ").Append(row).Append(' ').Append(label).Append('\n')
                            .Append("   choices: ").Append(choices).Append('\n')
                            .Append("   ").Append(movers[m]).Append(" x").Append(steps).Append(" -> ").Append(picked)
                            .Append("   line mode ").Append(mode).Append('\n');
                    }
                }
            }
            TestContext.Out.WriteLine(report.ToString());
        }
    }
}
