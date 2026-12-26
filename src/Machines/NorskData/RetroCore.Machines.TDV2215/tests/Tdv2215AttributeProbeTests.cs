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
    /// What the firmware stores in the 4-bit attribute RAM for the attributes the manual lists
    /// (tdv2215-kontrollsekvenser.pdf): CSI p m (SGR) with 0 normal, 2 low intensity, 4 underlined,
    /// 5 blinking, 7 inverse video, 8 invisible, honoured when the GRM switch is on (CSI 62 h); and
    /// the SO code SI form of page 2. The bytes go in over the host line; the nibble is read back from
    /// the display's attribute RAM.
    /// </summary>
    [TestFixture]
    public class Tdv2215AttributeProbeTests
    {
        private const string Esc = "";
        private const string Csi = "[";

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

        private static string Cells(TDV2215Machine machine, int count)
        {
            StringBuilder text = new StringBuilder();
            for (int i = 0; i < count; i++)
            {
                byte ch = machine.Display.ReadCharacter((uint)(0x6000 + i));
                byte attr = machine.Display.ReadAttribute((uint)(0x6000 + i));
                text.Append(ch >= 0x20 && ch < 0x7F ? (char)ch : '.').Append('/').Append(attr.ToString("X")).Append(' ');
            }
            return text.ToString();
        }

        [Test]
        public void HostBytes_AreDisplayed()
        {
            TDV2215Machine machine = Booted();
            Send(machine, "HELLO");
            Assert.That(machine.Display.GetRowText(0), Does.StartWith("HELLO"), "bytes from the host line must be displayed");
        }

        [Test]
        public void SgrAttributes_ForEachGrmPosition()
        {
            // GRM is a multi-position switch: every CSI 62 h advances it by one. Try 0, 1 and 2 sets.
            for (int sets = 0; sets <= 2; sets++)
            {
                TDV2215Machine machine = Booted();
                Send(machine, Esc + "Q");
                for (int i = 0; i < sets; i++)
                {
                    Send(machine, Csi + "62h");
                }
                Send(machine, Csi + "0mN" + Csi + "2mL" + Csi + "4mU" + Csi + "5mB" + Csi + "7mI" + Csi + "8mX" + Csi + "0mN");
                TestContext.Out.WriteLine("GRM sets=" + sets + "  SGR 0 2 4 5 7 8 0 -> " + Cells(machine, 8));
                Send(machine, "\r\n" + Csi + "2;4mA" + Csi + "2;7mB" + Csi + "4;7mC" + Csi + "2;4;7mD" + Csi + "5;7mE" + Csi + "4;5mF" + Csi + "0mN");
                StringBuilder row1 = new StringBuilder();
                for (int i = 0; i < 7; i++)
                {
                    byte ch = machine.Display.ReadCharacter((uint)(0x6100 + i));
                    byte attr = machine.Display.ReadAttribute((uint)(0x6100 + i));
                    row1.Append(ch >= 0x20 && ch < 0x7F ? (char)ch : '.').Append('/').Append(attr.ToString("X")).Append(' ');
                }
                TestContext.Out.WriteLine("GRM sets=" + sets + "  SGR 2;4 2;7 4;7 2;4;7 5;7 4;5 0 -> " + row1);
                if (sets == 2)
                {
                    // The bit field the firmware stores: 1 inverse, 2 low intensity, 4 underline, 8 blink, F invisible.
                    Assert.That(Cells(machine, 7), Is.EqualTo("N/0 L/2 U/4 B/8 I/1 X/F N/0 "), "SGR attribute nibbles with GRM at SGR");
                    Assert.That(row1.ToString(), Is.EqualTo("A/6 B/3 C/5 D/7 E/9 F/C N/0 "), "SGR combinations are the OR of the bits");
                }
                else
                {
                    Assert.That(Cells(machine, 7), Is.EqualTo("N/0 L/0 U/0 B/0 I/0 X/0 N/0 "), "SGR is ignored until GRM is at SGR");
                }
            }
        }

        [Test]
        public void SoCodeSi_AllSixCodes_AndCombinations()
        {
            TDV2215Machine machine = Booted();
            Send(machine, "qN" + "AI" + "0B" + " L" + "QU" + "aX" + "qN");
            TestContext.Out.WriteLine("SO q A 0 sp Q a q -> " + Cells(machine, 14));
            Assert.That(Cells(machine, 14), Is.EqualTo("./F N/0 ./F I/1 ./F B/8 ./F L/2 ./F U/4 ./F X/F ./F N/0 "), "SO code SI: the code cell is marked invisible, the text gets the attribute");
            Send(machine, "\r\n" + "AQC" + " AD" + "0AE" + "qN");
            StringBuilder row1 = new StringBuilder();
            for (int i = 0; i < 12; i++)
            {
                byte ch = machine.Display.ReadCharacter((uint)(0x6100 + i));
                byte attr = machine.Display.ReadAttribute((uint)(0x6100 + i));
                row1.Append(ch >= 0x20 && ch < 0x7F ? (char)ch : '.').Append('/').Append(attr.ToString("X")).Append(' ');
            }
            TestContext.Out.WriteLine("SO A+Q, sp+A, 0+A, q -> " + row1);
        }
    }
}
