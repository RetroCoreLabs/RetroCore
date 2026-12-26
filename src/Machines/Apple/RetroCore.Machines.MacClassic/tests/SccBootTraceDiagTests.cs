//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.IO;
using System.Text;
using RetroCore.Abstractions.Paths;
using NUnit.Framework;

namespace RetroCore.Machines.MacClassic.Tests
{
    /// <summary>
    /// Dumps every SCC register access the compact Mac ROM makes while booting.
    /// </summary>
    /// <remarks>
    /// <para><b>Why a dump and not a search</b></para>
    /// Two fixes have already gone in on the reasoning that the ROM could not reach the SCC —
    /// the write window and the address pins — and the mouse still does not move. Both were real
    /// defects; neither was THE defect. Continuing to guess which enable bit is missing and then
    /// looking only for that bit can confirm a thing already imagined and nothing else.
    ///
    /// <para>So this reads the traffic in order and says what each access is. If the ROM never
    /// writes WR9 at all, the interrupt path is not the story and the quadrature rate is. If it
    /// writes WR9 and the value does not stick, the chip is the story. The dump separates those
    /// two; reading the enable bits afterwards cannot.</para>
    /// </remarks>
    [TestFixture]
    public class SccBootTraceDiagTests
    {
        /// <summary>
        /// Address bit that separates the SCC write window from the read window.
        /// </summary>
        private const uint WriteWindowBit = 0x0020_0000;

        /// <summary>
        /// Name of each write register, indexed by register number.
        /// </summary>
        private static readonly string[] WriteRegisterNames =
        {
            "WR0 cmd/ptr", "WR1 int-enable", "WR2 int-vector", "WR3 rx-control",
            "WR4 rx/tx-mode", "WR5 tx-control", "WR6 sync-low", "WR7 sync-high",
            "WR8 tx-buffer", "WR9 master-int", "WR10 misc-control", "WR11 clock-mode",
            "WR12 baud-low", "WR13 baud-high", "WR14 misc-control", "WR15 ext-int-enable",
        };

        /// <summary>
        /// Builds a compact Mac with its real ROM and a boot floppy, without running it.
        /// </summary>
        /// <param name="configId">
        /// Model id, such as "128" or "Plus".
        /// </param>
        /// <returns>
        /// The reset machine, or null when its ROM is not installed.
        /// </returns>
        private static MacClassicMachine? Build(string configId)
        {
            string romsDir = RetroCorePaths.GetMachineRomsRoot("Macintosh");
            uint expected = MacRomLoader.GetExpectedChecksum(configId);
            if (!MacRomLoader.TryLoadRomByChecksum(romsDir, expected, out byte[] rom)) return null;

            MacClassicMachine machine = new MacClassicMachine(configId, MacFloppyMode.PatchedRom);
            if (!machine.LoadRom(rom)) return null;
            machine.Reset();

            string disks = Path.Combine(RetroCorePaths.GetMachineHome("Macintosh"), "Media", "Disks");
            string image = Path.Combine(disks, "SystemTools.img");
            if (File.Exists(image))
            {
                machine.HostFloppyDriver.LoadFloppyImage(0, File.ReadAllBytes(image), readOnly: false);
            }
            return machine;
        }

        /// <summary>
        /// Reports every SCC write the ROM makes on the way to the desktop.
        /// </summary>
        /// <param name="configId">
        /// Model to trace.
        /// </param>
        [TestCase("128")]
        [TestCase("Plus")]
        [Category("Diagnostic")]
        [Explicit("Boots a real ROM and dumps SCC traffic; run by name.")]
        public void Report_WhatTheRomWritesToTheScc(string configId)
        {
            MacClassicMachine? machine = Build(configId);
            if (machine == null)
            {
                TestContext.Out.WriteLine(configId + ": ROM not installed — nothing measured.");
                Assert.Pass("No ROM.");
                return;
            }

            int[] writeCountByRegister = new int[16];
            int[] lastValueByRegister = new int[16];
            for (int i = 0; i < 16; i++) lastValueByRegister[i] = -1;

            int totalWrites = 0;
            int totalReads = 0;
            int writesInWriteWindow = 0;
            int writesInReadWindow = 0;

            // The SCC's register pointer is stateful: a control write while the pointer is 0
            // SELECTS the next register, and the following control write is that register's data.
            // Tracking the pointer here is the only way to say which register a byte landed in.
            int pointer = 0;
            StringBuilder firstWrites = new StringBuilder();
            int logged = 0;

            machine.SCC.OnRegisterAccess += (address, value, isWrite) =>
            {
                if (!isWrite) { totalReads++; return; }

                totalWrites++;
                if ((address & WriteWindowBit) != 0) writesInWriteWindow++; else writesInReadWindow++;

                // Data-versus-control is address bit 2 on the compact Mac wiring. Only control
                // writes carry register traffic; data writes are serial bytes going out of a port.
                bool isData = ((address >> 2) & 1) != 0;
                if (isData) return;

                int register;
                if (pointer == 0)
                {
                    // A write while the pointer is 0 is a WR0 command AND points at the next
                    // register in its low nibble.
                    register = 0;
                    pointer = value & 0x0F;
                }
                else
                {
                    register = pointer;
                    pointer = 0;
                }

                writeCountByRegister[register]++;
                lastValueByRegister[register] = value;

                if (logged < 40)
                {
                    firstWrites.Append("    $").Append(address.ToString("X6")).Append("  ")
                               .Append(WriteRegisterNames[register]).Append(" = 0x")
                               .Append(value.ToString("X2")).Append(System.Environment.NewLine);
                    logged++;
                }
            };

            for (int i = 0; i < 400; i++) machine.Run(130_560);

            TestContext.Out.WriteLine(configId + ": SCC accesses during boot — "
                + totalWrites + " writes, " + totalReads + " reads");
            TestContext.Out.WriteLine("  writes seen in the WRITE window ($A0/$B0) = " + writesInWriteWindow);
            TestContext.Out.WriteLine("  writes seen in the READ  window ($80/$90) = " + writesInReadWindow);
            TestContext.Out.WriteLine("  first " + logged + " control writes:");
            TestContext.Out.Write(firstWrites.ToString());

            TestContext.Out.WriteLine("  per-register totals:");
            for (int r = 0; r < 16; r++)
            {
                if (writeCountByRegister[r] == 0) continue;
                TestContext.Out.WriteLine("    " + WriteRegisterNames[r].PadRight(18)
                    + " written " + writeCountByRegister[r] + " times, last = 0x"
                    + lastValueByRegister[r].ToString("X2"));
            }

            // Name the three gates explicitly, so the report says WHICH one is missing rather
            // than only that no interrupt happened.
            TestContext.Out.WriteLine("  WR9  (master int enable) " + Verdict(writeCountByRegister[9], lastValueByRegister[9]));
            TestContext.Out.WriteLine("  WR1  (ext/status int)    " + Verdict(writeCountByRegister[1], lastValueByRegister[1]));
            TestContext.Out.WriteLine("  WR15 (DCD int enable)    " + Verdict(writeCountByRegister[15], lastValueByRegister[15]));

            Assert.Pass("Reported.");
        }


        /// <summary>
        /// Dumps the low-memory globals the absolute pointer path depends on.
        /// </summary>
        /// <param name="configId">
        /// Model to inspect.
        /// </param>
        [TestCase("Plus")]
        [Category("Diagnostic")]
        [Explicit("Boots a real ROM and dumps cursor globals; run by name.")]
        public void Report_LowMemoryCursorGlobals(string configId)
        {
            MacClassicMachine? machine = Build(configId);
            if (machine == null) { Assert.Pass("No ROM."); return; }
            for (int i = 0; i < 400; i++) machine.Run(130_560);

            uint[] addresses = { 0x0828, 0x082C, 0x0830, 0x08CE, 0x08CF, 0x0CFC, 0x0CF8 };
            string[] names = { "MTemp", "RawMouse", "Mouse", "CrsrNew", "CrsrCouple", "WarmStart", "ADBBase" };
            for (int i = 0; i < addresses.Length; i++)
            {
                uint v = 0;
                for (int b = 0; b < 4; b++) v = (v << 8) | machine.Bus.ReadMemory(addresses[i] + (uint)b);
                System.Text.StringBuilder ascii = new System.Text.StringBuilder();
                for (int b = 0; b < 4; b++)
                {
                    byte c = machine.Bus.ReadMemory(addresses[i] + (uint)b);
                    ascii.Append(c >= 32 && c < 127 ? (char)c : '.');
                }
                TestContext.Out.WriteLine("  $" + addresses[i].ToString("X4") + " " + names[i].PadRight(11)
                    + " = 0x" + v.ToString("X8") + "  '" + ascii.ToString() + "'");
            }
            Assert.Pass("Reported.");
        }

        /// <summary>
        /// Renders whether a register was ever written, and to what.
        /// </summary>
        /// <param name="count">
        /// How many times the register was written.
        /// </param>
        /// <param name="lastValue">
        /// The last value written, or -1 when never written.
        /// </param>
        /// <returns>
        /// Readable verdict text.
        /// </returns>
        private static string Verdict(int count, int lastValue)
        {
            if (count == 0) return "NEVER WRITTEN";
            return "written " + count + " times, last = 0x" + lastValue.ToString("X2");
        }
    }
}
