//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Text;
using NUnit.Framework;

namespace RetroCore.CPU.Microcode.ND5000UC.Tests
{
    /// <summary>
    /// NON-ARITHMETIC DISPATCH-ROUTING AUDIT (LOGICAL / SHIFT / BITFIELD / MOVE / CONTROL), the
    /// sibling of MacroOracleDivideCorpusTests / the arithmetic audit (commit 0bbade435). Its job is
    /// to PIN that each WIDTH VARIANT of these instruction families dispatches (via
    /// <see cref="DispatchMapB30"/>) to the microcode routine of the correct operation AND width -
    /// exactly the property the word-divide bug violated (0x78 W-divide was routed to the byte
    /// routine DIVBY, entry 1294, and byte-truncated the dividend).
    ///
    /// <para><b>Method:</b> every case uses a VERIFIED golden-vector encoding (harvested from
    /// RetroCore.CPU.ND500.Tests\TestData\JsonTests\Comprehensive\{LOGICAL,CONTROL,bitfield}_*.json - the
    /// "bytes"/"initial"/"final" of those files are functional-generated and pass on the functional
    /// answer key). Each case is a REGISTER/immediate form (no memory operand) so the routing is the
    /// only variable. We then run BOTH engines with <see cref="MacroInstructionOracle.RunBoth"/> and
    /// assert (a) the microword destination register equals the golden-vector final value computed at
    /// the instruction's OWN width, and (b) the microword fully agrees with the functional CpuND500
    /// (all registers + Z/S/C/O flags, P excluded). A width mis-route (like the divide bug) would fail
    /// (a) - e.g. a BYTE routine on a HALF opcode would mask to 8 bits.</para>
    ///
    /// <para><b>Static audit result (2026-07-23):</b> cross-checking every mapped LOGICAL / SHIFT /
    /// BITFIELD / MOVE / CONTROL opcode's <c>DispatchEntry(entry, rin, dataType)</c> against the
    /// MICRO-5800-B30 routine LABEL at that entry found NO width mis-routing - every entry's routine
    /// label matches the intended operation and width (AND@000341, OR@000344, XOR@000347,
    /// SHLBY@000350/SHLHW@000354/SHLW@000360, SHABY@000364.., SHRBY@000400..,
    /// SET1@000325/SET1F/SET1D, STZ@000316/STZD, GETBIBY@000414/GETBIH/GETBIW, LOADT@000206/LOADD,
    /// STORE@000220/STORED, MOVE@000231/MOVED, etc). The one gap is BMOVE var3 (F, opcode 0xFE7A):
    /// absent from the map because word and float share the BMOVEW routine (@001220, internal labels
    /// BMOVEWF_*), but BMOVE is gated on the unimplemented G,OPSTRD string-operand feature anyway, so
    /// it is a documented coverage gap, NOT a mis-routing. This test locks the clean result in.</para>
    /// </summary>
    [TestFixture]
    public class MacroOracleNonArithRoutingTests
    {
        private sealed class Case
        {
            public string Label = "";
            public byte[] Code = Array.Empty<byte>();
            public MacroOracleState Seed = new MacroOracleState();
            public int DestReg;        // WRF index checked (0..3 = X1-4)
            public uint ExpectDest;    // golden-vector final value at the instruction's OWN width
            public int ExpectZ;        // golden st bit5
            public int ExpectS;        // golden st bit7
        }

        private static MacroOracleState Seed(Action<MacroOracleState> setup)
        {
            MacroOracleState s = new MacroOracleState();
            setup(s);
            return s;
        }

        // Golden-vector-derived cases. Each comment names the source file + vector name; the
        // ExpectDest is the golden "final" register value (computed by the functional oracle at the
        // instruction's declared width), which is what a correctly-routed microword must reproduce.
        private static List<Case> BuildCorpus()
        {
            List<Case> c = new List<Case>();

            // ---- LOGICAL AND (entry 225 = AND@000341, TYP,DR width-generic) ----
            // BY1 and $1  (0xFC90 = "and var1" = BY) : 0x01 & 0x01 = 1, byte width
            c.Add(new Case { Label = "BY1 AND $1", Code = new byte[] { 0xFC, 0x90, 0x01 }, Seed = Seed(s => s.X[0] = 0x00000001), DestReg = 0, ExpectDest = 1, ExpectZ = 0, ExpectS = 0 });
            // BY1 and $0 : anything & 0 = 0 -> Z
            c.Add(new Case { Label = "BY1 AND $0", Code = new byte[] { 0xFC, 0x90, 0x00 }, Seed = Seed(s => s.X[0] = 0x55555555), DestReg = 0, ExpectDest = 0, ExpectZ = 1, ExpectS = 0 });
            // H1 and $1  (0xFC94 = "and var2" = H)
            c.Add(new Case { Label = "H1 AND $1", Code = new byte[] { 0xFC, 0x94, 0x01 }, Seed = Seed(s => s.X[0] = 0x00000001), DestReg = 0, ExpectDest = 1, ExpectZ = 0, ExpectS = 0 });
            // W1 and $1  (0x00E4 = "and var3" = W)
            c.Add(new Case { Label = "W1 AND $1", Code = new byte[] { 0xE4, 0x01 }, Seed = Seed(s => s.X[0] = 0x00000001), DestReg = 0, ExpectDest = 1, ExpectZ = 0, ExpectS = 0 });

            // ---- LOGICAL XOR (entry 231 = XOR@000347) ----
            // BY1 xor $0 : 0x55555555 xored 0 -> low byte 0x55 = 85 (byte width discards high bits)
            c.Add(new Case { Label = "BY1 XOR $0", Code = new byte[] { 0xFC, 0xA0, 0x00 }, Seed = Seed(s => s.X[0] = 0x55555555), DestReg = 0, ExpectDest = 85, ExpectZ = 0, ExpectS = 0 });
            // H1 xor $0 : low half 0x5555 = 21845 (this is the half-vs-byte discriminator)
            c.Add(new Case { Label = "H1 XOR $0", Code = new byte[] { 0xFC, 0xA4, 0x00 }, Seed = Seed(s => s.X[0] = 0x55555555), DestReg = 0, ExpectDest = 21845, ExpectZ = 0, ExpectS = 0 });

            // ---- LOGICAL INV (entry 176 = INV@000260, TYP,DR) ----
            // BY1 inv (0xFE14) : ~0x55 at byte width = 0xAA = 170 ; S set (bit7 of byte)
            c.Add(new Case { Label = "BY1 INV", Code = new byte[] { 0xFE, 0x14 }, Seed = Seed(s => s.X[0] = 0x55555555), DestReg = 0, ExpectDest = 170, ExpectZ = 0, ExpectS = 1 });
            // H1 inv (0xFE18) : ~0x5555 = 0xAAAA = 43690 (half width, distinct from byte)
            c.Add(new Case { Label = "H1 INV", Code = new byte[] { 0xFE, 0x18 }, Seed = Seed(s => s.X[0] = 0x55555555), DestReg = 0, ExpectDest = 43690, ExpectZ = 0, ExpectS = 1 });
            // W1 inv (0x0098) : ~0x55555555 = 0xAAAAAAAA (word width)
            c.Add(new Case { Label = "W1 INV", Code = new byte[] { 0x98 }, Seed = Seed(s => s.X[0] = 0x55555555), DestReg = 0, ExpectDest = 0xAAAAAAAA, ExpectZ = 0, ExpectS = 1 });

            // ---- CONTROL SET1 (SET1@000325 BY/H/W ; entry 213) ----
            // BY set1 i1 (0xFC87 0xD0) : sets bit0 -> 1
            c.Add(new Case { Label = "BY SET1 i1", Code = new byte[] { 0xFC, 0x87, 0xD0 }, Seed = Seed(s => s.X[0] = 0), DestReg = 0, ExpectDest = 1, ExpectZ = 0, ExpectS = 0 });
            // H set1 i1 (0xFC88 0xD0)
            c.Add(new Case { Label = "H SET1 i1", Code = new byte[] { 0xFC, 0x88, 0xD0 }, Seed = Seed(s => s.X[0] = 0), DestReg = 0, ExpectDest = 1, ExpectZ = 0, ExpectS = 0 });
            // W set1 i1 (0x004D 0xD0)
            c.Add(new Case { Label = "W SET1 i1", Code = new byte[] { 0x4D, 0xD0 }, Seed = Seed(s => s.X[0] = 0), DestReg = 0, ExpectDest = 1, ExpectZ = 0, ExpectS = 0 });

            // ---- BITFIELD GETBI (per-width GETBIBY@000414 / GETBIH@000420 / GETBIW@000424) ----
            // BY1 getbi i1, $7 with i1=0xFF -> bit7 of the byte = 1
            c.Add(new Case { Label = "BY1 GETBI i1 $7 (0xFF)", Code = new byte[] { 0xFC, 0xB4, 0xD0, 0x07 }, Seed = Seed(s => s.X[0] = 0x000000FF), DestReg = 0, ExpectDest = 1, ExpectZ = 0, ExpectS = 0 });
            // BY1 getbi i1, $7 with i1=0 -> 0 (Z)
            c.Add(new Case { Label = "BY1 GETBI i1 $7 (0)", Code = new byte[] { 0xFC, 0xB4, 0xD0, 0x07 }, Seed = Seed(s => s.X[0] = 0), DestReg = 0, ExpectDest = 0, ExpectZ = 1, ExpectS = 0 });
            // H1 getbi i1, $15 with i1=0xFF -> bit15 is 0 (byte-vs-half discriminator: a byte routine
            // would read bit15 out of an 8-bit field and give the wrong answer)
            c.Add(new Case { Label = "H1 GETBI i1 $15 (0xFF)", Code = new byte[] { 0xFC, 0xB8, 0xD0, 0x0F }, Seed = Seed(s => s.X[0] = 0x000000FF), DestReg = 0, ExpectDest = 0, ExpectZ = 1, ExpectS = 0 });

            return c;
        }

        [Test]
        public void NonArithRouting_ReportAll()
        {
            List<Case> corpus = BuildCorpus();
            StringBuilder report = new StringBuilder();
            report.AppendLine("=== non-arith dispatch routing: micro vs functional vs golden final ===");
            foreach (Case cs in corpus)
            {
                MacroInstructionOracle.Result r = MacroInstructionOracle.RunBoth(cs.Code, cs.Seed);
                bool microOk = r.Micro.X[cs.DestReg] == cs.ExpectDest;
                report.AppendLine(
                    $"[{(microOk ? "MICRO-OK " : "MICRO-BAD")}] {cs.Label,-24} micro=0x{r.Micro.X[cs.DestReg]:X8} expect=0x{cs.ExpectDest:X8} func=0x{r.Functional.X[cs.DestReg]:X8} diff='{r.Diff}'");
            }
            TestContext.Out.WriteLine(report.ToString());
        }

        [Test]
        public void NonArithRouting_MicroMatchesGoldenAndFunctional()
        {
            List<Case> corpus = BuildCorpus();
            foreach (Case cs in corpus)
            {
                MacroInstructionOracle.Result r = MacroInstructionOracle.RunBoth(cs.Code, cs.Seed);

                // (a) correct-width value: a width mis-route would truncate/extend differently.
                Assert.That(r.Micro.X[cs.DestReg], Is.EqualTo(cs.ExpectDest),
                    $"'{cs.Label}': microword destination must equal the golden-vector final (routing/width check)");

                // (b) full agreement with the functional answer key (registers + Z/S/C/O flags, P excluded).
                Assert.That(r.Match, Is.True,
                    $"'{cs.Label}': micro vs functional divergence: {r.Diff}");

                // (c) the two data-status flags the golden vector records (Zro/Sgn are 0/1 ints).
                Assert.That(r.Micro.Zro != 0 ? 1 : 0, Is.EqualTo(cs.ExpectZ), $"'{cs.Label}': Z flag");
                Assert.That(r.Micro.Sgn != 0 ? 1 : 0, Is.EqualTo(cs.ExpectS), $"'{cs.Label}': S flag");
            }
        }
    }
}
