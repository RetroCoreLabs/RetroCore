//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Text;
using RetroCore.Abstractions.Machines.Console;
using NUnit.Framework;

namespace RetroCore.Machines.TDV2215.Tests
{
    /// <summary>
    /// What a screenful of host text looks like when it is handed to the port faster than the
    /// terminal's own line rate carries it.
    /// </summary>
    /// <remarks>
    /// Written to test whether feeding the port faster than the emulated line carries bytes was
    /// what put stray "?" characters through a real ND host's help screen on COM11. It is not:
    /// both ways render clean, so the emulator is content to be handed a screenful at once. The
    /// question marks came from the Windows driver's parity-replacement character
    /// (<c>SerialPortTransport.StopParityErrorsBecomingQuestionMarks</c>), which no test using
    /// the port object directly can reach.
    /// <para><b>What this does still show</b></para>
    /// The terminal's own line runs at 19200 - setup parameter byte 7 = 0x0B, the top entry of
    /// the firmware's divisor table at ROM 0x0A78, so 19200 is the fastest a TDV-2215 can go.
    /// A 115200 host therefore hands the port bytes six times faster than the emulated line
    /// carries them and the port's ring holds the surplus, which costs about a second of lag on
    /// a full screen but corrupts nothing.
    /// </remarks>
    [TestFixture]
    public class Tdv2215LineBurstDiagTests
    {
        private const ushort LineModeCell = 0x5DF8;

        /// <summary>
        /// Instructions per received character at 19200 baud, 11 bit times, on a 2.4576 MHz CPU.
        /// </summary>
        private const int InstructionsPerChar = 1280;

        private static readonly string[] HelpScreen =
        {
            "PED: - ND Program Editor - Version J - 1983-06-30",
            "",
            "                       ***  WELCOME TO PED  ***",
            "",
            "         PED HELP MENU - Page 1",
            "         Type 1 for this chapter",
            "              2 for HOME commands and Menues",
            "              3 for general editing keys",
            "              4 for keys used to navigate",
            "              5 for keys used to mark text areas",
            "              6 for keys used to operate on marked areas",
            "              7 for functions without special function keys",
            "",
            "         You can also page through the help with the up and down arrows.",
            "         The left and right arrows will show further pages of information",
            "         in the current chapter.",
        };

        private static TDV2215Machine BootedOnline()
        {
            TDV2215Machine machine = TestMachine.New();
            machine.ProgramFactorySetupMemory();
            machine.Earom.ProgramPackedByte(3, 0x21);
            FakeHost host = new FakeHost();
            IMachineConsole line = ((IConsoleHost)machine).PrimaryConsole;
            machine.CharacterDevices.RegisterDevice(line);
            machine.CharacterDevices.Attach(line.Name, host, "fake");
            machine.Reset();
            machine.Run(7_000_000);
            Assert.That(machine.MemoryMap.PeekByte(LineModeCell), Is.EqualTo(2), "precondition: the terminal is online");
            return machine;
        }

        private static int SendBurst(TDV2215Machine machine, IMachineConsole line)
        {
            int bytes = 0;
            for (int row = 0; row < HelpScreen.Length; row++)
            {
                bytes += WriteLine(line, HelpScreen[row]);
            }
            // Everything is in the port at once, exactly as a 115200 wire delivers it.
            machine.Run(bytes * InstructionsPerChar + 4_000_000);
            return bytes;
        }

        private static int SendPaced(TDV2215Machine machine, IMachineConsole line)
        {
            int bytes = 0;
            for (int row = 0; row < HelpScreen.Length; row++)
            {
                string text = HelpScreen[row];
                for (int i = 0; i < text.Length; i++)
                {
                    line.TryWriteByte((byte)text[i]);
                    machine.Run(InstructionsPerChar);
                    bytes++;
                }
                line.TryWriteByte(0x0D);
                machine.Run(InstructionsPerChar);
                line.TryWriteByte(0x0A);
                machine.Run(InstructionsPerChar);
                bytes += 2;
            }
            machine.Run(4_000_000);
            return bytes;
        }

        private static int WriteLine(IMachineConsole line, string text)
        {
            for (int i = 0; i < text.Length; i++)
            {
                line.TryWriteByte((byte)text[i]);
            }
            line.TryWriteByte(0x0D);
            line.TryWriteByte(0x0A);
            return text.Length + 2;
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

        private static int CountStrays(TDV2215Machine machine)
        {
            int strays = 0;
            for (int row = 0; row < 25; row++)
            {
                string text = machine.Display.GetRowText(row);
                for (int i = 0; i < text.Length; i++)
                {
                    if (text[i] == '?') strays++;
                }
            }
            return strays;
        }

        [Test]
        [Explicit("Diagnostic: renders a help screen delivered as one burst and paced at 19200, and counts stray '?' characters.")]
        public void HelpScreen_BurstVersusPaced()
        {
            TDV2215Machine burst = BootedOnline();
            int burstBytes = SendBurst(burst, ((IConsoleHost)burst).PrimaryConsole);
            int burstStrays = CountStrays(burst);

            TDV2215Machine paced = BootedOnline();
            int pacedBytes = SendPaced(paced, ((IConsoleHost)paced).PrimaryConsole);
            int pacedStrays = CountStrays(paced);

            TestContext.Out.WriteLine("burst: " + burstBytes + " bytes handed over at once, stray '?' on screen: " + burstStrays);
            TestContext.Out.WriteLine(Screen(burst));
            TestContext.Out.WriteLine("paced: " + pacedBytes + " bytes at one per 19200-baud character time, stray '?' on screen: " + pacedStrays);
            TestContext.Out.WriteLine(Screen(paced));
        }

        /// <summary>
        /// A host that is simply open, so the machine's cable model takes the line online.
        /// </summary>
        private sealed class FakeHost : IConsoleTransport
        {
            public ConsoleTransportState State { get; set; } = ConsoleTransportState.Open;
            public string Name => "fake";
            public event ConsoleTransportStateChanged? OnStateChanged { add { } remove { } }
            public void Attach(IMachineConsole console) { }
            public void Detach() { State = ConsoleTransportState.Closed; }
        }
    }
}
