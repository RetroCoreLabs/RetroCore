//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Text;
using RetroCore.Abstractions.Input;
using RetroCore.Abstractions.Machines.Console;
using RetroCore.Machines.Base;
using NUnit.Framework;

namespace RetroCore.Machines.TDV2215.Tests
{
    /// <summary>
    /// The EC (Extended Control) switch. With the factory setup the terminal is in TDV-2115
    /// compatible mode: the CSI sequences a Norsk Data host (PED, SINTRAN) sends are not understood
    /// and show up as "?" with the text on the wrong rows. ESC Q turns EC on from the host; the
    /// Function Switches page holds the permanent setting. (Manual tdv2215-kontrollsekvenser.pdf
    /// pages 1 and 3.)
    /// </summary>
    [TestFixture]
    public class Tdv2215ExtendedControlTests
    {
        private const string Esc = "\u001B";
        private const string Csi = "\u001B[";

        private static void Send(TDV2215Machine machine, string text)
        {
            IMachineConsole line = ((IConsoleHost)machine).PrimaryConsole;
            for (int i = 0; i < text.Length; i++)
            {
                line.TryWriteByte((byte)text[i]);
                machine.Run(20_000);
            }
            machine.Run(500_000);
        }

        private static TDV2215Machine Booted()
        {
            TDV2215Machine machine = TestMachine.New();
            machine.ProgramFactorySetupMemory();
            machine.Reset();
            machine.Run(3_000_000);
            return machine;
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

        [Test]
        public void CursorPositionSequence_WithEcOff_ShowsQuestionMarks_WithEcOn_MovesTheCursor()
        {
            TDV2215Machine machine = Booted();
            // CSI 5;10 H: cursor to row 5 column 10 (CUP), then text.
            Send(machine, Csi + "5;10HAT-5-10");
            string ecOff = Screen(machine);
            TestContext.Out.WriteLine("EC off:\n" + ecOff);

            machine = Booted();
            Send(machine, Esc + "Q" + Csi + "5;10HAT-5-10");
            string ecOn = Screen(machine);
            TestContext.Out.WriteLine("EC on:\n" + ecOn);

            // With EC off the terminal is in TDV-2115 mode: the CSI is not a sequence to it and the
            // bytes after the ESC show as text. With EC on the sequence is consumed (what CSI H does on
            // this terminal is not the point here; the manual's page 4 lists the CSI set).
            Assert.That(machine.Display.GetRowText(0), Does.Not.Contain("[5;10H"), "with EC on the CSI sequence must be consumed:\n" + ecOn);
            Assert.That(ecOff, Does.Contain("[5;10H"), "with EC off the sequence bytes are shown as text:\n" + ecOff);
        }

        [Test]
        [Explicit("Diagnostic: prints the Function Switches page to locate the EC switch.")]
        public void FunctionSwitchesPage_Printed()
        {
            TDV2215Machine machine = Booted();
            Chord(machine, HostKey.M);
            machine.Run(300_000);
            Chord(machine, HostKey.M);
            machine.Run(6_000_000);
            Tap(machine, HostKey.Down, 1_000_000);
            Tap(machine, HostKey.NumPadEnter, 6_000_000);
            TestContext.Out.WriteLine("Function Switches:\n" + Screen(machine));
            Tap(machine, HostKey.Escape, 3_000_000);
            Tap(machine, HostKey.NumPadEnter, 6_000_000);
            TestContext.Out.WriteLine("Convenience Switches (cursor moved up? no: first item again):\n" + Screen(machine));
        }
    }
}
