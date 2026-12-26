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
    /// The keyboard ACIA interrupt (RST 5.5) after an overrun. The ACIA holds one received byte; when a
    /// second byte lands before the firmware has read the first, the chip flags OVRN and keeps its IRQ
    /// line high. On the real 8085 RST 5.5 is a level input, so the firmware's handler runs again as
    /// long as the line is high and the keyboard keeps working. Written for the report "keys are
    /// ignored now" seen in the Avalonia app after a while of typing.
    /// </summary>
    [TestFixture]
    public class Tdv2215KeyboardIrqTests
    {
        private static string Screen(TDV2215Machine machine)
        {
            StringBuilder screen = new StringBuilder();
            for (int row = 0; row < 25; row++)
            {
                screen.Append(row.ToString("D2")).Append(": ").Append(machine.Display.GetRowText(row).TrimEnd('.')).Append('\n');
            }
            return screen.ToString();
        }

        private static TDV2215Machine BootedMachine()
        {
            TDV2215Machine machine = TestMachine.New();
            machine.ProgramFactorySetupMemory();
            machine.Reset();
            machine.Run(3_000_000);
            return machine;
        }

        [Test]
        public void TypedKey_EchoesOnScreen_WhenNoHostLineIsAttached()
        {
            TDV2215Machine machine = BootedMachine();
            machine.TextInput('x');
            machine.Run(500_000);
            Assert.That(machine.Display.GetRowText(0), Does.StartWith("x"), Screen(machine));
        }

        [Test]
        public void Keyboard_KeepsWorking_AfterTwoBytesLandBackToBack()
        {
            TDV2215Machine machine = BootedMachine();
            StringBuilder line = new StringBuilder();
            machine.KeyboardAcia.OnTransmitData += b => line.Append("TERM->KBD ").Append(b.ToString("X2")).Append('\n');
            machine.Keyboard.OnTransmit += b => line.Append("KBD->TERM ").Append(b.ToString("X2")).Append('\n');
            machine.KeyboardAcia.OnIRQ += a => line.Append("ACIA IRQ ").Append(a ? "on" : "off").Append('\n');
            SystemBus.SystemBus bus = (SystemBus.SystemBus)machine.Bus;
            bus.EnableIOPortLogging(true);
            bus.IOAccessed += (port, value, isWrite, name) =>
            {
                if (port == 0x10 || port == 0x11)
                {
                    line.Append(isWrite ? "OUT " : "IN  ").Append(port.ToString("X2")).Append(' ').Append(value.ToString("X2"))
                        .Append(" pc=").Append(machine.Intel8085.Registers.PC.ToString("X4")).Append('\n');
                }
            };

            // Two bytes straight into the ACIA with no CPU time between them: the second overruns.
            machine.KeyboardAcia.ReceiveData((byte)'a');
            machine.KeyboardAcia.ReceiveData((byte)'b');
            machine.Run(500_000);
            TestContext.Out.WriteLine("after the overrun:\n" + line);
            TestContext.Out.WriteLine("RST5.5 pending=" + machine.Intel8085.Registers.IsInterruptPending(CPU.Intel8080.Intel8080Registers.InterruptPin.RST5_5)
                + " masked=" + machine.Intel8085.Registers.IsInterruptMasked(CPU.Intel8080.Intel8080Registers.InterruptPin.RST5_5)
                + " status(peek)=0x" + machine.KeyboardAcia.PeekByte(0x10).ToString("X2"));
            line.Clear();

            // A later key must still get through.
            machine.TextInput('c');
            machine.Run(500_000);
            machine.TextInput('d');
            machine.Run(500_000);

            string row0 = machine.Display.GetRowText(0);
            TestContext.Out.WriteLine("after c and d:\n" + line);
            TestContext.Out.WriteLine("ACIA status (peek) = 0x" + machine.KeyboardAcia.PeekByte(0x10).ToString("X2"));
            TestContext.Out.WriteLine(Screen(machine));
            Assert.That(row0, Does.Contain("c"), "the keyboard went dead after an ACIA overrun:\n" + Screen(machine));
            Assert.That(row0, Does.Contain("d"), "the keyboard went dead after an ACIA overrun:\n" + Screen(machine));
        }
    }
}
