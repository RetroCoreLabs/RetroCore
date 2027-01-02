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
    /// Floating point add, subtract, multiply, divide and multiply-and-add on operands chosen to
    /// separate the manual's rounding from host arithmetic, plus floating overflow, floating
    /// underflow and zero-exponent operands.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Expectations come from <see cref="ND500ExactFloat"/> (ND-05.009.4 7.2.5-7.2.7 and 6.5.1).
    /// The older arithmetic generators used few, simple operands, so a CPU doing host IEEE
    /// arithmetic passed them: IEEE single rounds at 24 bits before the ND-500's 23, and IEEE
    /// double keeps 53 bits against the ND-500's 55.
    /// </para>
    /// <para>
    /// MULAD is two operations, each rounded: the B30 microcode starts AAP2,MUL and then
    /// AAP2,ADD on the product, accumulating the status (MULADF @002633, MULADF_01 @027220).
    /// </para>
    /// <para>
    /// FO, FU and DZ are ignorable conditions; the runner sees them as newly set status bits, so
    /// the stored result is expected as well: the largest value or a signed zero (6.5.1).
    /// </para>
    /// <para>
    /// COMP and COMP2 on F and D are the listing's float compare routines (COMPF, COMPD, COMP2F,
    /// COMP2D): an AAP subtract whose status is saved with ST,SAVF and then has FU and FO
    /// cleared (mask 0x6000).
    /// </para>
    /// </remarks>
    public class FloatExactGenerator : VariantDrivenGenerator
    {
        private readonly string _instructionClass;

        public FloatExactGenerator(string instructionClass)
        {
            _instructionClass = instructionClass;
        }

        public override string InstructionClass => _instructionClass;

        private static readonly HashSet<string> Mnemonics = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "+", "-", "*", "/", "add2", "sub2", "mul2", "div2", "add3", "sub3", "mul3", "div3", "mulad", "comp", "comp2",
        };

        private const uint Z = 0x20, C = 0x40, S = 0x80, O = 0x200, DZ = 1u << 12, FU = 1u << 13, FO = 1u << 14;

        public override List<ComprehensiveTestScenario> GenerateForMnemonic(string mnemonic, List<InstructionSpec> variants)
        {
            if (variants.Count == 0 || !Mnemonics.Contains(mnemonic))
                return new List<ComprehensiveTestScenario>();
            return GenerateForVariant(variants[0], "F");
        }

        protected override List<ComprehensiveTestScenario> GenerateForVariant(InstructionSpec v, string dataType)
        {
            var list = new List<ComprehensiveTestScenario>();
            string m = v.Mnemonic.ToLowerInvariant();
            foreach (bool dbl in new[] { false, true })
            {
                int i = 0;
                foreach (var (a, b, c) in Operands(dbl, m))
                    list.Add(Build(v, m, dbl, a, b, c, i++));
            }
            return list;
        }

        // ------------------------------------------------------------- operands

        private static ulong Bits(bool dbl, bool negative, int exponent, ulong mantissa)
        {
            int mb = dbl ? 54 : 22;
            return ((negative ? 1ul : 0ul) << (mb + 9)) | ((ulong)exponent << mb) | (mantissa & ((1ul << mb) - 1));
        }

        /// <summary>
        /// Operand triples (c is the MULAD addend, unused elsewhere). A fixed seed keeps the
        /// corpus stable between exports.
        /// </summary>
        private static IEnumerable<(ulong, ulong, ulong)> Operands(bool dbl, string m)
        {
            int mb = dbl ? 54 : 22;
            ulong one = Bits(dbl, false, 257, 0);
            ulong lsb = 1;
            // Ties and near-ties at the last kept bit: G=1 St=0 with L=0 and L=1.
            yield return (one, Bits(dbl, false, 257 - mb - 1, 0), one);
            yield return (Bits(dbl, false, 257, lsb), Bits(dbl, false, 257 - mb - 1, 0), one);
            yield return (one, Bits(dbl, false, 257 - mb - 1, lsb), one);
            // Doubles equal but for the last bit: a host double cannot tell them apart.
            yield return (Bits(dbl, false, 257, 0x2AAAAAAAAAAAAAul), Bits(dbl, false, 257, 0x2AAAAAAAAAAAABul), one);
            yield return (Bits(dbl, true, 257, 0x2AAAAAAAAAAAABul), Bits(dbl, true, 257, 0x2AAAAAAAAAAAAAul), one);
            // Cancellation: nearly equal values of opposite sign.
            yield return (Bits(dbl, false, 257, 0x2AAAAAAAAAAAAAul), Bits(dbl, true, 257, 0x2AAAAAAAAAAAA9ul), one);
            // One third, one tenth and friends: inexact in every operation.
            ulong third = Bits(dbl, false, 255, dbl ? 0x15555555555555ul : 0x155555ul);
            ulong tenth = Bits(dbl, false, 253, dbl ? 0x26666666666666ul : 0x266666ul);
            yield return (third, tenth, third);
            yield return (tenth, third, Bits(dbl, true, 250, 0x123456789ABCDul));
            var rng = new Random(dbl ? 500 : 5000);
            for (int k = 0; k < 20; k++)
            {
                ulong Rand(int spread)
                {
                    ulong mant = ((ulong)(uint)rng.Next() << 32) | (uint)rng.Next();
                    return Bits(dbl, rng.Next(2) == 1, 256 + rng.Next(-spread, spread + 1), mant);
                }
                yield return (Rand(k < 10 ? 3 : 40), Rand(k < 10 ? 3 : 40), Rand(k < 10 ? 3 : 40));
            }
            // Floating overflow and underflow at the 9-bit exponent limits.
            ulong huge = Bits(dbl, false, 511, 0x1234567ul);
            ulong tiny = Bits(dbl, true, 1, 0x7654321ul);
            if (m.StartsWith("+") || m.StartsWith("add") || m == "-" || m.StartsWith("sub") || m.StartsWith("comp"))
            {
                yield return (huge, m.StartsWith("-") || m.StartsWith("sub") || m.StartsWith("comp") ? huge ^ Bits(dbl, true, 0, 0) : huge, one);
                yield return (tiny, Bits(dbl, false, 1, 0x7654320ul) ^ (m.StartsWith("-") || m.StartsWith("sub") || m.StartsWith("comp") ? Bits(dbl, true, 0, 0) : 0), one);
            }
            else if (m.StartsWith("*") || m.StartsWith("mul"))
            {
                yield return (huge, Bits(dbl, true, 300, 0), one);
                yield return (tiny, Bits(dbl, false, 200, 0), Bits(dbl, false, 0, 0));
            }
            else
            {
                yield return (huge, Bits(dbl, false, 200, 0), one);
                yield return (tiny, Bits(dbl, true, 300, 0), one);
                // A zero exponent is zero "with no respect to the sign nor the mantissa"
                // (7.2.5): a divisor like this is a divide by zero.
                yield return (third, Bits(dbl, true, 0, 0x155555ul), one);
            }
            // A zero-exponent operand with a nonzero mantissa counts as zero.
            yield return (Bits(dbl, false, 0, 0x3FFFFFul), third, Bits(dbl, false, 0, 0x1ul));
        }

        // ------------------------------------------------------------- scenario

        private ComprehensiveTestScenario Build(InstructionSpec v, string m, bool dbl, ulong a, ulong b, ulong c, int index)
        {
            string t = dbl ? "D" : "F";
            char op = m[0] switch { '+' => '+', '-' => '-', '*' => '*', '/' => '/', _ => ' ' };
            if (m.StartsWith("comp")) op = '-';
            if (op == ' ')
                op = m.StartsWith("add") ? '+' : m.StartsWith("sub") ? '-' : m.StartsWith("div") ? '/' : '*';

            string assembly;
            string dest;
            if (m.Length == 1) { assembly = $"{t}1 {m} A2"; dest = "1"; }
            else if (m == "comp") { assembly = $"{t}1 COMP A2"; dest = ""; }
            else if (m == "comp2") { assembly = $"{t} COMP2 A1,A2"; dest = ""; }
            else if (m == "mulad") { assembly = $"{t}1 MULAD A2,A3"; dest = "1"; }
            else if (m.EndsWith("2") && !m.StartsWith("comp")) { assembly = $"{t} {m.ToUpperInvariant()} A1,A2"; dest = "1"; }
            else { assembly = $"{t} {m.ToUpperInvariant()} A1,A2,A3"; dest = "3"; }

            uint exc = 0;
            bool dz = false;
            bool sumDecidesZero = false;
            ulong r;
            if (m == "mulad")
            {
                ulong p = ND500ExactFloat.Op('*', a, b, dbl, out uint e1);
                // These are cases of the ND-500: its adder counts the bits of a number with exponent 0 (ND500ExactFloat.AdderOfTheNd500; module FLOAT-CONR).
                r = ND500ExactFloat.AdderOfTheNd500('+', p, c, dbl, out uint e2);
                exc = e1 | e2;
                // A product that is too small sets FU, but Z is from the sum: on the ND-500 002133B and 002153B save the status of the sum and 005222B adds FU.
                sumDecidesZero = (e2 & ND500ExactFloat.ExcFu) == 0;
            }
            else if (op == '/' && ((b >> (dbl ? 54 : 22)) & 0x1FF) == 0)
            {
                // ND-05.009.4 6.5.1, DZ: "A division with zero will leave the largest possible
                // value in the destination with the sign of the dividend, unless the dividend is
                // also zero. Zero divided by zero gives a result of zero." An operand with
                // exponent field 0 is zero (7.2.5).
                dz = true;
                bool dividendZero = ((a >> (dbl ? 54 : 22)) & 0x1FF) == 0;
                bool dividendNegative = ((a >> (dbl ? 63 : 31)) & 1) != 0;
                r = dividendZero ? 0 : ND500ExactFloat.Largest(dividendNegative, dbl);
            }
            else
            {
                // '-' is the compare too. The adder of the ND-500 counts the bits of a number with exponent 0.
                r = op is '+' or '-' ? ND500ExactFloat.AdderOfTheNd500(op, a, b, dbl, out exc) : ND500ExactFloat.Op(op, a, b, dbl, out exc);
            }

            // A divide-by-zero case starts with C and O clear: ND-05.009.4 does not say what a
            // floating divide by zero does to C and O (6.5.1 and the DIV pages name only the
            // stored value and DZ), so the case does not test them: its stUnchecked mask leaves C
            // and O out of the compare in both runners. Every other case starts with
            // C and O set, so that a CPU which leaves them alone is seen.
            var initial = new Dictionary<string, uint> { ["st"] = dz ? 0u : C | O };
            var expected = new Dictionary<string, uint>();
            Put(initial, "1", a, dbl);
            Put(initial, "2", b, dbl);
            if (m == "mulad" || dest == "3") Put(initial, "3", m == "mulad" ? c : 0x5A5A5A5Aul, dbl);

            var s = new ComprehensiveTestScenario
            {
                Name = $"FloatExact_{m switch { "+" => "Add", "-" => "Sub", "*" => "Mul", "/" => "Div", _ => m.ToUpperInvariant() }}_{t}_{index}",
                Category = v.Mnemonic,
                Assembly = assembly,
                DataType = t,
                Mnemonic = v.Mnemonic,
                InstructionClass = v.Class,
                VariantNumber = v.VariantNumber,
                Opcode = v.Opcode,
                ExpectedTrap = TrapType.None,
                ValidateNoTrap = true,
            };
            var assembled = RetroCore.CPU.ND500.Assembler.ND500Assembler.AssembleSingleStatement(assembly);
            uint size = assembled.Success && assembled.Bytes != null ? (uint)assembled.Bytes.Length : 0;

            uint st;
            if (dz)
            {
                // The result is stored (6.5.1, DZ), so Z and S describe it, and DZ is set. C and
                // O start clear (see the initial state above), so they are expected clear.
                if (dest.Length > 0) Put(expected, dest, r, dbl);
                int mbz = dbl ? 54 : 22;
                bool zeroResult = (r & ~(1ul << (mbz + 9))) == 0;
                bool negResult = ((r >> (mbz + 9)) & 1) != 0;
                st = (zeroResult ? Z : 0) | (negResult ? S : 0) | DZ;
                s.ExpectedTrap = TrapType.DivisionByZero;
                s.ExpectedTrapBits = DZ;
                s.ValidateNoTrap = false;
                // C and O after a float divide by zero are not given by the manual: not compared.
                s.StUnchecked = C | O;
            }
            else
            {
                if (dest.Length > 0) Put(expected, dest, r, dbl);
                int mb = dbl ? 54 : 22;
                bool zero = (r & ~(1ul << (mb + 9))) == 0;
                bool neg = ((r >> (mb + 9)) & 1) != 0;
                st = (zero ? Z : 0) | (neg ? S : 0);
                if (m.StartsWith("comp"))
                {
                    // COMPF @002143, COMPD @002147, COMP2F @002155, COMP2D @002161: ST,SAVF (Z and
                    // S from the difference, C=0, O from floating overflow), then the status is
                    // ANDed with NOT 0x6000, clearing FU and FO - no floating trap is left.
                    // That is the ND-5000. The cases are the ND-500's, which reports both (ND-05.009.4, 10.9 and 10.10; Norsk Data's
                    // test program N500-VERIFY, module FLOAT-COMP, status table at DSEG 29C4 against 29F8): FO alone for a difference
                    // that is too large, FU with the sign and without Z for one that is too small.
                    if ((exc & ND500ExactFloat.ExcFo) != 0) st |= FO;
                    if ((exc & ND500ExactFloat.ExcFu) != 0) st = (neg ? S : 0) | FU;
                }
                else
                {
                    if ((exc & ND500ExactFloat.ExcFo) != 0) st |= FO;
                    // Z is off after an underflow although a zero is stored: both microprograms save the status before the zero is made (Norsk Data's
                    // test program N500-VERIFY, module FLOAT-ARIT, wants FU without Z on all three machines).
                    if ((exc & ND500ExactFloat.ExcFu) != 0) st = (sumDecidesZero ? st : st & ~Z) | FU;
                }
                if ((st & (FO | FU)) != 0)
                {
                    s.ExpectedTrap = (st & FO) != 0 ? TrapType.FloatingOverflow : TrapType.FloatingUnderflow;
                    s.ExpectedTrapBits = (st & FO) != 0 ? FO : FU;
                    s.ValidateNoTrap = false;
                }
            }
            expected["st"] = st;
            s.ExpectedFlags = st;

            s.InitialRegisters["pc"] = DefaultPC;
            foreach (var kv in initial) s.InitialRegisters[kv.Key] = kv.Value;
            s.ExpectedRegisters["pc"] = DefaultPC + size;
            foreach (var kv in expected) s.ExpectedRegisters[kv.Key] = kv.Value;
            // The register in the instruction selects An (and En) only: I1-I4 keep their values. The
            // ND5000 engine wrote the low word of a D result into In as well.
            for (uint n = 1; n <= 4; n++)
            {
                string indexRegister = "i" + n;
                if (s.InitialRegisters.ContainsKey(indexRegister)) continue;
                s.InitialRegisters[indexRegister] = 0x11111111u * n;
                s.ExpectedRegisters[indexRegister] = 0x11111111u * n;
            }
            s.Tags.Add("float-exact");
            s.GenerateId();
            return s;
        }

        /// <summary>Fn in An; Dn in An (most significant half) and En (least significant).</summary>
        private static void Put(Dictionary<string, uint> regs, string n, ulong bits, bool dbl)
        {
            if (dbl)
            {
                regs["a" + n] = (uint)(bits >> 32);
                regs["e" + n] = (uint)bits;
            }
            else
            {
                regs["a" + n] = (uint)bits;
            }
        }
    }
}
