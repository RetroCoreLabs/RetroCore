//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Text;
using RetroCore.Abstractions.Machines.Console;
using RetroCore.Machines.Base;
using NUnit.Framework;

namespace RetroCore.Machines.TDV2215.Tests
{
    /// <summary>
    /// How many characters per second the emulated firmware can take from its line at its own
    /// 19200 baud setting, for two 8253 clocks: the CPU clock (the port's assumption) and half of
    /// it. The firmware keeps a 255-byte receive ring (counter 0x5D2E, full at 0xFF) and drops
    /// bytes when it is full; a real terminal at 19200 baud does not lose text, so the emulated
    /// CPU must keep up with the emulated line the way the real one does.
    /// </summary>
    [TestFixture]
    public class Tdv2215LineThroughputDiagTests
    {
        private const string Line = "abcdefghijklmnopqrstuvwxyz0123456789";

        private static int RowsShown(TDV2215Machine machine, StringBuilder screen)
        {
            int complete = 0;
            for (int row = 0; row < 24; row++)
            {
                string text = machine.Display.GetRowText(row).TrimEnd('.');
                screen.Append(row.ToString("D2")).Append(": ").Append(text).Append('\n');
                if (text == Line) complete++;
            }
            return complete;
        }

        private static string Run(double pitClockHz, int lines)
        {
            TDV2215Machine machine = TestMachine.New(pitClockHz);
            machine.ProgramFactorySetupMemory();
            machine.Reset();
            machine.Run(3_000_000);
            IMachineConsole line = ((IConsoleHost)machine).PrimaryConsole;
            string text = Line + "\r\n";
            for (int r = 0; r < lines; r++)
            {
                for (int i = 0; i < text.Length; i++)
                {
                    line.TryWriteByte((byte)text[i]);
                }
            }
            machine.Run(12_000_000);
            StringBuilder screen = new StringBuilder();
            int complete = RowsShown(machine, screen);
            return "PIT " + pitClockHz + " Hz: " + complete + " of " + lines + " lines complete, pending in SIO " + machine.Sio.PendingReceiveCount(Chips.Zilog.SIO.CHANNEL.A)
                + ", firmware ring count 0x" + machine.MemoryMap.PeekByte(0x5D2E).ToString("X2") + "\n" + screen;
        }

        [Test]
        [Explicit("Diagnostic: prints how much of a 20-line burst the firmware displays for two 8253 clocks.")]
        public void TwentyLines_AtTheCpuClock_AndAtHalfOfIt()
        {
            TestContext.Out.WriteLine(Run(TDV2215Machine.CpuHz, 20));
            TestContext.Out.WriteLine(Run(TDV2215Machine.PitClockHz, 20));
        }
    }
}
