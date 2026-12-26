//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;
using System.Text;
using NUnit.Framework;

namespace RetroCore.Machines.TDV2200.Tests
{
    /// <summary>
    /// Finds which firmware code stores a cell: runs host bytes one instruction at a time and
    /// prints the PC, the instructions before it and the stack at the moment screen cell 0,0 changes.
    /// For questions like "how does ESC [ in the factory set-up reach the national table".
    /// </summary>
    [TestFixture]
    [Explicit("prints a firmware trace for one host sequence; not a check")]
    public class Tdv2200StoreTraceTests
    {
        private static readonly string s_scratch =
            Path.Combine(Path.GetTempPath(), "claude", "s", "278162681658", "scratchpad", "tdv2200-trace");

        [TestCase("A", "1B 5B 61")]
        public void TraceCellZeroStores(string state, string hex)
        {
            byte[] setup = state == "A" ? Tdv2200SpecGenerator.StateASetup() : throw new ArgumentException("state A only here");
            string folder = Path.Combine(s_scratch, Guid.NewGuid().ToString("N"));
            Tdv2200SpecRig rig = Tdv2200SpecRig.Boot(setup, folder);
            try
            {
                rig.SendFromHost(new byte[] { 0x19 });
                rig.RunUntilQuiet();
                string[] parts = hex.Split(' ');
                byte[] bytes = new byte[parts.Length];
                for (int i = 0; i < parts.Length; i++)
                {
                    bytes[i] = Convert.ToByte(parts[i], 16);
                }

                TDV2200Machine m = rig.Machine;
                uint[] recent = new uint[48];
                int recentAt = 0;
                StringBuilder report = new StringBuilder();
                for (int b = 0; b < bytes.Length; b++)
                {
                    int tries = 0;
                    while (!rig.Line.TryWriteByte(bytes[b]))
                    {
                        m.Run(1_000);
                        if (++tries > 100_000)
                        {
                            throw new InvalidOperationException("the host line never took byte " + b);
                        }
                    }
                    for (int step = 0; step < Tdv2200SpecRig.InstructionsPerHostByte; step++)
                    {
                        uint address = CellZero(m);
                        byte c0 = m.Display.ReadCharacter(address);
                        byte a0 = m.Display.ReadAttribute(address);
                        uint pc = m.Intel8085.Registers.PC;
                        recent[recentAt] = pc;
                        recentAt = (recentAt + 1) % recent.Length;
                        m.Run(1);
                        address = CellZero(m);
                        byte c1 = m.Display.ReadCharacter(address);
                        byte a1 = m.Display.ReadAttribute(address);
                        if (c1 != c0 || a1 != a0)
                        {
                            report.Append("after host byte ").Append(b).Append(" (").Append(bytes[b].ToString("X2"))
                                .Append("): cell 0,0 ").Append(c0.ToString("X2")).Append('/').Append(a0.ToString("X2"))
                                .Append(" -> ").Append(c1.ToString("X2")).Append('/').Append(a1.ToString("X2"))
                                .Append(" by the instruction at ").Append(pc.ToString("X4")).AppendLine();
                            report.Append("  PCs before (oldest first):");
                            for (int k = 0; k < recent.Length; k++)
                            {
                                report.Append(' ').Append(recent[(recentAt + k) % recent.Length].ToString("X4"));
                            }
                            report.AppendLine();
                            uint sp = m.Intel8085.Registers.SP;
                            report.Append("  SP ").Append(sp.ToString("X4")).Append(", stack words:");
                            for (int k = 0; k < 12; k++)
                            {
                                uint at = (uint)((sp + (k * 2)) & 0xFFFF);
                                int lo = m.MemoryMap.PeekByte(at);
                                int hi = m.MemoryMap.PeekByte((at + 1) & 0xFFFF);
                                report.Append(' ').Append(((hi << 8) | lo).ToString("X4"));
                            }
                            report.AppendLine();
                        }
                    }
                }
                TestContext.Out.WriteLine(report.Length > 0 ? report.ToString() : "cell 0,0 never changed");
            }
            finally
            {
                Tdv2200SpecRig.RemoveFolder(folder);
            }
        }

        [TestCase("A", "10 83 82 5A")]
        [TestCase("A", "10 80 80 5A")]
        [TestCase("B", "10 83 82 5A")]
        [TestCase("B", "10 80 80 5A")]
        [TestCase("A", "10 03 02 5A")]
        public void WhereDoesZLand(string state, string hex)
        {
            byte[] setup = state == "A"
                ? Tdv2200SpecGenerator.StateASetup()
                : Tdv2200SpecGenerator.MakeStateBSetup(Path.Combine(s_scratch, "menu-" + Guid.NewGuid().ToString("N")), out _);
            string[] parts = hex.Split(' ');
            byte[] bytes = new byte[parts.Length];
            for (int i = 0; i < parts.Length; i++)
            {
                bytes[i] = Convert.ToByte(parts[i], 16);
            }
            Tdv2200SpecGenerator.Measurement m = Tdv2200SpecGenerator.MeasureHost(setup, bytes, Path.Combine(s_scratch, Guid.NewGuid().ToString("N")));
            StringBuilder report = new StringBuilder();
            report.Append("state ").Append(state).Append(", ").Append(hex).Append(": ");
            for (int i = 0; i < m.After.Characters.Length; i++)
            {
                if (m.After.Characters[i] == 0x5A)
                {
                    report.Append("Z at row ").Append(i / Tdv2200SpecRig.Columns).Append(" column ").Append(i % Tdv2200SpecRig.Columns).Append("; ");
                }
            }
            report.Append("cursor ").Append(m.After.CursorRow).Append(',').Append(m.After.CursorColumn);
            TestContext.Out.WriteLine(report.ToString());
        }

        // RAM address of screen row 0, column 0 as the video timer shows it now.
        private static uint CellZero(TDV2200Machine m)
        {
            int rowsPerFrame = m.Vtc.DataRowsPerFrame;
            int first = m.Vtc.FirstDisplayedRow;
            int ramRow = rowsPerFrame > 0 ? first % rowsPerFrame : 0;
            return (uint)(ramRow << 8);
        }
    }
}
