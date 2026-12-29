//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Numerics;
using global::Newtonsoft.Json.Linq;

namespace RetroCore.CPU.ND500.Tests.Validation.Generators
{
    /// <summary>
    /// Exact fraction (numerator / denominator, denominator above zero, always reduced). Used only
    /// for the expected values of the script cases below, so that they come from exact arithmetic
    /// written from the manual and never from the CPU's own float code.
    /// </summary>
    internal readonly struct Fraction
    {
        public readonly BigInteger Num;
        public readonly BigInteger Den;

        public Fraction(BigInteger num, BigInteger den)
        {
            if (den.IsZero) throw new DivideByZeroException();
            if (den.Sign < 0) { num = -num; den = -den; }
            BigInteger g = BigInteger.GreatestCommonDivisor(num, den);
            if (!g.IsZero && !g.IsOne) { num /= g; den /= g; }
            Num = num;
            Den = den;
        }

        public static implicit operator Fraction(long v) => new Fraction(v, 1);
        public static Fraction operator +(Fraction a, Fraction b) => new Fraction(a.Num * b.Den + b.Num * a.Den, a.Den * b.Den);
        public static Fraction operator -(Fraction a, Fraction b) => new Fraction(a.Num * b.Den - b.Num * a.Den, a.Den * b.Den);
        public static Fraction operator -(Fraction a) => new Fraction(-a.Num, a.Den);
        public static Fraction operator *(Fraction a, Fraction b) => new Fraction(a.Num * b.Num, a.Den * b.Den);
        public static Fraction operator /(Fraction a, Fraction b) => new Fraction(a.Num * b.Den, a.Den * b.Num);
        public int Sign => Num.Sign;
        public bool IsZero => Num.IsZero;
        public Fraction Abs() => new Fraction(BigInteger.Abs(Num), Den);
        public static int Compare(Fraction a, Fraction b) => (a.Num * b.Den).CompareTo(b.Num * a.Den);

        /// <summary>2 to the power e, e may be negative.</summary>
        public static Fraction Pow2(int e) => e >= 0 ? new Fraction(BigInteger.One << e, 1) : new Fraction(1, BigInteger.One << -e);

        /// <summary>Largest integer not greater than the value (Python's // and math.floor).</summary>
        public BigInteger Floor()
        {
            BigInteger q = BigInteger.DivRem(Num, Den, out BigInteger r);
            if (r.Sign < 0) q -= 1;
            return q;
        }
    }

    /// <summary>
    /// F and D instructions with constant operands, and floating divide by zero. A C# port of
    /// nd500x tools/gen_float_const_cases.py (same case names, same order, same rules):
    /// <list type="bullet">
    /// <item><description>short constants (6-bit codes 00H..3FH) as operands of F and D instructions,
    /// ND-05.009.4 Table 13 (CF / CDF): the constant is converted to float or double first;</description></item>
    /// <item><description>byte, halfword, word/float and double constants, the same table:
    /// F: :B :H CF, :W :F NC, :D IOS (illegal operand specifier);
    /// D: :B :H CDF, :W :F 32LZ, :D NC;</description></item>
    /// <item><description>floating divide by zero (6.5.1, DZ): the destination gets the largest possible
    /// value with the sign of the dividend; zero divided by zero gives zero.</description></item>
    /// </list>
    /// Expected values: 7.2.5 / 7.2.6 (sign, 9-bit exponent with bias 256, 22 or 54 stored mantissa
    /// bits plus the implicit bit, exponent 0 is exactly zero) and 7.2.7 (rounding: add one when
    /// G=1 and (St=1 or L=1)), in exact fractions. The emulator is never run to get them.
    /// </summary>
    public static class FloatConstCaseGenerator
    {
        public const string Prefix = "FConst_";

        internal const long PC0 = 4096;
        internal const long B0 = 65536;            // the B register the corpus uses for local operands
        internal static readonly int[] Poison = { 0xDE, 0xAD, 0xBE, 0xEF, 0xDE, 0xAD, 0xBE, 0xEF };

        internal const long Z = 0x20, S = 0x80, DZ = 0x1000;   // ST1 bits 5, 7, 12 (manual 6.5.1)
        internal const long C = 0x40, O = 0x200;               // ST1 bits 6, 9

        // ------------------------------------------------------------ reference arithmetic

        internal static int MantBits(bool dbl) => dbl ? 54 : 22;

        /// <summary>Value of a float or double bit pattern, manual 7.2.5/7.2.6.</summary>
        internal static Fraction Decode(ulong bits, bool dbl)
        {
            int mb = MantBits(dbl);
            ulong sign = (bits >> (mb + 9)) & 1;
            int e = (int)((bits >> mb) & 0x1FF);
            if (e == 0) return 0;                                       // exactly zero, whatever the rest says
            BigInteger m = (BigInteger.One << mb) | (bits & ((1ul << mb) - 1));
            Fraction v = new Fraction(m, BigInteger.One << (mb + 1)) * Fraction.Pow2(e - 256);   // 0.5 <= M < 1
            return sign != 0 ? -v : v;
        }

        /// <summary>Bit pattern of the value, rounded once by manual 7.2.7.</summary>
        internal static ulong Encode(Fraction value, bool dbl)
        {
            int mb = MantBits(dbl);
            if (value.IsZero) return 0;
            ulong sign = value.Sign < 0 ? 1ul : 0ul;
            Fraction mag = value.Abs();
            // find e with 0.5 <= mag / 2**e < 1
            int e = (int)(mag.Num.GetBitLength() - mag.Den.GetBitLength());
            while (Fraction.Compare(mag / Fraction.Pow2(e), 1) >= 0) e++;
            while (Fraction.Compare(mag / Fraction.Pow2(e), new Fraction(1, 2)) < 0) e--;
            Fraction scaled = mag / Fraction.Pow2(e - (mb + 1));        // in [2**mb, 2**(mb+1))
            BigInteger q = scaled.Floor();
            Fraction rest = scaled - new Fraction(q, 1);                 // 0 <= rest < 1
            bool g = Fraction.Compare(rest, new Fraction(1, 2)) >= 0;
            bool st = Fraction.Compare(rest, new Fraction(1, 2)) > 0;
            bool low = !(q & 1).IsZero;                                  // L
            if (g && (st || low))
            {
                q += 1;
                if (q == (BigInteger.One << (mb + 1)))
                {
                    q >>= 1;
                    e += 1;
                }
            }
            int field = e + 256;
            if (field < 1 || field > 511) throw new InvalidOperationException("reference value out of range");
            return (sign << (mb + 9)) | ((ulong)field << mb) | ((ulong)(q & ((BigInteger.One << mb) - 1)));
        }

        /// <summary>Largest possible value with a sign: exponent field 511, mantissa all ones.</summary>
        internal static ulong Largest(ulong sign, bool dbl)
        {
            int mb = MantBits(dbl);
            return (sign << (mb + 9)) | (511ul << mb) | ((1ul << mb) - 1);
        }

        internal static bool IsZero(ulong bits, bool dbl) => ((bits >> MantBits(dbl)) & 0x1FF) == 0;

        internal static ulong SignOf(ulong bits, bool dbl) => (bits >> (MantBits(dbl) + 9)) & 1;

        /// <summary>a op b. Divide by zero: manual 6.5.1, DZ.</summary>
        internal static ulong Arith(char op, ulong aBits, ulong bBits, bool dbl, out bool dz)
        {
            Fraction a = Decode(aBits, dbl);
            Fraction b = Decode(bBits, dbl);
            dz = false;
            switch (op)
            {
                case '+': return Encode(a + b, dbl);
                case '-': return Encode(a - b, dbl);
                case '*': return Encode(a * b, dbl);
            }
            if (b.IsZero)
            {
                dz = true;
                if (a.IsZero) return 0;                                  // zero divided by zero gives zero
                return Largest(SignOf(aBits, dbl), dbl);                 // largest value, sign of the dividend
            }
            return Encode(a / b, dbl);
        }

        internal static long FlagsZS(ulong bits, bool dbl) => (IsZero(bits, dbl) ? Z : 0) | (SignOf(bits, dbl) != 0 ? S : 0);

        // ------------------------------------------------------------ constants (Table 13)

        /// <summary>6-bit constant, two's complement: codes 20H..3FH are -32..-1 (Table 13 'SX').</summary>
        private static int ShortValue(int code) => (code & 0x20) != 0 ? code - 64 : code;

        /// <summary>An operand constant: its operand-specifier bytes and the bit pattern the
        /// instruction type sees after the Table 13 conversion.</summary>
        internal sealed class Const
        {
            public string Tag;
            public string Text;                 // operand as written in assembly
            public int[] Spec;                  // operand specifier bytes
            public Func<bool, ulong> BitsFor;   // dbl -> bit pattern the instruction uses
        }

        private static string Signed(long v) => (v >= 0 ? "+" : "") + v.ToString(CultureInfo.InvariantCulture);

        internal static Const CShort(int code)
        {
            int v = ShortValue(code);
            return new Const { Tag = "S" + code.ToString("D2", CultureInfo.InvariantCulture), Spec = new[] { code }, BitsFor = dbl => Encode(v, dbl), Text = v.ToString(CultureInfo.InvariantCulture) + ":S" };
        }

        internal static Const CByte(int v) =>
            new Const { Tag = "B" + Signed(v), Spec = new[] { 0xCD, v & 0xFF }, BitsFor = dbl => Encode(v, dbl), Text = v.ToString(CultureInfo.InvariantCulture) + ":B" };

        internal static Const CHalf(int v)
        {
            int u = v & 0xFFFF;
            return new Const { Tag = "H" + Signed(v), Spec = new[] { 0xCE, u >> 8, u & 0xFF }, BitsFor = dbl => Encode(v, dbl), Text = v.ToString(CultureInfo.InvariantCulture) + ":H" };
        }

        internal static Const CWord(ulong bits32)
        {
            // :W and :F share the code 0CFH. F: no conversion. D: 32 least significant bits zero filled.
            return new Const
            {
                Tag = "W" + bits32.ToString("X8", CultureInfo.InvariantCulture),
                Spec = new[] { 0xCF, (int)((bits32 >> 24) & 0xFF), (int)((bits32 >> 16) & 0xFF), (int)((bits32 >> 8) & 0xFF), (int)(bits32 & 0xFF) },
                BitsFor = dbl => dbl ? bits32 << 32 : bits32,
                Text = "0x" + bits32.ToString("X8", CultureInfo.InvariantCulture) + ":W",
            };
        }

        internal static Const CDbl(ulong bits64)
        {
            var spec = new int[9];
            spec[0] = 0xCC;
            for (int i = 0; i < 8; i++) spec[1 + i] = (int)((bits64 >> (56 - 8 * i)) & 0xFF);
            return new Const { Tag = "D" + bits64.ToString("X16", CultureInfo.InvariantCulture), Spec = spec, BitsFor = dbl => bits64, Text = "0x" + bits64.ToString("X16", CultureInfo.InvariantCulture) + ":D" };
        }

        // ------------------------------------------------------------ case building

        internal static int[] Be(ulong bits, int nbytes)
        {
            var r = new int[nbytes];
            for (int i = 0; i < nbytes; i++) r[i] = (int)((bits >> (8 * (nbytes - 1 - i))) & 0xFF);
            return r;
        }

        internal static List<long[]> RamBytes(long addr, int[] data)
        {
            var r = new List<long[]>(data.Length);
            for (int i = 0; i < data.Length; i++) r.Add(new[] { addr + i, data[i] });
            return r;
        }

        internal static List<long[]> Cat(params List<long[]>[] parts)
        {
            var r = new List<long[]>();
            for (int i = 0; i < parts.Length; i++) r.AddRange(parts[i]);
            return r;
        }

        internal static int[] Cat(params int[][] parts)
        {
            var r = new List<int>();
            for (int i = 0; i < parts.Length; i++) r.AddRange(parts[i]);
            return r.ToArray();
        }

        internal static int[] Head(int[] a, int n) { var r = new int[n]; Array.Copy(a, r, n); return r; }

        internal static readonly List<long[]> NoRam = new List<long[]>();

        /// <summary>Register file entries holding a float (A) or double (A high, E low).</summary>
        internal static List<KeyValuePair<string, long>> RegsF(ulong bits, bool dbl, string reg = "a1", string low = "e1")
        {
            var r = new List<KeyValuePair<string, long>>();
            if (dbl)
            {
                r.Add(new KeyValuePair<string, long>(reg, (long)(bits >> 32)));
                r.Add(new KeyValuePair<string, long>(low, (long)(bits & 0xFFFFFFFF)));
            }
            else
            {
                r.Add(new KeyValuePair<string, long>(reg, (long)bits));
            }
            return r;
        }

        internal static List<KeyValuePair<string, long>> Regs(params (string, long)[] items)
        {
            var r = new List<KeyValuePair<string, long>>();
            for (int i = 0; i < items.Length; i++) r.Add(new KeyValuePair<string, long>(items[i].Item1, items[i].Item2));
            return r;
        }

        internal static List<KeyValuePair<string, long>> With(List<KeyValuePair<string, long>> regs, string key, long value)
        {
            var r = new List<KeyValuePair<string, long>>(regs);
            Set(r, key, value);
            return r;
        }

        private static void Set(List<KeyValuePair<string, long>> regs, string key, long value)
        {
            for (int i = 0; i < regs.Count; i++)
            {
                if (regs[i].Key == key) { regs[i] = new KeyValuePair<string, long>(key, value); return; }
            }
            regs.Add(new KeyValuePair<string, long>(key, value));
        }

        private static JObject RegsJson(List<KeyValuePair<string, long>> regs)
        {
            var o = new JObject();
            for (int i = 0; i < regs.Count; i++) o[regs[i].Key] = regs[i].Value;
            return o;
        }

        private static JArray RamJson(List<long[]> ram)
        {
            var a = new JArray();
            for (int i = 0; i < ram.Count; i++) a.Add(new JArray(ram[i][0], ram[i][1]));
            return a;
        }

        internal static readonly (string Name, ulong Bits) DzTrap = ("DivisionByZero", (ulong)DZ);

        /// <summary>One case in the conformance JSON form (name, assembly, bytes, initial, final, maxInstructions).</summary>
        internal static JObject Case(string name, string assembly, int[] nbytes, List<KeyValuePair<string, long>> initialRegs, List<long[]> initialRam,
            List<KeyValuePair<string, long>> finalRegs, List<long[]> finalRam, (string Name, ulong Bits)? trap = null, bool advance = true, long st = 0)
        {
            var ir = new List<KeyValuePair<string, long>>(initialRegs);
            Set(ir, "pc", PC0);
            Set(ir, "b", B0);
            Set(ir, "st", st);
            var fr = new List<KeyValuePair<string, long>>(finalRegs);
            if (advance) Set(fr, "pc", PC0 + nbytes.Length);
            var c = new JObject
            {
                ["name"] = name,
                ["assembly"] = assembly,
                ["bytes"] = new JArray(nbytes),
                ["initial"] = new JObject { ["regs"] = RegsJson(ir), ["ram"] = RamJson(initialRam) },
                ["final"] = new JObject { ["regs"] = RegsJson(fr), ["ram"] = RamJson(finalRam) },
                ["maxInstructions"] = 1,
            };
            if (trap.HasValue)
            {
                c["expectedTrap"] = trap.Value.Name;
                c["expectedTrapBits"] = trap.Value.Bits;
            }
            if (trap.HasValue && trap.Value == DzTrap)
            {
                // Manual 6.5.1 gives the value after a float divide by zero, not C and O: those two
                // bits are left out of the compare (owner decision: values the manual leaves open are
                // not tested). Every other ST bit is compared.
                c["stUnchecked"] = C | O;
            }
            return c;
        }

        // F, D opcodes of Fn/Dn op <operand>, n = 1 (manual 11.1 to 11.4, 10.9)
        private static int RegOp(char op, int ci) => op switch { '+' => ci == 0 ? 0x58 : 0x5C, '-' => ci == 0 ? 0x64 : 0x68, '*' => ci == 0 ? 0x70 : 0x74, _ => ci == 0 ? 0x7C : 0xE8 };
        private static readonly int[] Comp = { 0x38, 0x3C };
        private static readonly int[] Load = { 0x10, 0x14 };
        private static readonly int[] Move = { 0x1B, 0x2C };
        // after FCH
        private static int Op2(char op, int ci) => op switch { '+' => ci == 0 ? 0x56 : 0x57, '-' => ci == 0 ? 0x5B : 0x5C, '*' => ci == 0 ? 0x60 : 0x61, _ => ci == 0 ? 0x65 : 0x66 };
        private static int Op3(char op, int ci) => op switch { '+' => ci == 0 ? 0x6A : 0x6B, '-' => ci == 0 ? 0x6F : 0x70, '*' => ci == 0 ? 0x74 : 0x75, _ => ci == 0 ? 0x79 : 0x7A };
        private static readonly int[] Comp2 = { 0x2F, 0x40 };
        private static string Name2(char op) => op switch { '+' => "ADD2", '-' => "SUB2", '*' => "MUL2", _ => "DIV2" };
        private static string Name3(char op) => op switch { '+' => "ADD3", '-' => "SUB3", '*' => "MUL3", _ => "DIV3" };
        private static string NameO(char op) => op switch { '+' => "add", '-' => "sub", '*' => "mul", _ => "div" };
        private const int Loc0 = 0x40, Loc8 = 0x42;      // short local operands b.0 and b.8 (displacement x 4)
        private static readonly char[] Ops = { '+', '-', '*', '/' };

        /// <summary>Values the other operand takes: positive, negative, zero, a long mantissa.</summary>
        private static List<Fraction> XsFor(bool dbl)
        {
            var vals = new List<Fraction> { 3, new Fraction(-5, 2), 0, new Fraction(1, 3) };
            if (dbl) vals.Add(new Fraction(BigInteger.Parse("123456789123456789", CultureInfo.InvariantCulture), 1000000000));
            return vals;
        }

        private static List<Fraction> First(List<Fraction> l, int n) => l.GetRange(0, Math.Min(n, l.Count));

        private static string Hex(ulong v) => v.ToString("X", CultureInfo.InvariantCulture);

        /// <summary>Every instruction form that takes the constant as a read operand.</summary>
        private static void CasesForConst(List<JObject> outList, Const cn, bool dbl, bool opsFull, List<Fraction> xs = null)
        {
            string t = dbl ? "D" : "F";
            int nb = dbl ? 8 : 4;
            ulong cbits = cn.BitsFor(dbl);
            string tag = t + "_" + cn.Tag;
            int ci = dbl ? 1 : 0;
            xs ??= XsFor(dbl);

            // MOVE const,b.0
            outList.Add(Case(Prefix + tag + "_MOVE", $"{t} MOVE ${cn.Text},b.0", Cat(new[] { Move[ci] }, cn.Spec, new[] { Loc0 }),
                Regs(), RamBytes(B0, Poison), Regs(("st", FlagsZS(cbits, dbl))), RamBytes(B0, Be(cbits, nb))));
            // Fn := const  /  Dn := const
            outList.Add(Case(Prefix + tag + "_LOAD", $"{t}1 := ${cn.Text}", Cat(new[] { Load[ci] }, cn.Spec),
                dbl ? Regs(("a1", 0xDEADBEEF), ("e1", 0xCAFEF00D)) : Regs(("a1", 0xDEADBEEF)),
                NoRam, With(RegsF(cbits, dbl), "st", FlagsZS(cbits, dbl)), NoRam));
            if (!opsFull) return;
            for (int xi = 0; xi < xs.Count; xi++)
            {
                ulong xb = Encode(xs[xi], dbl);
                string xtag = "x" + Hex(xb);
                // Fn op const
                for (int oi = 0; oi < 4; oi++)
                {
                    char op = Ops[oi];
                    ulong r = Arith(op, xb, cbits, dbl, out bool dz);
                    long st = FlagsZS(r, dbl) | (dz ? DZ : 0);
                    outList.Add(Case(Prefix + $"{tag}_REG{NameO(op)}_{xtag}", $"{t}1 {op} ${cn.Text}", Cat(new[] { RegOp(op, ci) }, cn.Spec),
                        RegsF(xb, dbl), NoRam, With(RegsF(r, dbl), "st", st), NoRam, dz ? DzTrap : null));
                }
                // Fn COMP const  (a - c, Z and S from the exact difference; C and O clear)
                Fraction d = Decode(xb, dbl) - Decode(cbits, dbl);
                long stc = (d.IsZero ? Z : 0) | (d.Sign < 0 ? S : 0);
                outList.Add(Case(Prefix + $"{tag}_COMP_{xtag}", $"{t}1 COMP ${cn.Text}", Cat(new[] { Comp[ci] }, cn.Spec),
                    RegsF(xb, dbl), NoRam, Regs(("st", stc)), NoRam));
                // t OP2 b.0,const   (<a> op <b> -> <a>)
                for (int oi = 0; oi < 4; oi++)
                {
                    char op = Ops[oi];
                    ulong r = Arith(op, xb, cbits, dbl, out bool dz);
                    long st = FlagsZS(r, dbl) | (dz ? DZ : 0);
                    outList.Add(Case(Prefix + $"{tag}_{Name2(op)}_{xtag}", $"{t} {Name2(op)} b.0,${cn.Text}",
                        Cat(new[] { 0xFC, Op2(op, ci), Loc0 }, cn.Spec), Regs(), RamBytes(B0, Be(xb, nb)),
                        Regs(("st", st)), RamBytes(B0, Be(r, nb)), dz ? DzTrap : null));
                }
                // t OP3 b.0,const,b.8 and const,b.0,b.8   (<a> op <b> -> <c>)
                for (int oi = 0; oi < 4; oi++)
                {
                    char op = Ops[oi];
                    ulong r = Arith(op, xb, cbits, dbl, out bool dz);
                    long st = FlagsZS(r, dbl) | (dz ? DZ : 0);
                    outList.Add(Case(Prefix + $"{tag}_{Name3(op)}_MC_{xtag}", $"{t} {Name3(op)} b.0,${cn.Text},b.8",
                        Cat(new[] { 0xFC, Op3(op, ci), Loc0 }, cn.Spec, new[] { Loc8 }), Regs(),
                        Cat(RamBytes(B0, Be(xb, nb)), RamBytes(B0 + 8, Head(Poison, nb))),
                        Regs(("st", st)), RamBytes(B0 + 8, Be(r, nb)), dz ? DzTrap : null));
                    r = Arith(op, cbits, xb, dbl, out dz);
                    st = FlagsZS(r, dbl) | (dz ? DZ : 0);
                    outList.Add(Case(Prefix + $"{tag}_{Name3(op)}_CM_{xtag}", $"{t} {Name3(op)} ${cn.Text},b.0,b.8",
                        Cat(new[] { 0xFC, Op3(op, ci) }, cn.Spec, new[] { Loc0, Loc8 }), Regs(),
                        Cat(RamBytes(B0, Be(xb, nb)), RamBytes(B0 + 8, Head(Poison, nb))),
                        Regs(("st", st)), RamBytes(B0 + 8, Be(r, nb)), dz ? DzTrap : null));
                }
                // t COMP2 b.0,const and const,b.0
                stc = (d.IsZero ? Z : 0) | (d.Sign < 0 ? S : 0);
                outList.Add(Case(Prefix + $"{tag}_COMP2_MC_{xtag}", $"{t} COMP2 b.0,${cn.Text}",
                    Cat(new[] { Comp2[ci], Loc0 }, cn.Spec), Regs(), RamBytes(B0, Be(xb, nb)), Regs(("st", stc)), NoRam));
                stc = (d.IsZero ? Z : 0) | (d.Sign > 0 ? S : 0);
                outList.Add(Case(Prefix + $"{tag}_COMP2_CM_{xtag}", $"{t} COMP2 ${cn.Text},b.0",
                    Cat(new[] { Comp2[ci] }, cn.Spec, new[] { Loc0 }), Regs(), RamBytes(B0, Be(xb, nb)), Regs(("st", stc)), NoRam));
            }
        }

        /// <summary>Divide by zero without a constant: memory divisors, F and D, every sign of the
        /// dividend, a zero dividend, and an exponent-0 divisor with a nonzero mantissa (an operand
        /// with exponent 0 is exactly zero, 7.2.5).</summary>
        private static void CasesDivideByZero(List<JObject> outList)
        {
            foreach (bool dbl in new[] { false, true })
            {
                string t = dbl ? "D" : "F";
                int nb = dbl ? 8 : 4;
                int ci = dbl ? 1 : 0;
                // 0x2AAAA has a zero exponent field (bits 22 and up) in both formats and a nonzero mantissa
                var divisors = new (string, ulong)[] { ("ZERO", 0), ("EXP0MANT", 0x2AAAA) };
                var dividends = new (string, Fraction)[] { ("POS", new Fraction(7, 2)), ("NEG", new Fraction(-7, 2)), ("ZERO", 0) };
                foreach (var (dname, dv) in divisors)
                {
                    foreach (var (xname, xv) in dividends)
                    {
                        ulong xb = Encode(xv, dbl);
                        ulong r = Arith('/', xb, dv, dbl, out bool dz);
                        if (!dz) throw new InvalidOperationException("expected a divide by zero");
                        long st = FlagsZS(r, dbl) | DZ;
                        string tag = $"{t}_DZ_{dname}_{xname}";
                        outList.Add(Case(Prefix + tag + "_DIV2", $"{t} DIV2 b.0,b.8", new[] { 0xFC, Op2('/', ci), Loc0, Loc8 }, Regs(),
                            Cat(RamBytes(B0, Be(xb, nb)), RamBytes(B0 + 8, Be(dv, nb))),
                            Regs(("st", st)), RamBytes(B0, Be(r, nb)), DzTrap));
                        outList.Add(Case(Prefix + tag + "_DIV3", $"{t} DIV3 b.0,b.8,b.16", new[] { 0xFC, Op3('/', ci), Loc0, Loc8, 0x44 }, Regs(),
                            Cat(RamBytes(B0, Be(xb, nb)), RamBytes(B0 + 8, Be(dv, nb)), RamBytes(B0 + 16, Head(Poison, nb))),
                            Regs(("st", st)), RamBytes(B0 + 16, Be(r, nb)), DzTrap));
                        outList.Add(Case(Prefix + tag + "_REGDIV", $"{t}1 / b.8", new[] { RegOp('/', ci), Loc8 },
                            RegsF(xb, dbl), RamBytes(B0 + 8, Be(dv, nb)),
                            With(RegsF(r, dbl), "st", st), NoRam, DzTrap));
                    }
                }
            }
        }

        /// <summary>F instruction with a double constant: Table 13 gives IOS for type F with :D.</summary>
        private static void CasesIos(List<JObject> outList)
        {
            int[] spec = CDbl(Encode(new Fraction(3, 2), true)).Spec;
            var forms = new (string, int[], List<KeyValuePair<string, long>>)[]
            {
                ("MOVE", Cat(new[] { Move[0] }, spec, new[] { Loc0 }), Regs()),
                ("LOAD", Cat(new[] { Load[0] }, spec), Regs(("a1", 0))),
                ("ADD", Cat(new[] { RegOp('+', 0) }, spec), Regs(("a1", (long)Encode(1, false)))),
            };
            foreach (var (name, nbytes, regs) in forms)
            {
                outList.Add(Case(Prefix + "F_IOS_" + name, $"F {name} $D", nbytes, regs, NoRam, Regs(), NoRam,
                    ("IllegalOperandSpecifier", 1ul << 34), advance: false));
            }
        }

        // ------------------------------------------------------------ the lists of constants

        private static Fraction Pow10(int n) => new Fraction(BigInteger.Pow(10, n), 1);

        /// <summary>Every case, in the order the Python script writes them.</summary>
        public static List<JObject> AllCases()
        {
            var fWords = new List<ulong>();
            foreach (Fraction v in new Fraction[] { new Fraction(3, 2), new Fraction(-5, 2), new Fraction(1, 2), new Fraction(1, 4), 1,
                         new Fraction(1, 10), new Fraction(314159, 100000), 10, new Fraction(123456, 1000),
                         -1, new Fraction(1, 3), Pow10(20), new Fraction(1, BigInteger.Pow(10, 20)) })
                fWords.Add(Encode(v, false));
            var dWords = new List<ulong>();
            foreach (Fraction v in new Fraction[] { new Fraction(3, 2), new Fraction(-5, 2), new Fraction(1, 10), new Fraction(314159, 100000),
                         new Fraction(1, 3), Pow10(30), new Fraction(-123456789, 1000) })
                dWords.Add(Encode(v, true));
            int[] halves = { 0, 1, -1, 2, 9, 10, 100, -100, 127, 128, -128, 255, 256, -256, 1000, 12345, -12345,
                             32767, -32768, 4096, -4097, 20000 };
            var byteArith = new HashSet<int> { 0, 1, -1, 2, 5, 10, 31, 32, -32, 63, 64, 100, 127, -128, -127, -100 };

            var outList = new List<JObject>();
            // 1. every short constant code, every instruction form, F and D
            foreach (bool dbl in new[] { false, true })
                for (int code = 0; code < 64; code++)
                    CasesForConst(outList, CShort(code), dbl, true, First(XsFor(dbl), 3));
            // 2. byte constants: all 256 values for MOVE and :=, a spread for the arithmetic forms
            foreach (bool dbl in new[] { false, true })
                for (int v = -128; v < 128; v++)
                    CasesForConst(outList, CByte(v), dbl, byteArith.Contains(v));
            // 3. halfword constants
            foreach (bool dbl in new[] { false, true })
                for (int i = 0; i < halves.Length; i++)
                    CasesForConst(outList, CHalf(halves[i]), dbl, true, First(XsFor(dbl), 3));
            // 4. word/float constants: F no conversion, D 32LZ
            for (int i = 0; i < fWords.Count; i++)
            {
                CasesForConst(outList, CWord(fWords[i]), false, true, First(XsFor(false), 3));
                CasesForConst(outList, CWord(fWords[i]), true, true, First(XsFor(true), 3));
            }
            // 5. double constants: D no conversion
            for (int i = 0; i < dWords.Count; i++)
                CasesForConst(outList, CDbl(dWords[i]), true, true, First(XsFor(true), 3));
            // 6. F with a double constant is an illegal operand specifier
            CasesIos(outList);
            // 7. divide by zero, plain operands
            CasesDivideByZero(outList);
            return outList;
        }
    }

    /// <summary>
    /// The ND-5000 '87 extension instructions nd500x runs. A C# port of nd500x tools/gen_87_cases.py
    /// (same case names, same order, same rules; ND-05.009.4 sections in brackets):
    /// PLCCN [15.15] N = u-l+1, 0 when that is negative, Z when N = 0;
    /// ENTIER [10.37] the largest integer not greater than the source, Z for zero, S for negative;
    /// DDIRT [16.11] at the manual's opcode 0xFFFA; CLINIT [15.17], CLREAD [15.18], REXT [16.28],
    /// WEXT [16.29] decode and, for the privileged ones, the trap in user mode.
    /// Not asserted, because the manual does not settle it: PLCCN word A and the other status bits,
    /// ENTIER for a result outside 32 bits, the value CLREAD returns, what REXT and WEXT do with a device.
    /// </summary>
    public static class Ext87CaseGenerator
    {
        public const string Prefix = "Ext87_";
        private const long Pia = 0x2;   // ST1 bit 1, privileged instructions allowed
        private static readonly (string, ulong) Illegal = ("IllegalInstructionCode", 8589934592ul);   // what the corpus expects for a privileged instruction in user mode
        private static readonly int[] PoisonWord = { 0xDE, 0xAD, 0xBE, 0xEF };

        private static JObject Case(string name, string assembly, int[] nbytes, List<KeyValuePair<string, long>> ir, List<long[]> iram,
            List<KeyValuePair<string, long>> fr, List<long[]> fram, (string, ulong)? trap = null, long st = 0)
            => FloatConstCaseGenerator.Case(Prefix + name, assembly, nbytes, ir, iram, fr, fram, trap, true, st);

        public static List<JObject> AllCases()
        {
            var outList = new List<JObject>();
            long b0 = FloatConstCaseGenerator.B0;
            // PLCCN: (a, l, u), the PLANC descriptor at b.0 .. b.0+11, three words
            var plccn = new (string, ulong, ulong, ulong)[]
            {
                ("Normal", 0x2000, 1, 10), ("OneElement", 0x2000, 0, 0), ("Empty", 0x3000, 5, 4),
                ("NegativeCount", 0x3000, 5, 2), ("NegativeLower", 0x2000, 0xFFFFFFFD, 4),
            };
            foreach (var (tag, a, l, u) in plccn)
            {
                long sl = l >= (1ul << 31) ? (long)l - (1L << 32) : (long)l;
                long n = Math.Max((long)u - sl + 1, 0);
                var ram = FloatConstCaseGenerator.Cat(
                    FloatConstCaseGenerator.RamBytes(b0, FloatConstCaseGenerator.Cat(FloatConstCaseGenerator.Be(a, 4), FloatConstCaseGenerator.Be(l, 4), FloatConstCaseGenerator.Be(u, 4))),
                    FloatConstCaseGenerator.RamBytes(b0 + 16, FloatConstCaseGenerator.Cat(PoisonWord, PoisonWord)));
                outList.Add(Case("Plccn_" + tag, "w plccn b.0,b.16", new[] { 0xFF, 0xFD, 0x40, 0x44 }, FloatConstCaseGenerator.Regs(), ram,
                    FloatConstCaseGenerator.Regs(("st", n == 0 ? FloatConstCaseGenerator.Z : 0)), FloatConstCaseGenerator.RamBytes(b0 + 16, FloatConstCaseGenerator.Be((ulong)n, 4))));
            }
            // ENTIER, F and D
            var entier = new (string, Fraction)[]
            {
                ("TwoPointFive", new Fraction(5, 2)), ("MinusTwoPointFive", new Fraction(-5, 2)), ("MinusTwo", -2),
                ("ThreeQuarters", new Fraction(3, 4)), ("MinusQuarter", new Fraction(-1, 4)), ("One", 1), ("Zero", 0),
                ("Big", new Fraction(10099, 100)), ("MinusBig", new Fraction(-10001, 100)),
            };
            foreach (bool dbl in new[] { false, true })
            {
                foreach (var (tag, v) in entier)
                {
                    ulong bits = FloatConstCaseGenerator.Encode(v, dbl);
                    BigInteger result = FloatConstCaseGenerator.Decode(bits, dbl).Floor();   // SIMULA Entier: floor of the stored value
                    int nbytes = dbl ? 8 : 4;
                    long flags = (result.IsZero ? FloatConstCaseGenerator.Z : 0) | (result.Sign < 0 ? FloatConstCaseGenerator.S : 0);
                    string t = dbl ? "D" : "F";
                    outList.Add(Case($"Entier_{t}_{tag}", $"{t} ENTIER b.0,I1", new[] { 0xFD, dbl ? 0xC8 : 0xC7, 0x40, 0xD0 },
                        FloatConstCaseGenerator.Regs(("i1", 0x12345678)), FloatConstCaseGenerator.RamBytes(b0, FloatConstCaseGenerator.Be(bits, nbytes)),
                        FloatConstCaseGenerator.Regs(("i1", (long)(result & 0xFFFFFFFF)), ("st", flags)), FloatConstCaseGenerator.NoRam));
                }
            }
            // System: the assembler writes DDIRT as 0xFE1E (the NDIX-C tables); 0xFFFA is the manual's opcode
            var none = FloatConstCaseGenerator.Regs();
            var noRam = FloatConstCaseGenerator.NoRam;
            outList.Add(Case("Ddirt_FFFA", "ddirt", new[] { 0xFF, 0xFA }, none, noRam, none, noRam));
            outList.Add(Case("Clinit_Privileged", "clinit", new[] { 0xFF, 0x1E }, none, noRam, none, noRam, null, Pia));
            outList.Add(Case("Clinit_NotPrivileged", "clinit", new[] { 0xFF, 0x1E }, none, noRam, none, noRam, Illegal));
            outList.Add(Case("Clread_Decodes", "clread", new[] { 0xFF, 0x1F }, none, noRam, none, noRam));
            for (int n = 1; n <= 4; n++)
            {
                outList.Add(Case($"Rext_W{n}_NotPrivileged", $"w{n} rext b.0", new[] { 0xFF, 0xE8 + n - 1, 0x40 },
                    none, FloatConstCaseGenerator.RamBytes(b0, new[] { 0, 0, 0, 0 }), none, noRam, Illegal));
                outList.Add(Case($"Wext_W{n}_NotPrivileged", $"w{n} wext b.0", new[] { 0xFF, 0xEC + n - 1, 0x40 },
                    none, FloatConstCaseGenerator.RamBytes(b0, new[] { 0, 0, 0, 0 }), none, noRam, Illegal));
            }
            return outList;
        }
    }
}
