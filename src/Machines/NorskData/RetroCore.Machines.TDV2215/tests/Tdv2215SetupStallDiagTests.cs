//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using System.Text;
using RetroCore.Abstractions.Input;
using RetroCore.SystemBus;
using NUnit.Framework;

namespace RetroCore.Machines.TDV2215.Tests
{
    /// <summary>
    /// Diagnostic for the setup screen stall: after MODE twice the firmware draws the header rows and
    /// then stops. This samples where the CPU sits, which I/O ports it touches, and what goes over
    /// the keyboard line, so the wait can be read in the firmware listing.
    /// </summary>
    [TestFixture]
    public class Tdv2215SetupStallDiagTests
    {
        [Test]
        [Explicit("Diagnostic: prints the stall loop; keep for the next time the setup screen stalls.")]
        public void WhereTheFirmwareWaits_AfterTheSetupHeader()
        {
            TDV2215Machine machine = TestMachine.New();
            machine.ProgramFactorySetupMemory();
            machine.Reset();
            machine.Run(3_000_000);

            StringBuilder log = new StringBuilder();
            machine.Keyboard.OnTransmit += b => log.Append("KBD->TERM ").Append(b.ToString("X2")).Append('\n');
            machine.KeyboardAcia.OnTransmitData += b => log.Append("TERM->KBD ").Append(b.ToString("X2")).Append('\n');

            machine.KeyDown(HostKey.LeftAlt);
            machine.KeyDown(HostKey.M);
            machine.KeyUp(HostKey.M);
            machine.Run(300_000);
            machine.KeyDown(HostKey.M);
            machine.KeyUp(HostKey.M);
            machine.KeyUp(HostKey.LeftAlt);
            machine.Run(3_000_000);

            TestContext.Out.WriteLine("keyboard line during MODE, MODE:\n" + log);
            log.Clear();

            // Now sample: the PC before each instruction, and every I/O access, for a stretch.
            Dictionary<uint, int> pcHits = new Dictionary<uint, int>();
            Dictionary<string, int> ioHits = new Dictionary<string, int>();
            SystemBus.SystemBus bus = (SystemBus.SystemBus)machine.Bus;
            bus.EnableIOPortLogging(true);
            bus.IOAccessed += (port, value, isWrite, name) =>
            {
                string key = (isWrite ? "OUT " : "IN  ") + port.ToString("X2") + (isWrite ? " <- " + value.ToString("X2") : " -> " + value.ToString("X2"));
                ioHits.TryGetValue(key, out int n);
                ioHits[key] = n + 1;
            };

            const int Samples = 200_000;
            for (int i = 0; i < Samples; i++)
            {
                uint pc = machine.Intel8085.Registers.PC;
                pcHits.TryGetValue(pc, out int n);
                pcHits[pc] = n + 1;
                machine.Run(1);
            }

            List<KeyValuePair<uint, int>> pcs = new List<KeyValuePair<uint, int>>(pcHits);
            pcs.Sort((a, b) => b.Value.CompareTo(a.Value));
            StringBuilder report = new StringBuilder();
            report.Append("distinct PCs: ").Append(pcs.Count).Append('\n');
            for (int i = 0; i < pcs.Count && i < 40; i++)
            {
                report.Append(pcs[i].Key.ToString("X4")).Append(": ").Append(pcs[i].Value).Append('\n');
            }
            report.Append("\nI/O accesses in the sample:\n");
            List<KeyValuePair<string, int>> ios = new List<KeyValuePair<string, int>>(ioHits);
            ios.Sort((a, b) => b.Value.CompareTo(a.Value));
            for (int i = 0; i < ios.Count && i < 40; i++)
            {
                report.Append(ios[i].Key).Append(" x").Append(ios[i].Value).Append('\n');
            }
            report.Append("\nkeyboard line during the sample:\n").Append(log);
            report.Append("\nregisters: A=").Append(machine.Intel8085.Registers.A.ToString("X2"))
                .Append(" HL=").Append(((machine.Intel8085.Registers.H << 8) | machine.Intel8085.Registers.L).ToString("X4"))
                .Append(" SP=").Append(machine.Intel8085.Registers.SP.ToString("X4"))
                .Append(" PC=").Append(machine.Intel8085.Registers.PC.ToString("X4")).Append('\n');
            report.Append("status port 0x60=").Append(((Abstractions.Chips.IIODevice)machine.Ports).PeekPort(0x60).ToString("X2")).Append('\n');
            for (int row = 0; row < 25; row++)
            {
                report.Append(row.ToString("D2")).Append(": ").Append(machine.Display.GetRowText(row).TrimEnd('.')).Append('\n');
            }
            TestContext.Out.WriteLine(report.ToString());
        }
    }
}
