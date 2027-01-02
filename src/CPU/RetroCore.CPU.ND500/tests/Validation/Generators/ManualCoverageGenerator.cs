//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
using System;
using System.Collections.Generic;
using RetroCore.CPU.ND500;

namespace RetroCore.CPU.ND500.Tests.Validation.Generators
{
    /// <summary>
    /// Scenarios, written from ND-05.009.4, for instructions that had no vector in the ND500
    /// Conformance Corpus (the corpus_coverage gate in nd500x lists them).
    /// </summary>
    /// <remarks>
    /// <para>
    /// Every expectation comes from the instruction's manual section. Where the manual leaves a
    /// detail open, no vector depends on it: UMUL's Z and S are pinned only where the stored low
    /// word and the 64-bit product agree, INTR avoids exact halves, and PSUM avoids a carry out
    /// of the product.
    /// </para>
    /// <para>
    /// Instruction lengths come from the ND-500 assembler, not from a hand count. One instance
    /// is registered per instruction class; each owns only the mnemonics listed in
    /// <see cref="Owned"/>, and the older generators leave those alone.
    /// </para>
    /// </remarks>
    public class ManualCoverageGenerator : VariantDrivenGenerator
    {
        private readonly string _instructionClass;

        public ManualCoverageGenerator(string instructionClass)
        {
            _instructionClass = instructionClass;
        }

        public override string InstructionClass => _instructionClass;

        /// <summary>The mnemonics this generator owns.</summary>
        public static readonly HashSet<string> Owned = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "clr", "umul", "udiv", "psum", "axi", "int", "intr",
            "lind", "cind", "rladdr", "bladdr", "bmove", "if-stgo",
            "smvwh", "smvun", "smvtr", "smvtu", "scotr", "sloca",
            "st1=:", "ote1=:", "ote2=:", "mte1=:", "mte2=:", "cte1=:", "cte2=:", "temm1=:", "temm2=:",
            "ced=:", "cad=:", "ces=:", "cas=:", "ps=:", "tos=:", "tha=:", "p=:", "cad:=",
            "a1:=", "a2:=", "a3:=", "a4:=", "a1=:", "a2=:", "a3=:", "a4=:",
            "rdus", "wdus", "phyladr", "rwip", "rpgu", "zwip", "zpgu", "sregbl", "lregbl", "scntxt", "lcntxt", "svers", "scpuno", "ps:=", "rphs", "wphs",
        };

        private const uint Z = 0x20, C = 0x40, S = 0x80, K = 0x100, O = 0x200;
        private const uint ATR = 1u << 22, ATW = 1u << 23;   // address trap read and write: a data address in the area that LL and HL guard
        private const uint DZ = 1u << 12;

        /// <summary>
        /// Each mnemonic is emitted once, from its first variant; register numbers and data types
        /// are spelled out in the cases themselves.
        /// </summary>
        public override List<ComprehensiveTestScenario> GenerateForMnemonic(string mnemonic, List<InstructionSpec> variants)
        {
            // ENTT keeps its older cases; the trap delivery cases are added next to them.
            if (variants.Count != 0 && mnemonic.Equals("entt", StringComparison.OrdinalIgnoreCase))
                return TrapDelivery(variants[0]);
            if (variants.Count == 0 || !Owned.Contains(mnemonic))
                return new List<ComprehensiveTestScenario>();
            return GenerateForVariant(variants[0], "W");
        }

        protected override List<ComprehensiveTestScenario> GenerateForVariant(InstructionSpec v, string dataType)
        {
            switch (v.Mnemonic.ToLowerInvariant())
            {
                case "clr": return Clr(v);
                case "umul": return Umul(v);
                case "udiv": return Udiv(v);
                case "psum": return Psum(v);
                case "axi": return Axi(v);
                case "int": return IntPart(v, false);
                case "intr": return IntPart(v, true);
                case "lind": return Lind(v);
                case "cind": return Cind(v);
                case "rladdr": return LoadAddress(v, "RLADDR", "r");
                case "bladdr": return LoadAddress(v, "BLADDR", "b");
                case "bmove": return Bmove(v);
                case "if-stgo": return IfNotStGo(v);
                case "smvwh": return Smvwh(v);
                case "smvun": return Smvun(v);
                case "smvtr": return Smvtr(v);
                case "smvtu": return Smvtu(v);
                case "scotr": return Scotr(v);
                case "sloca": return Sloca(v);
                case "cad:=": return LoadCad(v);
                case "ps:=": return LoadPs(v);
                case "rphs": return PhysicalSegmentCopy(v, read: true);
                case "wphs": return PhysicalSegmentCopy(v, read: false);
                case "rdus": return Rdus(v);
                case "wdus": return Wdus(v);
                case "phyladr": return Phyladr(v);
                case "rwip": return ReadPageBits(v, "RWIP", wip: true);
                case "rpgu": return ReadPageBits(v, "RPGU", wip: false);
                case "zwip": return ClearPageBit(v, "ZWIP", wip: true);
                case "zpgu": return ClearPageBit(v, "ZPGU", wip: false);
                case "sregbl": return RegisterBlock(v, store: true);
                case "lregbl": return RegisterBlock(v, store: false);
                case "scntxt": return RegisterBlock(v, store: true, context: true);
                case "lcntxt": return RegisterBlock(v, store: false, context: true);
                case "svers": return StoreConstant(v, "SVERS", 0x00002E9A);
                case "scpuno": return StoreConstant(v, "SCPUNO", 0);
                default:
                    string m = v.Mnemonic.ToLowerInvariant();
                    if (m.EndsWith("=:") && m.Length > 3 && m[0] == 'a' && char.IsDigit(m[1]))
                        return FloatHalf(v, m[1] - '0', store: true);
                    if (m.EndsWith(":=") && m.Length > 3 && m[0] == 'a' && char.IsDigit(m[1]))
                        return FloatHalf(v, m[1] - '0', store: false);
                    if (m.EndsWith("=:"))
                        return StoreSpecial(v, m.Substring(0, m.Length - 2));
                    return new List<ComprehensiveTestScenario>();
            }
        }

        private static uint F(double v) => ND500Float.FromIeee754Single((float)v).Bits;
        private static ulong D(double v) => ND500Double.FromIeee754Double(v).Bits;

        // ------------------------------------------------------------- 10.16 CLR

        /// <summary>
        /// "0 -> Rn. The register is set to all zeroes. For all integer data types, the entire
        /// register is cleared." Data status: "1 -> Z" (C, S and O are not named: reset).
        /// </summary>
        private List<ComprehensiveTestScenario> Clr(InstructionSpec v)
        {
            var list = new List<ComprehensiveTestScenario>();
            foreach (string t in new[] { "BI", "BY", "H", "W" })
            {
                for (int n = 1; n <= 4; n++)
                {
                    list.Add(Case(v, $"Clr_{t}{n}", $"{t}{n} CLR",
                        new Dictionary<string, uint> { [$"i{n}"] = 0xFFFFFFFF, ["st"] = C | S | O },
                        new Dictionary<string, uint> { [$"i{n}"] = 0, ["st"] = Z }));
                }
            }
            for (int n = 1; n <= 4; n++)
            {
                list.Add(Case(v, $"Clr_F{n}", $"F{n} CLR",
                    new Dictionary<string, uint> { [$"a{n}"] = F(-3.5), [$"e{n}"] = 0x12345678, ["st"] = S },
                    new Dictionary<string, uint> { [$"a{n}"] = 0, [$"e{n}"] = 0x12345678, ["st"] = Z }));
                ulong d = D(-3.5);
                list.Add(Case(v, $"Clr_D{n}", $"D{n} CLR",
                    new Dictionary<string, uint> { [$"a{n}"] = (uint)(d >> 32), [$"e{n}"] = (uint)d | 1, ["st"] = S },
                    new Dictionary<string, uint> { [$"a{n}"] = 0, [$"e{n}"] = 0, ["st"] = Z }));
            }
            return list;
        }

        // ------------------------------------------------------------- 11.15 UMUL

        /// <summary>
        /// "The operands are treated as unsigned. The &lt;a&gt; operand is multiplied by the &lt;b&gt;
        /// operand and the product is stored in the &lt;c&gt; operand. The upper half of the double
        /// length result is stored in the specified register. ... Integer overflow occurs when the
        /// upper part is different from zero." Z/S: product = 0, product.signbit.
        /// </summary>
        private List<ComprehensiveTestScenario> Umul(InstructionSpec v)
        {
            var list = new List<ComprehensiveTestScenario>();
            void Add(string name, uint a, uint b, uint st)
            {
                ulong p = (ulong)a * b;
                list.Add(Case(v, $"Umul_{name}", "W1 UMUL I2,I3,I4",
                    new Dictionary<string, uint> { ["i1"] = 0xDEADBEEF, ["i2"] = a, ["i3"] = b, ["i4"] = 0x55555555, ["st"] = 0 },
                    new Dictionary<string, uint> { ["i1"] = (uint)(p >> 32), ["i4"] = (uint)p, ["st"] = st }));
            }
            Add("Small", 3, 4, 0);
            Add("Zero", 0, 12345, Z);
            Add("LargeNoOverflow", 0x7FFF, 0xFFFF, 0);           // 0x7FFE8001
            // Not generated: a product whose low word has bit 31 set. "product.signbit" may mean
            // bit 63 of the double length product or bit 31 of the stored <c>; they differ there.
            Add("OverflowUpperNonzero", 0x10001, 0x10000, O);   // 0x1_0001_0000
            return list;
        }

        // ------------------------------------------------------------- 11.16 UDIV

        /// <summary>
        /// "The operands are treated as unsigned. The &lt;a&gt; operand is divided by the &lt;b&gt;
        /// operand and the quotient is stored in the &lt;c&gt; operand. The remainder is stored in the
        /// specified register." Z/S from the quotient; &lt;b&gt; = 0 -> DZ.
        /// </summary>
        private List<ComprehensiveTestScenario> Udiv(InstructionSpec v)
        {
            var list = new List<ComprehensiveTestScenario>();
            void Add(string name, uint a, uint b, uint st)
            {
                list.Add(Case(v, $"Udiv_{name}", "W1 UDIV I2,I3,I4",
                    new Dictionary<string, uint> { ["i1"] = 0xDEADBEEF, ["i2"] = a, ["i3"] = b, ["i4"] = 0x55555555, ["st"] = 0 },
                    new Dictionary<string, uint> { ["i1"] = a % b, ["i4"] = a / b, ["st"] = st }));
            }
            Add("WithRemainder", 100, 7, 0);
            Add("ZeroQuotient", 5, 7, Z);
            Add("UnsignedDividend", 0xFFFFFFFF, 2, 0);          // 0x7FFFFFFF rem 1
            Add("QuotientSignBit", 0x80000000, 1, S);
            Add("LargeDivisor", 0xFFFFFFFE, 0xFFFFFFFF, Z);     // 0 rem 0xFFFFFFFE
            // UDIV_COMM @027502-@027505: the quotient is all ones, or zero for a zero dividend,
            // with ST,SAVA on it (C and O reset) and then DZ; UDIV_END stores it and a zero remainder.
            foreach ((string tag, uint dividend, uint quotient, uint st) in new[] { ("", 100u, 0xFFFFFFFFu, S | DZ), ("_ZeroDividend", 0u, 0u, Z | DZ) })
            {
                ComprehensiveTestScenario dz = Case(v, "Udiv_DivideByZero" + tag, "W1 UDIV I2,I3,I4",
                    new Dictionary<string, uint> { ["i1"] = 0x11, ["i2"] = dividend, ["i3"] = 0, ["i4"] = 0x44, ["st"] = C | O },
                    new Dictionary<string, uint> { ["i1"] = 0, ["i2"] = dividend, ["i3"] = 0, ["i4"] = quotient, ["st"] = st });
                dz.ExpectedTrap = TrapType.DivisionByZero;
                dz.ExpectedTrapBits = DZ;
                dz.ValidateNoTrap = false;
                list.Add(dz);
            }
            return list;
        }

        // ------------------------------------------------------------- 11.20 PSUM

        /// <summary>
        /// "&lt;x&gt; * &lt;y&gt; + Rn -> Rn". Z, S from the result; C is the carry from the most
        /// significant bit, O overflow. Only cases with no carry and no overflow are generated.
        /// </summary>
        private List<ComprehensiveTestScenario> Psum(InstructionSpec v)
        {
            var list = new List<ComprehensiveTestScenario>();
            void Add(string t, string name, int x, int y, int r, uint mask)
            {
                long res = (long)x * y + r;
                uint val = (uint)res & mask;
                uint signBit = (mask >> 1) + 1;
                uint st = (val == 0 ? Z : 0) | ((val & signBit) != 0 ? S : 0);
                list.Add(Case(v, $"Psum_{t}_{name}", $"{t}1 PSUM I2,I3",
                    new Dictionary<string, uint> { ["i1"] = (uint)r & mask, ["i2"] = (uint)x & mask, ["i3"] = (uint)y & mask, ["st"] = 0 },
                    new Dictionary<string, uint> { ["i1"] = val, ["st"] = st }));
            }
            Add("W", "Positive", 3, 4, 10, 0xFFFFFFFF);
            Add("W", "ZeroResult", 0, 5, 0, 0xFFFFFFFF);          // no carry: a mixed-sign zero would carry
            Add("W", "NegativeNoCarry", -2, 3, 2, 0xFFFFFFFF);
            Add("H", "Positive", 100, 20, 7, 0xFFFF);
            Add("BY", "Positive", 5, 6, 7, 0xFF);
            return list;
        }

        // ------------------------------------------------------------- 12.1 AXI

        /// <summary>
        /// "The value of the &lt;a&gt; operand is raised to the power of the &lt;i&gt; operand ... When
        /// &lt;i&gt; is zero, the result is one." A zero &lt;a&gt; with a negative &lt;i&gt; is an illegal
        /// operand value (IOV). Values are exact powers, so no rounding is involved.
        /// </summary>
        private List<ComprehensiveTestScenario> Axi(InstructionSpec v)
        {
            var list = new List<ComprehensiveTestScenario>();
            void Add(string name, double a, int i, double r)
            {
                uint st = r == 0 ? Z : (r < 0 ? S : 0);
                list.Add(Case(v, $"Axi_F_{name}", "F1 AXI A2,I3",
                    new Dictionary<string, uint> { ["a1"] = 0x12345678, ["a2"] = F(a), ["i3"] = (uint)i, ["st"] = 0 },
                    new Dictionary<string, uint> { ["a1"] = F(r), ["st"] = st }));
                ulong da = D(a), dr = D(r);
                list.Add(Case(v, $"Axi_D_{name}", "D1 AXI A2,I3",
                    new Dictionary<string, uint> { ["a1"] = 0x12345678, ["e1"] = 0x9ABCDEF0, ["a2"] = (uint)(da >> 32), ["e2"] = (uint)da, ["i3"] = (uint)i, ["st"] = 0 },
                    new Dictionary<string, uint> { ["a1"] = (uint)(dr >> 32), ["e1"] = (uint)dr, ["st"] = st }));
            }
            Add("TwoCubed", 2.0, 3, 8.0);
            Add("ZeroPowerIsOne", 3.0, 0, 1.0);
            Add("NegativePower", 2.0, -2, 0.25);
            Add("NegativeBaseOdd", -2.0, 3, -8.0);
            Add("NegativeBaseEven", -2.0, 2, 4.0);
            Add("OneToAnyPower", 1.0, 17, 1.0);
            ComprehensiveTestScenario iov = Case(v, "Axi_F_ZeroNegativePower", "F1 AXI A2,I3",
                new Dictionary<string, uint> { ["a2"] = 0, ["i3"] = unchecked((uint)-1), ["st"] = 0 }, new Dictionary<string, uint>());
            iov.ExpectedTrap = TrapType.IllegalOperandValue;
            iov.ExpectedTrapBits = 1UL << 16;
            iov.ValidateNoTrap = false;
            list.Add(iov);
            return list;
        }

        // ------------------------------------------------------------- 10.34/10.35 INT INTR

        /// <summary>
        /// INT: "The truncated integer part of the &lt;x&gt; operand ... No rounding is performed."
        /// INTR: "The rounded integer part". Exact halves are not generated (the manual does not
        /// say how a tie rounds here).
        /// </summary>
        private List<ComprehensiveTestScenario> IntPart(InstructionSpec v, bool round)
        {
            var list = new List<ComprehensiveTestScenario>();
            string m = round ? "INTR" : "INT";
            void Add(string name, double x)
            {
                double r = round ? Math.Round(x, MidpointRounding.AwayFromZero) : Math.Truncate(x);
                if (Math.Abs(x - Math.Truncate(x)) == 0.5) throw new ArgumentException("tie not generated");
                uint st = r == 0 ? Z : (r < 0 ? S : 0);
                list.Add(Case(v, $"{m}_F_{name}", $"F1 {m} A2",
                    new Dictionary<string, uint> { ["a1"] = 0x12345678, ["a2"] = F(x), ["st"] = 0 },
                    new Dictionary<string, uint> { ["a1"] = F(r), ["st"] = st }));
                ulong dx = D(x), dr = D(r);
                list.Add(Case(v, $"{m}_D_{name}", $"D1 {m} A2",
                    new Dictionary<string, uint> { ["a1"] = 0x12345678, ["e1"] = 0x9ABCDEF0, ["a2"] = (uint)(dx >> 32), ["e2"] = (uint)dx, ["st"] = 0 },
                    new Dictionary<string, uint> { ["a1"] = (uint)(dr >> 32), ["e1"] = (uint)dr, ["st"] = st }));
            }
            Add("PositiveLow", 2.25);
            Add("PositiveHigh", 2.75);
            Add("NegativeLow", -2.25);
            Add("NegativeHigh", -2.75);
            Add("Whole", 7.0);
            Add("BelowOne", 0.375);
            Add("Large", 1048576.75);
            return list;
        }

        // ------------------------------------------------------------- 15.8/15.9 LIND CIND

        /// <summary>
        /// LIND: "&lt;index&gt; -> Rn", then outside [lower, upper] "1->K, illegal index trap
        /// condition", else "0->K". Z and S from &lt;index&gt;.
        /// </summary>
        private List<ComprehensiveTestScenario> Lind(InstructionSpec v)
        {
            var list = new List<ComprehensiveTestScenario>();
            void Add(string t, string name, int index, int lower, int upper, uint mask)
            {
                uint signBit = (mask >> 1) + 1;
                uint val = (uint)index & mask;
                uint st = (val == 0 ? Z : 0) | ((val & signBit) != 0 ? S : 0);
                var init = new Dictionary<string, uint> { ["i1"] = 0xDEADBEEF, ["i2"] = val, ["i3"] = (uint)lower & mask, ["i4"] = (uint)upper & mask, ["st"] = K | C | O };
                if (index < lower || index > upper)
                {
                    list.Add(TrapCase(Case(v, $"Lind_{t}_{name}", $"{t}1 LIND I2,I3,I4", init, new Dictionary<string, uint>()),
                        TrapType.IllegalIndex, 1UL << 26));
                    return;
                }
                list.Add(Case(v, $"Lind_{t}_{name}", $"{t}1 LIND I2,I3,I4", init,
                    new Dictionary<string, uint> { ["i1"] = val, ["st"] = st }));
            }
            Add("W", "InRange", 5, -10, 10, 0xFFFFFFFF);
            Add("W", "Zero", 0, -10, 10, 0xFFFFFFFF);
            Add("W", "Negative", -3, -10, 10, 0xFFFFFFFF);
            Add("W", "AtLower", -10, -10, 10, 0xFFFFFFFF);
            Add("W", "AtUpper", 10, -10, 10, 0xFFFFFFFF);
            Add("BY", "SignedByte", -5, -10, 10, 0xFF);
            Add("H", "InRange", 300, 1, 1000, 0xFFFF);
            Add("W", "AboveUpper", 11, -10, 10, 0xFFFFFFFF);
            Add("W", "BelowLower", -11, -10, 10, 0xFFFFFFFF);
            return list;
        }

        /// <summary>
        /// CIND: "Rn * (&lt;upper&gt; - &lt;lower&gt; + 1) + &lt;index&gt; -> Rn" with the same range
        /// check. Z from the result, O on overflow. The manual's S line is garbled in this copy
        /// ("result.signbit = 0 -> S"), so only non-negative results are generated.
        /// </summary>
        private List<ComprehensiveTestScenario> Cind(InstructionSpec v)
        {
            var list = new List<ComprehensiveTestScenario>();
            void Add(string t, string name, int rn, int index, int lower, int upper, uint mask)
            {
                long res = (long)rn * (upper - lower + 1) + index;
                uint val = (uint)res & mask;
                var init = new Dictionary<string, uint> { ["i1"] = (uint)rn & mask, ["i2"] = (uint)index & mask, ["i3"] = (uint)lower & mask, ["i4"] = (uint)upper & mask, ["st"] = K | C | O };
                if (index < lower || index > upper)
                {
                    list.Add(TrapCase(Case(v, $"Cind_{t}_{name}", $"{t}1 CIND I2,I3,I4", init, new Dictionary<string, uint>()),
                        TrapType.IllegalIndex, 1UL << 26));
                    return;
                }
                list.Add(Case(v, $"Cind_{t}_{name}", $"{t}1 CIND I2,I3,I4", init,
                    new Dictionary<string, uint> { ["i1"] = val, ["st"] = val == 0 ? Z : 0 }));
            }
            Add("W", "TwoDimensions", 2, 3, 1, 4, 0xFFFFFFFF);     // 2*4+3 = 11
            Add("W", "ZeroResult", 0, 0, 0, 9, 0xFFFFFFFF);
            Add("W", "NegativeBounds", 3, -2, -5, 5, 0xFFFFFFFF);   // 3*11-2 = 31
            Add("H", "ThirdDimension", 7, 9, 2, 9, 0xFFFF);          // 7*8+9 = 65
            Add("BY", "Small", 1, 2, 0, 3, 0xFF);                    // 1*4+2 = 6
            Add("W", "OutOfRange", 1, 10, 0, 9, 0xFFFFFFFF);
            return list;
        }

        // ------------------------------------------------------------- 15.5/15.6 RLADDR BLADDR

        /// <summary>
        /// "addr(&lt;operand&gt;) -> R" (or B). "Registers and constants have no address in memory
        /// and are illegal as operands." Data status: "address = 0 -> Z".
        /// </summary>
        private List<ComprehensiveTestScenario> LoadAddress(InstructionSpec v, string m, string reg)
        {
            var list = new List<ComprehensiveTestScenario>();
            foreach (string t in new[] { "BI", "BY", "H", "W", "D" })
            {
                list.Add(Case(v, $"{m}_{t}_Absolute", $"{t} {m} 0x23456",
                    new Dictionary<string, uint> { [reg] = 0xDEADBEEC, ["b"] = 0x30000, ["st"] = Z | C | S | O },
                    new Dictionary<string, uint> { [reg] = 0x23456, ["st"] = 0 }));
            }
            list.Add(Case(v, $"{m}_W_Local", $"W {m} B.8",
                new Dictionary<string, uint> { [reg] = 0, ["b"] = 0x30000, ["st"] = 0 },
                new Dictionary<string, uint> { [reg] = 0x30008, ["st"] = 0 }));
            list.Add(Case(v, $"{m}_W_AddressZero", $"W {m} 0x0",
                new Dictionary<string, uint> { [reg] = 0x1234, ["b"] = 0x30000, ["st"] = 0 },
                new Dictionary<string, uint> { [reg] = 0, ["st"] = Z }));
            list.Add(TrapCase(Case(v, $"{m}_W_Register", $"W {m} I1",
                new Dictionary<string, uint> { ["b"] = 0x30000, ["st"] = 0 }, new Dictionary<string, uint>()),
                TrapType.IllegalOperandSpecifier, 1UL << 34));
            return list;
        }

        // ------------------------------------------------------------- 15.1 BMOVE

        /// <summary>
        /// "&lt;m&gt; elements are moved from the &lt;source&gt; to the &lt;dest&gt; operand. The operands
        /// are pointers to the start of the blocks. Overlap is taken care of. ... When a register or
        /// a constant is specified as a source operand, the destination string is filled with &lt;m&gt;
        /// elements equal to the value of the &lt;source&gt; operand." Data status: "All cleared".
        /// </summary>
        private List<ComprehensiveTestScenario> Bmove(InstructionSpec v)
        {
            var list = new List<ComprehensiveTestScenario>();
            ComprehensiveTestScenario Make(string name, string asm, Dictionary<string, uint> regs,
                Dictionary<uint, uint> memBefore, Dictionary<uint, uint> memAfter)
            {
                regs["st"] = Z | C | S | O;
                var sc = Case(v, $"Bmove_{name}", asm, regs, new Dictionary<string, uint> { ["st"] = 0 });
                foreach (var kv in memBefore) sc.InitialMemory[kv.Key] = kv.Value;
                foreach (var kv in memAfter) sc.ExpectedMemory[kv.Key] = kv.Value;
                return sc;
            }
            var words = new Dictionary<uint, uint>();
            var wordsAfter = new Dictionary<uint, uint>();
            for (uint i = 0; i < 12; i++) { words[0x2000 + i] = 0x10 + i; words[0x2100 + i] = 0xEE; }
            for (uint i = 0; i < 16; i++) wordsAfter[0x2100 + i] = i < 12 ? 0x10 + i : 0xEEu;
            for (uint i = 12; i < 16; i++) words[0x2100 + i] = 0xEE;
            list.Add(Make("W_ThreeWords", "W BMOVE 0x2000, 0x2100, $3", new Dictionary<string, uint>(), words, wordsAfter));

            var fillBefore = new Dictionary<uint, uint>();
            var fillAfter = new Dictionary<uint, uint>();
            for (uint i = 0; i < 20; i++) { fillBefore[0x2100 + i] = 0xEE; fillAfter[0x2100 + i] = i < 16 ? ((i % 4) == 0 ? 0x80u : 0u) : 0xEEu; }
            list.Add(Make("W_FillFromRegister", "W BMOVE I1, 0x2100, $4",
                new Dictionary<string, uint> { ["i1"] = 0x80000000 }, fillBefore, fillAfter));

            var ovBefore = new Dictionary<uint, uint>();
            var ovAfter = new Dictionary<uint, uint>();
            for (uint i = 0; i < 6; i++) ovBefore[0x2000 + i] = i + 1;          // 1 2 3 4 5 6
            uint[] ov = { 1, 1, 2, 3, 4, 6 };                                    // dest = src + 1, m = 4
            for (uint i = 0; i < 6; i++) ovAfter[0x2000 + i] = ov[i];
            list.Add(Make("BY_OverlapUpward", "BY BMOVE 0x2000, 0x2001, $4", new Dictionary<string, uint>(), ovBefore, ovAfter));

            var noneBefore = new Dictionary<uint, uint> { [0x2100] = 0xEE, [0x2000] = 0x11 };
            list.Add(Make("W_ZeroElements", "W BMOVE 0x2000, 0x2100, $0", new Dictionary<string, uint>(), noneBefore,
                new Dictionary<uint, uint> { [0x2100] = 0xEE }));
            return list;
        }

        // ------------------------------------------------------------- 13.3 IF -ST GO

        /// <summary>
        /// "IF &lt;rel&gt; GO &lt;bit No./r/BY&gt;, &lt;&lt;displacement&gt;&gt;": -ST jumps when the status bit
        /// is not set. "&lt;bit No.&gt; has the range 0 to 29 inclusive. Other values ... will cause an
        /// illegal operand value trap condition; ... the jump is performed if &lt;rel&gt; is -ST."
        /// A taken jump leaves BT (bit 18) off: it comes on only when the branch trap is enabled.
        /// The displacement is 10, not the instruction length, so taken and not taken end at
        /// different P.
        /// </summary>
        private List<ComprehensiveTestScenario> IfNotStGo(InstructionSpec v)
        {
            var list = new List<ComprehensiveTestScenario>();
            void Add(string name, int bit, uint st, bool taken)
            {
                var sc = Case(v, $"IfNotStGo_{name}", $"if-stgo ${bit}, $10",
                    new Dictionary<string, uint> { ["st"] = st },
                    new Dictionary<string, uint> { ["st"] = st });
                if (taken)
                {
                    sc.ExpectedRegisters["pc"] = DefaultPC + 10;
                    sc.Tags.Add("taken");   // the exporter uses the generator's P only for taken branches
                }
                list.Add(sc);
            }
            Add("ZClear_Taken", 5, 0, true);
            Add("ZSet_NotTaken", 5, Z, false);
            Add("KSet_NotTaken", 8, K, false);
            Add("CClear_Taken", 6, S | Z, true);
            // "the jump is performed if <rel> is -ST": the jump comes before the trap (ND-500 microprogram 002232B, 002240B).
            ComprehensiveTestScenario illegal = TrapCase(Case(v, "IfNotStGo_Bit30_Illegal", "if-stgo $30, $10",
                new Dictionary<string, uint> { ["st"] = 0 }, new Dictionary<string, uint>()),
                TrapType.IllegalOperandValue, 1UL << 16);
            illegal.ExpectedRegisters["pc"] = DefaultPC + 10;
            illegal.Tags.Add("taken");
            list.Add(illegal);
            return list;
        }

        // ------------------------------------------------------------- chapter 14 byte strings

        private const uint DescA = 0x2000, DescB = 0x2008, DataA = 0x2100, DataB = 0x2200, Table = 0x2400;

        /// <summary>A byte-string case: descriptors at DescA/DescB, data at DataA/DataB.</summary>
        private ComprehensiveTestScenario StringCase(InstructionSpec v, string name, string asm,
            string a, string b, uint bCount, uint i1, uint i2, uint expI1, uint expI2, uint st,
            string? expectB = null, bool translate = false)
        {
            var sc = Case(v, name, asm,
                new Dictionary<string, uint> { ["i1"] = i1, ["i2"] = i2, ["st"] = C | O },
                new Dictionary<string, uint> { ["i1"] = expI1, ["i2"] = expI2, ["st"] = st });
            void Word(uint at, uint w)
            {
                sc.InitialMemory[at] = w >> 24; sc.InitialMemory[at + 1] = (w >> 16) & 0xFF;
                sc.InitialMemory[at + 2] = (w >> 8) & 0xFF; sc.InitialMemory[at + 3] = w & 0xFF;
            }
            Word(DescA, (uint)a.Length); Word(DescA + 4, DataA);
            Word(DescB, bCount); Word(DescB + 4, DataB);
            for (int k = 0; k < a.Length; k++) sc.InitialMemory[DataA + (uint)k] = a[k];
            for (int k = 0; k < bCount; k++) sc.InitialMemory[DataB + (uint)k] = k < b.Length ? b[k] : 0xEEu;
            if (expectB != null)
                for (int k = 0; k < bCount; k++) sc.ExpectedMemory[DataB + (uint)k] = k < expectB.Length ? expectB[k] : 0xEEu;
            if (translate)
            {
                // Lower case to upper; NUL stays 0; '$' becomes ESC (01BH); all else unchanged.
                for (uint c = 0; c < 256; c++)
                    sc.InitialMemory[Table + c] = c >= 'a' && c <= 'z' ? c - 32 : c == '$' ? 0x1Bu : c;
            }
            return sc;
        }

        /// <summary>
        /// 14.3 SMVWH: move while (S(I1) AND mask) = test. Terminating conditions (the table is one
        /// row out of line in this copy; read with the values beside their own rows): different
        /// bytes K=0 Z=0, source empty K=0 Z=1, dest full K=1 Z=1.
        /// </summary>
        private List<ComprehensiveTestScenario> Smvwh(InstructionSpec v) => new List<ComprehensiveTestScenario>
        {
            StringCase(v, "Smvwh_DifferentByte", "BY SMVWH 0x2000, 0x2008, $0xF0, $0x40", "ABC1", "", 8, 0, 0, 3, 3, 0, "ABC"),
            StringCase(v, "Smvwh_SourceEmpty", "BY SMVWH 0x2000, 0x2008, $0xF0, $0x40", "ABC", "", 8, 0, 0, 3, 3, Z, "ABC"),
            StringCase(v, "Smvwh_DestFull", "BY SMVWH 0x2000, 0x2008, $0xF0, $0x40", "ABCD", "", 2, 0, 0, 2, 2, K | Z, "AB"),
            StringCase(v, "Smvwh_FromOffset", "BY SMVWH 0x2000, 0x2008, $0xF0, $0x40", "12AB", "", 8, 2, 1, 4, 3, Z, "îAB"),
        };

        /// <summary>
        /// 14.4 SMVUN: move until (S(I1) AND mask) = test; "The byte satisfying the until-condition
        /// is not moved." byte found K=0 Z=1 (I1, I2 at the found byte), source empty K=0 Z=0,
        /// dest full K=1 Z=0.
        /// </summary>
        private List<ComprehensiveTestScenario> Smvun(InstructionSpec v) => new List<ComprehensiveTestScenario>
        {
            StringCase(v, "Smvun_ByteFound", "BY SMVUN 0x2000, 0x2008, $0x7F, $0x27", "AB'C", "", 8, 0, 0, 2, 2, Z, "AB"),
            StringCase(v, "Smvun_SourceEmpty", "BY SMVUN 0x2000, 0x2008, $0x7F, $0x27", "ABC", "", 8, 0, 0, 3, 3, 0, "ABC"),
            StringCase(v, "Smvun_DestFull", "BY SMVUN 0x2000, 0x2008, $0x7F, $0x27", "ABCD", "", 2, 0, 0, 2, 2, K, "AB"),
        };

        /// <summary>14.5 SMVTR: translated move. source empty K=0, dest full K=1; Z not named (reset).</summary>
        private List<ComprehensiveTestScenario> Smvtr(InstructionSpec v) => new List<ComprehensiveTestScenario>
        {
            StringCase(v, "Smvtr_SourceEmpty", "BY SMVTR 0x2000, 0x2008, 0x2400", "abc", "", 8, 0, 0, 3, 3, 0, "ABC", translate: true),
            StringCase(v, "Smvtr_DestFull", "BY SMVTR 0x2000, 0x2008, 0x2400", "abcd", "", 2, 0, 0, 2, 2, K, "AB", translate: true),
        };

        /// <summary>
        /// 14.6 SMVTU: translated move that drops translated zeros and stops at a translated ESC
        /// (01BH), which is not moved. escape found K=0 Z=1 (I1, I2 at the escape), source empty
        /// K=0 Z=0, dest full K=1 Z=0.
        /// </summary>
        private List<ComprehensiveTestScenario> Smvtu(InstructionSpec v) => new List<ComprehensiveTestScenario>
        {
            StringCase(v, "Smvtu_EscapeFound", "BY SMVTU 0x2000, 0x2008, 0x2400", "a\0b$c", "", 8, 0, 0, 3, 2, Z, "AB", translate: true),
            StringCase(v, "Smvtu_SourceEmptyDropsNul", "BY SMVTU 0x2000, 0x2008, 0x2400", "a\0b", "", 8, 0, 0, 3, 2, 0, "AB", translate: true),
            StringCase(v, "Smvtu_DestFull", "BY SMVTU 0x2000, 0x2008, 0x2400", "abcd", "", 2, 0, 0, 2, 2, K, "AB", translate: true),
        };

        /// <summary>
        /// 14.11 SCOTR: translated compare, bytes unsigned. exact match K=0 Z=1 S=0; source-1
        /// longer K=0 Z=0 S=0; source-2 longer K=0 Z=0 S=1; greater byte in source-1 K=1 Z=0 S=0;
        /// smaller K=1 Z=0 S=1 (I1, I2 at the differing elements).
        /// </summary>
        private List<ComprehensiveTestScenario> Scotr(InstructionSpec v) => new List<ComprehensiveTestScenario>
        {
            StringCase(v, "Scotr_ExactMatch", "BY SCOTR 0x2000, 0x2008, 0x2400", "abc", "ABC", 3, 0, 0, 3, 3, Z, translate: true),
            StringCase(v, "Scotr_GreaterInSource1", "BY SCOTR 0x2000, 0x2008, 0x2400", "abd", "ABC", 3, 0, 0, 2, 2, K, translate: true),
            StringCase(v, "Scotr_SmallerInSource1", "BY SCOTR 0x2000, 0x2008, 0x2400", "abb", "ABC", 3, 0, 0, 2, 2, K | S, translate: true),
            StringCase(v, "Scotr_Source1Longer", "BY SCOTR 0x2000, 0x2008, 0x2400", "abcd", "ABC", 3, 0, 0, 3, 3, 0, translate: true),
            StringCase(v, "Scotr_Source2Longer", "BY SCOTR 0x2000, 0x2008, 0x2400", "ab", "ABC", 3, 0, 0, 2, 2, S, translate: true),
        };

        /// <summary>
        /// 14.15 SLOCA: advance I1 until S(I1) = test. element found K=0 Z=1 (I1 at it), source
        /// empty K=0 Z=0. BI elements count from the left of each byte (7.3).
        /// </summary>
        private List<ComprehensiveTestScenario> Sloca(InstructionSpec v)
        {
            var list = new List<ComprehensiveTestScenario>
            {
                StringCase(v, "Sloca_BY_Found", "BY SLOCA 0x2000, $0x6C", "hello", "", 0, 0, 0, 2, 0, Z),
                StringCase(v, "Sloca_BY_FromOffset", "BY SLOCA 0x2000, $0x6C", "hello", "", 0, 3, 0, 3, 0, Z),
                StringCase(v, "Sloca_BY_NotFound", "BY SLOCA 0x2000, $0x7A", "hello", "", 0, 0, 0, 5, 0, 0),
            };
            // BI: 16 bits in bytes 0xFF 0xF7; the first 0 is bit 3 of byte 1 = element 8 + 4 = 12.
            var bi = Case(v, "Sloca_BI_FirstZeroBit", "BI SLOCA 0x2000, $0",
                new Dictionary<string, uint> { ["i1"] = 0, ["st"] = C | O },
                new Dictionary<string, uint> { ["i1"] = 12, ["st"] = Z });
            bi.InitialMemory[DescA] = 0; bi.InitialMemory[DescA + 1] = 0; bi.InitialMemory[DescA + 2] = 0; bi.InitialMemory[DescA + 3] = 16;
            bi.InitialMemory[DescA + 4] = 0; bi.InitialMemory[DescA + 5] = 0; bi.InitialMemory[DescA + 6] = 0x21; bi.InitialMemory[DescA + 7] = 0;
            bi.InitialMemory[DataA] = 0xFF; bi.InitialMemory[DataA + 1] = 0xF7;
            list.Add(bi);
            return list;
        }

        // ------------------------------------------------------------- 16.7-16.9 special registers

        private const uint PIA = 0x2;   // privileged instructions allowed (ST1 bit 1); not a data status bit

        /// <summary>
        /// 16.8 "special register =: &lt;operand/w/W&gt;": the register is stored; "special register
        /// = 0 -> Z, special register.signbit -> S"; "When storing the program counter ( P=: ), the
        /// contents of the operand will be the address of the P=: instruction"; "The instruction
        /// ST1=: does not affect the data status bits." Run with PIA set, since which of these are
        /// privileged is not stated here.
        /// </summary>
        private List<ComprehensiveTestScenario> StoreSpecial(InstructionSpec v, string reg)
        {
            var list = new List<ComprehensiveTestScenario>();
            string asm = $"{reg}=: I1";
            if (reg == "p")
            {
                list.Add(Case(v, "StoreSpecial_P", asm,
                    new Dictionary<string, uint> { ["i1"] = 0xDEADBEEF, ["st"] = PIA | C | O },
                    new Dictionary<string, uint> { ["i1"] = DefaultPC, ["st"] = PIA }));
                return list;
            }
            if (reg == "st1")
            {
                uint st = PIA | Z | S | K;
                list.Add(Case(v, "StoreSpecial_ST1", asm,
                    new Dictionary<string, uint> { ["i1"] = 0xDEADBEEF, ["st"] = st },
                    new Dictionary<string, uint> { ["i1"] = st, ["st"] = st }));
                return list;
            }
            if (reg == "ces" || reg == "cas")
            {
                // Not in the manual. The microprogram of the ND-500 (10611, 000511B and 000512B, then 012560B and 012561B) stores
                // P shifted 27 places to the right, the number of the segment the program runs in, and saves Z and S. The
                // cases run in segment 0, so the number is 0. Other segments are in TestND500_ExecutingSegment.
                list.Add(Case(v, $"StoreSpecial_{reg.ToUpperInvariant()}_Segment0", asm,
                    new Dictionary<string, uint> { ["i1"] = 0xDEADBEEF, ["st"] = PIA | C | O },
                    new Dictionary<string, uint> { ["i1"] = DefaultPC >> 27, ["st"] = PIA | Z }));
                return list;
            }
            bool domain = reg == "ced" || reg == "cad";
            uint[] values = domain ? new uint[] { 3, 0 } : reg == "ps" ? new uint[] { 0x1234, 0 } : new uint[] { 0x12345678, 0, 0x80000001 };
            foreach (uint val in values)
            {
                uint st = PIA | (val == 0 ? Z : 0) | ((val & 0x80000000) != 0 ? S : 0);
                list.Add(Case(v, $"StoreSpecial_{reg.ToUpperInvariant()}_{val:X}", asm,
                    new Dictionary<string, uint> { [reg] = val, ["i1"] = 0xDEADBEEF, ["st"] = PIA | C | O },
                    new Dictionary<string, uint> { ["i1"] = val, [reg] = val, ["st"] = st }));
            }
            return list;
        }

        /// <summary>
        /// 16.33 "CAD := &lt;operand/r/W&gt;" (privileged): operand -> CAD. The manual lists Z and S,
        /// but the B30 microcode never saves status on this path (LOACAD @001024-001025 ->
        /// LOADCAD1 @004610 -> LOAD_L @003227, no ST,SAVA), so ST is left unchanged.
        /// </summary>
        /// <summary>
        /// PS := has no manual section (its opcode 0xFF44 is RES19 in the opcode table). The B30 image
        /// runs RESW19 @001771 -> LOAD_PS @012247: PIA test -> ILLEG, then PS keeps its high 16 bits and
        /// takes the operand's low 16, and no status is saved.
        /// </summary>
        private List<ComprehensiveTestScenario> LoadPs(InstructionSpec v)
        {
            var list = new List<ComprehensiveTestScenario>
            {
                Case(v, "LoadPs_Low16", "ps:= I1",
                    new Dictionary<string, uint> { ["i1"] = 0xABCD5678, ["ps"] = 0x12340000, ["st"] = PIA | C | O },
                    new Dictionary<string, uint> { ["ps"] = 0x12345678, ["st"] = PIA | C | O }),
            };
            list.Add(TrapCase(Case(v, "LoadPs_NotPrivileged", "ps:= I1",
                new Dictionary<string, uint> { ["i1"] = 5, ["ps"] = 7, ["st"] = 0 }, new Dictionary<string, uint>()),
                TrapType.IllegalInstructionCode, 1UL << 33));
            return list;
        }

        private List<ComprehensiveTestScenario> LoadCad(InstructionSpec v)
        {
            var list = new List<ComprehensiveTestScenario>();
            foreach (uint val in new uint[] { 5, 0 })
            {
                list.Add(Case(v, $"LoadCad_{val}", "cad:= I1",
                    new Dictionary<string, uint> { ["i1"] = val, ["cad"] = 7, ["st"] = PIA | C | O },
                    new Dictionary<string, uint> { ["cad"] = val, ["st"] = PIA | C | O }));
            }
            return list;
        }

        /// <summary>
        /// 16.9 An:= / An=: - load or store the most significant 32 bits of double register n
        /// ("a float register is equivalent to the most significant part"), with no conversion;
        /// a register operand is a general integer register. Z, S from the value moved.
        /// </summary>
        private List<ComprehensiveTestScenario> FloatHalf(InstructionSpec v, int n, bool store)
        {
            var list = new List<ComprehensiveTestScenario>();
            int other = n == 2 ? 3 : 2;
            foreach (uint val in new uint[] { 0x40800000, 0, 0xC0800000 })
            {
                uint st = (val == 0 ? Z : 0) | ((val & 0x80000000) != 0 ? S : 0);
                if (store)
                {
                    list.Add(Case(v, $"StoreA{n}_{val:X}", $"a{n}=: I{other}",
                        new Dictionary<string, uint> { [$"a{n}"] = val, [$"e{n}"] = 0x13579BDF, [$"i{other}"] = 0xDEADBEEF, ["st"] = C | O },
                        new Dictionary<string, uint> { [$"i{other}"] = val, [$"a{n}"] = val, [$"e{n}"] = 0x13579BDF, ["st"] = st }));
                }
                else
                {
                    list.Add(Case(v, $"LoadA{n}_{val:X}", $"a{n}:= I{other}",
                        new Dictionary<string, uint> { [$"a{n}"] = 0x11111111, [$"e{n}"] = 0x13579BDF, [$"i{other}"] = val, ["st"] = C | O },
                        new Dictionary<string, uint> { [$"a{n}"] = val, [$"e{n}"] = 0x13579BDF, ["st"] = st }));
                }
            }
            return list;
        }

        // ------------------------------------------------------------- 16.25 RDUS, WDUS, 16.37 PHYLADR

        private const uint DusAddr = 0x2100;

        /// <summary>
        /// 16.25: "{source} -> Rn ... Register and constant operands are illegal and will cause an
        /// illegal operand specifier trap condition." Data status: Z and S from the source (the
        /// microcode, RDUSW @000751 -> RDUS_1 @004515, saves with ST,SAVA, so C and O are reset).
        /// </summary>
        private List<ComprehensiveTestScenario> Rdus(InstructionSpec v)
        {
            var list = new List<ComprehensiveTestScenario>();
            var types = new (string t, int bytes, uint mask, uint sign)[] { ("BY", 1, 0xFF, 0x80), ("H", 2, 0xFFFF, 0x8000), ("W", 4, 0xFFFFFFFF, 0x80000000) };
            foreach (var (t, bytes, mask, sign) in types)
            {
                foreach (uint val in new uint[] { 0x12345678 & mask, 0, 0x87654321 & mask })
                {
                    var sc = Case(v, $"Rdus_{t}_{val:X}", $"{t}2 RDUS 0x{DusAddr:X}",
                        new Dictionary<string, uint> { ["i2"] = 0xDEADBEEF, ["st"] = C | O },
                        new Dictionary<string, uint> { ["i2"] = val, ["st"] = (val == 0 ? Z : 0) | ((val & sign) != 0 ? S : 0) });
                    for (int k = 0; k < bytes; k++) sc.InitialMemory[DusAddr + (uint)k] = (val >> (8 * (bytes - 1 - k))) & 0xFF;
                    list.Add(sc);
                }
            }
            list.Add(TrapCase(Case(v, "Rdus_W_RegisterOperand", "W2 RDUS I3",
                new Dictionary<string, uint> { ["i2"] = 1, ["i3"] = 5 }, new Dictionary<string, uint>()),
                TrapType.IllegalOperandSpecifier, 1UL << 34));
            return list;
        }

        /// <summary>
        /// WDUS has no section in ND-05.009.4; the B30 microcode (WDUSBY @001651, WDUSH @001661,
        /// WDUSW @001671 -> WDUS_1 @004476) stores Rn at the operand, bypassing the cache, and saves
        /// the status with ST,SAVA on the stored value: Z and S from it, C and O reset.
        /// </summary>
        private List<ComprehensiveTestScenario> Wdus(InstructionSpec v)
        {
            var list = new List<ComprehensiveTestScenario>();
            var types = new (string t, int bytes, uint mask, uint sign)[] { ("BY", 1, 0xFF, 0x80), ("H", 2, 0xFFFF, 0x8000), ("W", 4, 0xFFFFFFFF, 0x80000000) };
            foreach (var (t, bytes, mask, sign) in types)
            {
                foreach (uint reg in new uint[] { 0x12345678, 0xFFFF0000, 0x87654321 })
                {
                    uint val = reg & mask;
                    var sc = Case(v, $"Wdus_{t}_{reg:X}", $"{t}2 WDUS 0x{DusAddr:X}",
                        new Dictionary<string, uint> { ["i2"] = reg, ["st"] = C | O },
                        new Dictionary<string, uint> { ["i2"] = reg, ["st"] = (val == 0 ? Z : 0) | ((val & sign) != 0 ? S : 0) });
                    for (int k = 0; k < 4; k++) sc.InitialMemory[DusAddr + (uint)k] = 0xEE;
                    for (int k = 0; k < 4; k++) sc.ExpectedMemory[DusAddr + (uint)k] = k < bytes ? (val >> (8 * (bytes - 1 - k))) & 0xFF : 0xEE;
                    list.Add(sc);
                }
            }
            return list;
        }

        /// <summary>
        /// 16.37: "The specified index register is loaded with the logical address of operand
        /// translated to physical ND-500/ND-5000 address." The corpus runs without address
        /// translation, so the physical address is the logical one. The manual names no status
        /// bits; the microcode (PHYLADR @001026 -> @004573) saves with ST,SAVA on the result: Z and S
        /// from it, C and O reset. A register operand goes to ILL_OP_SPEC (IOS).
        /// </summary>
        private List<ComprehensiveTestScenario> Phyladr(InstructionSpec v)
        {
            var list = new List<ComprehensiveTestScenario>();
            foreach (uint addr in new uint[] { 0x2100, 0x3456 })
            {
                list.Add(Case(v, $"Phyladr_{addr:X}", $"W2 PHYLADR 0x{addr:X}",
                    new Dictionary<string, uint> { ["i2"] = 0xDEADBEEF, ["st"] = PIA | C | O },
                    new Dictionary<string, uint> { ["i2"] = addr, ["st"] = PIA }));
            }
            list.Add(TrapCase(Case(v, "Phyladr_RegisterOperand", "W2 PHYLADR I3",
                new Dictionary<string, uint> { ["i2"] = 1, ["i3"] = 5, ["st"] = PIA }, new Dictionary<string, uint>()),
                TrapType.IllegalOperandSpecifier, 1UL << 34));
            return list;
        }

        // ------------------------------------------------------------- 16.17-16.21 RWIP ZWIP RPGU ZPGU

        /// <summary>
        /// 16.17 / 16.20: "A bit or 16 bit group is read from the Written In Page [Page Used] table
        /// into the specified register. The operand specifies the physical memory page number (BIn)
        /// or physical page number/16 (Hn)." Privileged. Data status: "bit or bit group = 0 -> Z";
        /// S, C and O are not named, so they are reset. The order of the 16 pages inside a group is
        /// set by the hardware port the microcode reads (RPGUH_1 @012361 -> DAC,DPA) and is not in
        /// the manual, so the group cases use only all-set and all-clear groups.
        /// </summary>
        private List<ComprehensiveTestScenario> ReadPageBits(InstructionSpec v, string name, bool wip)
        {
            var list = new List<ComprehensiveTestScenario>();
            foreach ((uint page, uint bit) in new[] { (20u, 1u), (21u, 0u) })
            {
                var sc = Case(v, $"{name}_Bit_Page{page}", $"BI1 {name} I2",
                    new Dictionary<string, uint> { ["i1"] = 0xDEADBEEF, ["i2"] = page, ["st"] = PIA | C | S | O },
                    new Dictionary<string, uint> { ["i1"] = bit, ["st"] = PIA | (bit == 0 ? Z : 0) });
                SetPageBits(sc, wip, new Dictionary<uint, uint> { [20] = 1, [21] = 0, [22] = 1 }, null);
                list.Add(sc);
            }
            foreach ((uint group, uint expect) in new[] { (3u, 0xFFFFu), (4u, 0u) })
            {
                var sc = Case(v, $"{name}_Group{group}", $"H1 {name} I2",
                    new Dictionary<string, uint> { ["i1"] = 0xDEADBEEF, ["i2"] = group, ["st"] = PIA | C | S | O },
                    new Dictionary<string, uint> { ["i1"] = expect, ["st"] = PIA | (expect == 0 ? Z : 0) });
                var bits = new Dictionary<uint, uint>();
                for (uint p = 48; p < 64; p++) bits[p] = 1;
                SetPageBits(sc, wip, bits, null);
                list.Add(sc);
            }
            list.Add(TrapCase(Case(v, $"{name}_NotPrivileged", $"BI1 {name} I2",
                new Dictionary<string, uint> { ["i2"] = 20, ["st"] = 0 }, new Dictionary<string, uint>()),
                TrapType.IllegalInstructionCode, 1UL << 33));
            return list;
        }

        /// <summary>
        /// 16.18 / 16.21: "0 -> specified WIP [PGU] bit ... will clear both tables." Privileged;
        /// data status unaffected.
        /// </summary>
        private List<ComprehensiveTestScenario> ClearPageBit(InstructionSpec v, string name, bool wip)
        {
            var list = new List<ComprehensiveTestScenario>();
            var sc = Case(v, $"{name}_Page20", $"BI {name} I2",
                new Dictionary<string, uint> { ["i2"] = 20, ["st"] = PIA | Z | C | S | O },
                new Dictionary<string, uint> { ["i2"] = 20, ["st"] = PIA | Z | C | S | O });
            SetPageBits(sc, wip, new Dictionary<uint, uint> { [19] = 1, [20] = 1, [21] = 1 },
                new Dictionary<uint, uint> { [19] = 1, [20] = 0, [21] = 1 });
            list.Add(sc);
            list.Add(TrapCase(Case(v, $"{name}_NotPrivileged", $"BI {name} I2",
                new Dictionary<string, uint> { ["i2"] = 20, ["st"] = 0 }, new Dictionary<string, uint>()),
                TrapType.IllegalInstructionCode, 1UL << 33));
            return list;
        }

        /// <summary>Initial bits (the table is cleared first) and the bits to check afterwards.</summary>
        private static void SetPageBits(ComprehensiveTestScenario sc, bool wip, Dictionary<uint, uint> initial, Dictionary<uint, uint> expected)
        {
            expected ??= initial;
            if (wip) { sc.InitialWip = initial; sc.ExpectedWip = new Dictionary<uint, uint>(expected); }
            else { sc.InitialPgu = initial; sc.ExpectedPgu = new Dictionary<uint, uint>(expected); }
        }

        // ------------------------------------------------------------- 16.27.1-2 SREGBL, LREGBL

        /// <summary>
        /// 16.27: "The registers specified in the mask are stored in [loaded from] logical memory
        /// locations addressed by {address} plus register number*4." The mask table is numbered in
        /// octal; with the B30 store loop (STORERG_1 @011630, which advances the address by each
        /// store word's mini-argument) the words are: bits 0-15 P L B R I1-I4 A1-A4 E1-E4 at words
        /// 0-15, bit 16 STS at 16-17, bits 17-23 PS TOS LL HL THA CED CAD at 18-24. These cases use
        /// L..E4 (bits 1-15) and TOS LL HL (bits 18-20, words 19-21); P, STS, PS, CED, CAD and MIC
        /// depend on state the corpus does not model. Data status unaffected.
        /// </summary>
        /// <remarks>
        /// SCNTXT and LCNTXT (16.27.3-4) are the privileged, physical-address forms with the same
        /// layout; the corpus runs without translation, so physical and logical are the same. A
        /// nonzero address is the block itself (B30 STORECT_11 @011217, LOADCT_13 @010777); LCNTXT's
        /// process number is -1 ("current process number is maintained") and, once, 2.
        /// </remarks>
        private List<ComprehensiveTestScenario> RegisterBlock(InstructionSpec v, bool store, bool context = false)
        {
            var list = new List<ComprehensiveTestScenario>();
            const uint Block = 0x2400;
            string[] names = { "p", "l", "b", "r", "i1", "i2", "i3", "i4", "a1", "a2", "a3", "a4", "e1", "e2", "e3", "e4" };
            string name = context ? (store ? "SCNTXT" : "LCNTXT") : (store ? "SREGBL" : "LREGBL");
            var cases = new List<(string tag, uint mask, uint proc)> { ("LtoE4", 0x0000FFFEu, 0xFFFFFFFFu), ("TosLlHl", 0x001C0000u, 0xFFFFFFFFu), ("Sparse", 0x00148A52u, 0xFFFFFFFFu) };
            // LCNTXT with a process number: a nonzero address is still the block itself.
            if (context && !store) cases.Add(("ProcessTwo", 0x0000FFFEu, 2u));
            foreach ((string tag, uint mask, uint proc) in cases)
            {
                // word -> register name, for the bits this mask selects (mask/address live in I1, I2 when not selected)
                var words = new Dictionary<int, string>();
                for (int bit = 1; bit <= 15; bit++) if ((mask >> bit & 1) != 0) words[bit] = names[bit];
                if ((mask >> 18 & 1) != 0) words[19] = "tos";
                if ((mask >> 19 & 1) != 0) words[20] = "ll";
                if ((mask >> 20 & 1) != 0) words[21] = "hl";
                // The mask and the address are memory words, so every register stays free.
                const uint Ops = 0x2300;
                uint st0 = C | O | (context ? PIA : 0);
                var initial = new Dictionary<string, uint> { ["st"] = st0 };
                var expected = new Dictionary<string, uint> { ["st"] = st0 };
                string ops = $"0x{Ops:X},0x{Ops + 4:X}" + (context && !store ? $",0x{Ops + 8:X}" : "");
                var sc = Case(v, $"{name}_{tag}", $"{name} {ops}", initial, expected);
                if (context && !store)
                    for (int b = 0; b < 4; b++) sc.InitialMemory[Ops + 8 + (uint)b] = (proc >> (24 - 8 * b)) & 0xFF;   // process number
                for (int b = 0; b < 4; b++)
                {
                    sc.InitialMemory[Ops + (uint)b] = (mask >> (24 - 8 * b)) & 0xFF;
                    sc.InitialMemory[Ops + 4 + (uint)b] = (Block >> (24 - 8 * b)) & 0xFF;
                }
                for (uint k = 0; k < 25 * 4; k++) sc.InitialMemory[Block + k] = 0xEE;
                foreach (var kv in words)
                {
                    uint val = 0x11000000u * (uint)(kv.Key % 15 + 1) + 0x00010203u * (uint)kv.Key;
                    uint at = Block + (uint)kv.Key * 4;
                    if (store)
                    {
                        sc.InitialRegisters[kv.Value] = val;
                        sc.ExpectedRegisters[kv.Value] = val;
                        for (int b = 0; b < 4; b++) sc.ExpectedMemory[at + (uint)b] = (val >> (24 - 8 * b)) & 0xFF;
                    }
                    else
                    {
                        sc.InitialRegisters[kv.Value] = 0xDEADBEEF;
                        sc.ExpectedRegisters[kv.Value] = val;
                        for (int b = 0; b < 4; b++) sc.InitialMemory[at + (uint)b] = (val >> (24 - 8 * b)) & 0xFF;
                    }
                }
                if (store)
                {
                    // Words the mask does not select stay untouched.
                    for (int w = 0; w < 25; w++)
                        if (!words.ContainsKey(w))
                            for (int b = 0; b < 4; b++) sc.ExpectedMemory[Block + (uint)w * 4 + (uint)b] = 0xEE;
                }
                // HL alone guards everything below it (LL is 0): the reads of the operands and the block, and the writes of the block, then set the
                // address trap conditions for data, bits 22 and 23, which are not enabled. The block of SCNTXT has a physical address, and LL and HL guard
                // logical ones: no bit 23. Not proved on the ND-5000, whose comparator has not been read on a drawing.
                if ((mask >> 19 & 3) == 2)
                {
                    sc.ExpectedRegisters["st"] = st0 | ATR | (store && !context ? ATW : 0);
                    sc.ExpectedFlags = sc.ExpectedRegisters["st"];
                }
                list.Add(sc);
            }
            return list;
        }

        // ------------------------------------------------------------- 16.35 SVERS, 16.36 SCPUNO

        /// <summary>
        /// 16.35 "&lt;microprog.vers&gt; -&gt; &lt;destination&gt;", 16.36 the CPU number. The B30 image
        /// answers constants: VERSION @000001 loads 0x00002E9A, SAMSON_CPU @000025 loads 0, and
        /// SAVE_RES @012011 stores with ST,SAVA (Z and S from the value, C and O reset).
        /// </summary>
        private List<ComprehensiveTestScenario> StoreConstant(InstructionSpec v, string name, uint value)
        {
            var sc = Case(v, $"{name}_Store", $"{name} 0x2100",
                new Dictionary<string, uint> { ["st"] = C | O },
                new Dictionary<string, uint> { ["st"] = value == 0 ? Z : 0 });
            for (int b = 0; b < 4; b++)
            {
                sc.InitialMemory[0x2100 + (uint)b] = 0xEE;
                sc.ExpectedMemory[0x2100 + (uint)b] = (value >> (24 - 8 * b)) & 0xFF;
            }
            return new List<ComprehensiveTestScenario> { sc };
        }

        // ------------------------------------------------------------- 16.31 RPHS, 16.32 WPHS

        /// <summary>
        /// 16.31/16.32: bytes move between address I3 on physical segment I4 and address I2 in the
        /// domain, "continued until the number of bytes left is equal to 0 (I1 = 0) or a page boundary
        /// is reached on the physical segment", I1 counting down and I2, I3 advancing. Privileged. The
        /// corpus runs without translation, so the segment address is the physical address and the
        /// segment number is not used; the page is 2K bytes. Status: the microcode saves it with
        /// ST,SAVA on I1 (RPHS_1 @010676, WPHS_1 @010603): Z when no bytes are left, S from I1, C and
        /// O reset.
        /// </summary>
        private List<ComprehensiveTestScenario> PhysicalSegmentCopy(InstructionSpec v, bool read)
        {
            var list = new List<ComprehensiveTestScenario>();
            string name = read ? "RPHS" : "WPHS";
            const uint DomainOp = 0x2300, Dom = 0x2200;
            foreach ((string tag, uint seg, uint count, uint moved) in new[] { ("Complete", 0x2100u, 5u, 5u), ("PageBoundary", 0x27FEu, 5u, 2u) })
            {
                uint left = count - moved;
                var sc = Case(v, $"{name}_{tag}", $"{name} 0x{DomainOp:X}",
                    new Dictionary<string, uint> { ["i1"] = count, ["i2"] = Dom, ["i3"] = seg, ["i4"] = 3, ["ced"] = 0, ["st"] = PIA | C | O },
                    new Dictionary<string, uint> { ["i1"] = left, ["i2"] = Dom + moved, ["i3"] = seg + moved, ["i4"] = 3, ["st"] = PIA | (left == 0 ? Z : 0) });
                for (int b = 0; b < 4; b++) sc.InitialMemory[DomainOp + (uint)b] = 0;   // domain 0 = CED
                uint src = read ? seg : Dom, dst = read ? Dom : seg;
                for (uint k = 0; k < count + 1; k++)
                {
                    sc.InitialMemory[src + k] = 0x41 + k;
                    sc.InitialMemory[dst + k] = 0xEE;
                    sc.ExpectedMemory[dst + k] = k < moved ? 0x41 + k : 0xEE;
                }
                list.Add(sc);
            }
            list.Add(TrapCase(Case(v, $"{name}_NotPrivileged", $"{name} 0x{DomainOp:X}",
                new Dictionary<string, uint> { ["i1"] = 1, ["i2"] = Dom, ["i3"] = 0x2100, ["st"] = 0 }, new Dictionary<string, uint>()),
                TrapType.IllegalInstructionCode, 1UL << 33));
            return list;
        }

        // ------------------------------------------------------------- chapter 6, 13.10 ENTT: trap delivery

        /// <summary>
        /// An enabled trap is delivered: the trapping instruction runs, then the handler's ENTT.
        /// 6.3: a bit set in OTE means this domain's handler is called. 6.4: THA points at the
        /// start address vector, "the Nth element ... the routine to handle the Nth trap
        /// condition", and the local data field follows its 64 words. 13.10 figure 41: B = THA +
        /// 400B, B.PREVB = 0, B.RETA = 0 (also loaded into L: the arrow of the figure starts there, and
        /// both microprograms clear L with the word that writes the 0, ND-500 011703B and ND-5000 014053B),
        /// B.SP = B + the first ENTT operand,
        /// B.20B = N = 62B, arg1 = trapping P, then the register block in table 5 order (P L B R
        /// I1-I4 A1-A4 E1-E4 ...); TOS = B + the second operand. 6.4: the saved P equals trapping P
        /// for a trap handled before or during the instruction and points at the next instruction
        /// for one handled after it (table 10 gives the class of each trap). 6.1 and 6.4: the
        /// status bit that caused the trap is reset before the handler is entered. 4.2.5.3: OTE is
        /// cleared by hardware at the ENTT. The cases pin only those words; AUX, the status words,
        /// the microprogram words and the trap enable words of the block are left open.
        /// The second half are the controls: every OTE bit but the one that matters is set, and
        /// the instruction behaves as it does with no trap enabled.
        /// </summary>
        private List<ComprehensiveTestScenario> TrapDelivery(InstructionSpec v)
        {
            var list = new List<ComprehensiveTestScenario>();
            const uint Tha = 0x3000, Handler = 0x1800, Frame = Tha + 0x100, MainDemand = 0x20, TotalDemand = 0x40;
            const uint Fill = 0x11111111;
            byte[] entt = RetroCore.CPU.ND500.Assembler.ND500Assembler.AssembleSingleStatement($"entt ${MainDemand},${TotalDemand}").Bytes;
            // tag, trap bit, handled after the instruction, assembly, registers before, registers and flags after the instruction alone
            var cases = new List<(string tag, int bit, bool after, string asm, Dictionary<string, uint> init, Dictionary<string, uint> done)>
            {
                ("O", 9, true, "w1 + $1", new Dictionary<string, uint> { ["i1"] = 0x7FFFFFFF }, new Dictionary<string, uint> { ["i1"] = 0x80000000, ["st"] = S | O }),
                ("IVO", 11, true, "F ACOS A1", new Dictionary<string, uint> { ["a1"] = 1077936129 }, new Dictionary<string, uint> { ["a1"] = 0, ["st"] = Z | (1u << 11) }),
                ("DZ", 12, true, "by1 / $0", new Dictionary<string, uint> { ["i1"] = 100 }, new Dictionary<string, uint> { ["i1"] = 0x7F, ["st"] = 1u << 12 }),   // 6.5.1: the largest value with the dividend's sign
                ("FU", 13, true, "F1 - A2", new Dictionary<string, uint> { ["a1"] = 2154119969, ["a2"] = 2154119968 }, new Dictionary<string, uint> { ["a1"] = 0x80000000, ["st"] = S | (1u << 13) }),   // Z is off after an underflow (N500-VERIFY, module FLOAT-ARIT)
                ("FO", 14, true, "F1 - A2", new Dictionary<string, uint> { ["a1"] = 2145600871, ["a2"] = 4293084519 }, new Dictionary<string, uint> { ["a1"] = 0x7FFFFFFF, ["st"] = 1u << 14 }),
                ("IX", 26, true, "W1 LIND I2,I3,I4", new Dictionary<string, uint> { ["i1"] = 0xDEADBEEF, ["i2"] = 11, ["i3"] = 0xFFFFFFF6, ["i4"] = 10 }, new Dictionary<string, uint> { ["i1"] = 11, ["i2"] = 11, ["i3"] = 0xFFFFFFF6, ["i4"] = 10, ["st"] = K | (1u << 26) }),   // LIND: index -> Rn, 1 -> K
                ("IIC", 33, false, "cpgu", new Dictionary<string, uint>(), new Dictionary<string, uint>()),
            };
            string[] block = { "l", "b", "r", "i1", "i2", "i3", "i4", "a1", "a2", "a3", "a4", "e1", "e2", "e3", "e4" };
            foreach (var c in cases)
            {
                uint ote1 = c.bit < 32 ? 1u << c.bit : 0, ote2 = c.bit >= 32 ? 1u << (c.bit - 32) : 0;
                var initial = new Dictionary<string, uint> { ["st"] = 0, ["tha"] = Tha, ["ote1"] = ote1, ["ote2"] = ote2,
                    ["l"] = 0x00001234, ["b"] = 0x00005000, ["r"] = 0x00006000, ["tos"] = 0x00007000 };
                foreach (string reg in block) if (!initial.ContainsKey(reg)) initial[reg] = Fill * (uint)(Array.IndexOf(block, reg) % 14 + 1);
                foreach (var kv in c.init) initial[kv.Key] = kv.Value;
                var sc = Case(v, $"TrapDelivery_{c.tag}", c.asm, initial, new Dictionary<string, uint>());
                uint size = sc.ExpectedRegisters["pc"] - DefaultPC;
                sc.MaxInstructions = 2;
                sc.Description = $"Trap {c.bit} enabled in OTE: handler at THA vector word {c.bit}, then its ENTT";
                for (int b = 0; b < 4; b++) sc.InitialMemory[Tha + (uint)c.bit * 4 + (uint)b] = (Handler >> (24 - 8 * b)) & 0xFF;
                for (int k = 0; k < entt.Length; k++) sc.InitialMemory[Handler + (uint)k] = entt[k];   // no translation: one memory
                // after the trapping instruction and the ENTT
                var saved = new Dictionary<string, uint>(initial);
                foreach (var kv in c.done) if (kv.Key != "st") saved[kv.Key] = kv.Value;
                uint flags = c.done.TryGetValue("st", out uint st) ? st : 0;
                if (c.bit < 32) flags &= ~(1u << c.bit);
                sc.ExpectedRegisters.Clear();
                sc.ExpectedRegisters["pc"] = Handler + (uint)entt.Length;
                sc.ExpectedRegisters["b"] = Frame;
                sc.ExpectedRegisters["l"] = 0;
                sc.ExpectedRegisters["tos"] = Frame + TotalDemand;
                sc.ExpectedRegisters["ote1"] = 0;
                sc.ExpectedRegisters["ote2"] = 0;
                sc.ExpectedRegisters["st"] = flags;
                sc.ExpectedFlags = flags;
                foreach (string reg in block) if (reg != "l" && reg != "b") sc.ExpectedRegisters[reg] = saved[reg];
                void Word(uint offset, uint value) { for (int b = 0; b < 4; b++) sc.ExpectedMemory[Frame + offset + (uint)b] = (value >> (24 - 8 * b)) & 0xFF; }
                Word(0, 0); Word(4, 0); Word(8, Frame + MainDemand); Word(16, 50);
                Word(20, DefaultPC);
                Word(24, c.after ? DefaultPC + size : DefaultPC);
                for (int k = 0; k < block.Length; k++) Word(28 + 4 * (uint)k, saved[block[k]]);
                list.Add(sc);

                // No control for a non-ignorable trap (it has no "not enabled" outcome inside one
                // domain) nor for a case whose plain outcome is not pinned above.
                if (c.bit >= 30 || !c.done.ContainsKey("st")) continue;
                const uint Ignorable = 0x3FD1FA00;   // bits 9, 11-16, 20 and 22-29: with 17-19 or 21 enabled this instruction can trap by itself (single instruction, fetch in the guarded area)
                var ctlInit = new Dictionary<string, uint>(initial) { ["ote1"] = Ignorable & ~(1u << c.bit) };
                var ctlDone = new Dictionary<string, uint>(c.done) { ["ote1"] = Ignorable & ~(1u << c.bit), ["ote2"] = 0 };
                var ctl = Case(v, $"TrapDelivery_{c.tag}_OtherBitsEnabled", c.asm, ctlInit, ctlDone);
                ctl.Description = $"Every ignorable OTE bit but {c.bit} is set, except the trace conditions: no handler is entered";
                for (int b = 0; b < 4; b++) ctl.InitialMemory[Tha + (uint)c.bit * 4 + (uint)b] = (Handler >> (24 - 8 * b)) & 0xFF;
                for (int k = 0; k < entt.Length; k++) ctl.InitialMemory[Handler + (uint)k] = entt[k];
                ctl.ExpectedTrapBits = 0;
                list.Add(ctl);
            }
            return list;
        }

        private static ComprehensiveTestScenario TrapCase(ComprehensiveTestScenario sc, TrapType trap, ulong bits)
        {
            sc.ExpectedTrap = trap;
            sc.ExpectedTrapBits = bits;
            sc.ValidateNoTrap = false;
            sc.ExpectedRegisters.Clear();
            return sc;
        }

        // ------------------------------------------------------------- scenario assembly

        private ComprehensiveTestScenario Case(InstructionSpec v, string name, string assembly,
            Dictionary<string, uint> initial, Dictionary<string, uint> expected)
        {
            var assembled = RetroCore.CPU.ND500.Assembler.ND500Assembler.AssembleSingleStatement(assembly);
            uint size = assembled.Success && assembled.Bytes != null ? (uint)assembled.Bytes.Length : 0;
            // The data type is the assembly prefix (BI BY H W F D, then the register number).
            string dataType = assembly.Split(' ')[0].TrimEnd('1', '2', '3', '4').ToUpperInvariant();
            var s = new ComprehensiveTestScenario
            {
                Name = name,
                Category = v.Mnemonic,
                Assembly = assembly,
                DataType = dataType,
                Mnemonic = v.Mnemonic,
                InstructionClass = v.Class,
                VariantNumber = v.VariantNumber,
                Opcode = v.Opcode,
                ExpectedFlags = expected.TryGetValue("st", out uint st) ? st : 0,
                ExpectedTrap = TrapType.None,
                ValidateNoTrap = true,
            };
            s.InitialRegisters["pc"] = DefaultPC;
            foreach (var kv in initial) s.InitialRegisters[kv.Key] = kv.Value;
            s.ExpectedRegisters["pc"] = DefaultPC + size;
            foreach (var kv in expected) s.ExpectedRegisters[kv.Key] = kv.Value;
            s.Tags.Add("manual-coverage");
            s.GenerateId();
            return s;
        }
    }
}
