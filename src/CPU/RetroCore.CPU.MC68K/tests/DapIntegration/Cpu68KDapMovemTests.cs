//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using System.IO;
using RetroCore.Debugger.Symbols;
using RetroCore.Machines.Generic68K;
using RetroCore.Tests.Shared;
using NUnit.Framework;

namespace RetroCore.CPU.MC68K.Tests.DapIntegration
{
    /// <summary>
    /// MOVEM push/pop validation through the DAP harness — pins that the
    /// 68000's predecrement multi-register save / postincrement restore
    /// places registers on the supervisor stack in the documented order
    /// and that A7 is restored byte-for-byte after MOVEM (sp)+, ... .
    /// MOVEM is the workhorse of every 68K function prologue/epilogue so
    /// any off-by-one here breaks every real-world compiler-generated frame.
    /// </summary>
    [TestFixture]
    [Category("DapIntegration")]
    public class Cpu68KDapMovemTests
    {
        private const string Fixture = "MC68K.DapIntegration";
        private const uint Origin = Generic68KMachine.ProgramOrigin;

        [Test]
        public void Movem_PushPopD0D3A0_A7BalancesAndMemoryLayoutIsBigEndianLong()
        {
            DapTestReporter.BeginTest(Fixture,
                "MOVEM.L D0-D3/A0, -(A7) then MOVEM.L (A7)+, D0-D3/A0",
                "Five 32-bit registers (D0, D1, D2, D3, A0) saved via predecrement -(A7) then restored " +
                "via postincrement (A7)+. Per Motorola: -(An) order saves A7..A0 first then D7..D0 " +
                "(highest-numbered first into highest address). (An)+ restores D0..D7 then A0..A7 " +
                "(lowest-numbered first from lowest address). With register mask 0x010F (D0..D3 + A0) " +
                "the stack layout from low to high address is D0, D1, D2, D3, A0 — each big-endian " +
                "longword. A7 delta = -20 / +20. Test pins each pushed longword AND verifies registers " +
                "are byte-for-byte restored.");

            // Program at $1000:
            //   $1000  20 3C 11 11 11 11   MOVE.L #$11111111, D0
            //   $1006  22 3C 22 22 22 22   MOVE.L #$22222222, D1
            //   $100C  24 3C 33 33 33 33   MOVE.L #$33333333, D2
            //   $1012  26 3C 44 44 44 44   MOVE.L #$44444444, D3
            //   $1018  20 7C 00 00 AA AA   MOVEA.L #$0000AAAA, A0
            //   $101E  48 E7 F0 80         MOVEM.L D0-D3/A0, -(A7)   ; predecrement save (mask=0xF080)
            //   $1022  70 00               MOVEQ #0, D0              ; trash D0..D3 + A0
            //   $1024  72 00               MOVEQ #0, D1
            //   $1026  74 00               MOVEQ #0, D2
            //   $1028  76 00               MOVEQ #0, D3
            //   $102A  41 F8 00 00         LEA  ($0000).W, A0        ; A0 := 0
            //   $102E  4C DF 01 0F         MOVEM.L (A7)+, D0-D3/A0   ; postincrement restore (mask=0x010F)
            //   $1032  60 FE               BRA  *
            //
            // MOVEM register-mask encoding:
            //   -(An):  bit 0 = A7, bit 15 = D0  (reversed)
            //   else:   bit 0 = D0, bit 15 = A7  (canonical)
            // For -(A7) save of D0-D3/A0:  reversed mask sets bits {15,14,13,12,7} = $F080.
            // For (A7)+ restore of D0-D3/A0: canonical mask sets bits {0,1,2,3,8} = $010F.
            byte[] p = new byte[0x34];
            p[0x00] = 0x20; p[0x01] = 0x3C; p[0x02] = 0x11; p[0x03] = 0x11; p[0x04] = 0x11; p[0x05] = 0x11;
            p[0x06] = 0x22; p[0x07] = 0x3C; p[0x08] = 0x22; p[0x09] = 0x22; p[0x0A] = 0x22; p[0x0B] = 0x22;
            p[0x0C] = 0x24; p[0x0D] = 0x3C; p[0x0E] = 0x33; p[0x0F] = 0x33; p[0x10] = 0x33; p[0x11] = 0x33;
            p[0x12] = 0x26; p[0x13] = 0x3C; p[0x14] = 0x44; p[0x15] = 0x44; p[0x16] = 0x44; p[0x17] = 0x44;
            p[0x18] = 0x20; p[0x19] = 0x7C; p[0x1A] = 0x00; p[0x1B] = 0x00; p[0x1C] = 0xAA; p[0x1D] = 0xAA;
            p[0x1E] = 0x48; p[0x1F] = 0xE7; p[0x20] = 0xF0; p[0x21] = 0x80;
            p[0x22] = 0x70; p[0x23] = 0x00;
            p[0x24] = 0x72; p[0x25] = 0x00;
            p[0x26] = 0x74; p[0x27] = 0x00;
            p[0x28] = 0x76; p[0x29] = 0x00;
            p[0x2A] = 0x41; p[0x2B] = 0xF8; p[0x2C] = 0x00; p[0x2D] = 0x00;
            p[0x2E] = 0x4C; p[0x2F] = 0xDF; p[0x30] = 0x01; p[0x31] = 0x0F;
            p[0x32] = 0x60; p[0x33] = 0xFE;

            Generic68KMachine machine = new Generic68KMachine();
            machine.MountProgram(p);

            MutableSymbolProvider symbols = new MutableSymbolProvider();
            symbols.Add(Origin, "MAIN");
            machine.Cpu.SymbolProvider = symbols;
            machine.Cpu.ClearStopMode();

            Dictionary<uint, string> symMap = new Dictionary<uint, string> { [Origin] = "MAIN" };
            DapTestReporter.RecordProgram(Fixture, p, symMap, origin: (ushort)Origin);

            uint spStart = machine.MC68K.Registers.SSP;
            DapTestReporter.RecordStep(Fixture, machine,
                "Reset state — A7 (SSP) = $" + spStart.ToString("X8"));

            // Run the 5 register-seed instructions.
            for (int i = 0; i < 5; i++) machine.MC68K.ExecuteOneSafe();
            Assert.That(machine.MC68K.Registers.D0, Is.EqualTo(0x11111111u));
            Assert.That(machine.MC68K.Registers.D3, Is.EqualTo(0x44444444u));
            Assert.That(machine.MC68K.Registers.A0, Is.EqualTo(0x0000AAAAu));
            Assert.That(machine.MC68K.Registers.SSP, Is.EqualTo(spStart),
                "Register seeds don't touch A7.");

            // MOVEM.L D0-D3/A0, -(A7)
            machine.MC68K.ExecuteOneSafe();
            uint spAfterPush = machine.MC68K.Registers.SSP;
            Assert.That(spAfterPush, Is.EqualTo(spStart - 20u),
                "MOVEM.L of 5 longwords via predecrement: A7 delta = -20.");

            // Stack layout from low to high address with mask $010F = D0, D1, D2, D3, A0.
            // Each entry is a big-endian longword.
            (uint, uint)[] expected = new[]
            {
                (spAfterPush +  0u, 0x11111111u),  // D0
                (spAfterPush +  4u, 0x22222222u),  // D1
                (spAfterPush +  8u, 0x33333333u),  // D2
                (spAfterPush + 12u, 0x44444444u),  // D3
                (spAfterPush + 16u, 0x0000AAAAu),  // A0
            };
            for (int i = 0; i < expected.Length; i++)
            {
                uint addr = expected[i].Item1;
                uint want = expected[i].Item2;
                byte b0 = machine.Bus.ReadMemory(addr + 0u);
                byte b1 = machine.Bus.ReadMemory(addr + 1u);
                byte b2 = machine.Bus.ReadMemory(addr + 2u);
                byte b3 = machine.Bus.ReadMemory(addr + 3u);
                uint got = ((uint)b0 << 24) | ((uint)b1 << 16) | ((uint)b2 << 8) | b3;
                Assert.That(got, Is.EqualTo(want),
                    "Slot " + i + " at $" + addr.ToString("X8") + " expected $" + want.ToString("X8")
                    + " got $" + got.ToString("X8") + " (big-endian longword).");
            }

            DapTestReporter.RecordStep(Fixture, machine,
                "After MOVEM.L D0-D3/A0, -(A7) — A7 = $" + spAfterPush.ToString("X8")
                + ", layout [D0|D1|D2|D3|A0] verified big-endian longwords.");

            // Trash the registers — 4× MOVEQ + 1× LEA.
            for (int i = 0; i < 5; i++) machine.MC68K.ExecuteOneSafe();
            Assert.That(machine.MC68K.Registers.D0, Is.EqualTo(0u));
            Assert.That(machine.MC68K.Registers.D3, Is.EqualTo(0u));
            Assert.That(machine.MC68K.Registers.A0, Is.EqualTo(0u));

            // MOVEM.L (A7)+, D0-D3/A0 — restore + verify byte-for-byte recovery.
            machine.MC68K.ExecuteOneSafe();
            Assert.That(machine.MC68K.Registers.SSP, Is.EqualTo(spStart),
                "MOVEM.L postincrement of 5 longwords: A7 delta = +20 → back to start.");
            Assert.That(machine.MC68K.Registers.D0, Is.EqualTo(0x11111111u));
            Assert.That(machine.MC68K.Registers.D1, Is.EqualTo(0x22222222u));
            Assert.That(machine.MC68K.Registers.D2, Is.EqualTo(0x33333333u));
            Assert.That(machine.MC68K.Registers.D3, Is.EqualTo(0x44444444u));
            Assert.That(machine.MC68K.Registers.A0, Is.EqualTo(0x0000AAAAu));

            DapTestReporter.RecordStep(Fixture, machine,
                "After MOVEM.L (A7)+, D0-D3/A0 — A7 = $" + machine.MC68K.Registers.SSP.ToString("X8")
                + ", D0=$" + machine.MC68K.Registers.D0.ToString("X8")
                + ", D1=$" + machine.MC68K.Registers.D1.ToString("X8")
                + ", D2=$" + machine.MC68K.Registers.D2.ToString("X8")
                + ", D3=$" + machine.MC68K.Registers.D3.ToString("X8")
                + ", A0=$" + machine.MC68K.Registers.A0.ToString("X8"));

            DapTestReporter.EndTest(Fixture,
                "MOVEM.L save+restore balanced OK, A7 delta -20/+20 OK, all 5 registers byte-exact OK");

            string outPath = Path.Combine(TestContext.CurrentContext.WorkDirectory, "DapTestReport.md");
            DapTestReporter.WriteReport(Fixture, outPath);
        }
    }
}
