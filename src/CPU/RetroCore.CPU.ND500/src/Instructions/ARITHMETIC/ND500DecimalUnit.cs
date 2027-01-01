//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs - https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

namespace RetroCore.CPU.ND500
{
    /// <summary>
    /// The decimal instructions of ND-05.009.4 chapter 17: PADD PADDR PSUB PSUBR PMPY PMPYR
    /// PCOMP PPACK PPACKR PUPACK PUPACKR PSHIFT PSHIFTR PWCONV WPCONV. Ported from the C
    /// reference (nd500x src/cpu/bcd_helpers.c), which was written from the chapter itself.
    /// </summary>
    /// <remarks>
    /// Descriptor: SGN bits 26-24, SC bits 23-16 as a two's complement byte, FW bits 15-0 with a
    /// range of 0 to 31 - the B30 microcode reads FW as the low five bits (001022B AND 37B). FW
    /// counts nibbles for packed operands and bytes for ASCII ones, the sign included, and a value
    /// is its digits times ten to the minus SC.
    /// Descriptor addressing is implicit: each operand's effective address IS its descriptor's
    /// address. Every source is read before the destination is written, so an operand may be both.
    /// </remarks>
    public partial class Instructionset
    {
        /// <summary>Sign representation, descriptor bits 26-24.</summary>
        private const int DecEmbeddedTrailing = 0, DecSeparateTrailing = 1,
                          DecEmbeddedLeading = 2, DecSeparateLeading = 3, DecUnsigned = 4;

        private const int DecCapacity = 40;   // digits a value may hold
        private const int DecWork = 48;       // working buffers

        private enum DecRead { Ok, Invalid, Fault }

        private enum DecOp { Add, Sub, Mul }

        private struct DecDesc
        {
            public int Sgn;
            public int Sc;
            public int Fw;
            public uint Address;
            public bool InAlternativeDomain;         // the operand has the ALT prefix
        }

        private sealed class Dec
        {
            public bool Negative;
            public int Sc;
            public int Count = 1;                        // digits in use, at least one
            public readonly byte[] Digit = new byte[DecCapacity];   // least significant first
        }

        private sealed class DecStored
        {
            public readonly byte[] Digit = new byte[DecCapacity];
            public bool Negative;
            public bool Overflow;
            public bool Zero;
        }

        private static void DecZero(Dec v, int sc)
        {
            Array.Clear(v.Digit, 0, v.Digit.Length);
            v.Negative = false;
            v.Sc = sc;
            v.Count = 1;
        }

        /// <summary>Drop leading zeros, and make a zero value positive at its own scale.</summary>
        private static void DecNormalise(Dec v)
        {
            while (v.Count > 1 && v.Digit[v.Count - 1] == 0) v.Count--;
            if (DecIsZero(v)) v.Negative = false;
        }

        private static bool DecIsZero(Dec v)
        {
            for (int i = 0; i < v.Count; i++) if (v.Digit[i] != 0) return false;
            return true;
        }

        private bool DecFaulted() => cpu.InstructionAborted;

        // "If the ALT prefix is used, the descriptor is found in the current domain. Only the byte string is found in the alternative domain" (14.1).
        private uint DecReadByte(in DecDesc desc, int index)
        {
            cpu.UseAlternativeDomain(desc.InAlternativeDomain);
            uint value = cpu.ReadVirtualMemory(desc.Address + (uint)index);
            cpu.UseAlternativeDomain(false);
            return value;
        }

        private void DecWriteByte(in DecDesc desc, int index, byte value)
        {
            cpu.UseAlternativeDomain(desc.InAlternativeDomain);
            cpu.WriteVirtualMemory(desc.Address + (uint)index, value);
            cpu.UseAlternativeDomain(false);
        }

        /// <summary>
        /// "A field width of zero will cause a descriptor-range trap condition. The address is not
        /// checked."
        /// </summary>
        private bool DecLoadDesc(uint descriptorAddress, out DecDesc desc)
        {
            desc = default;
            uint w0 = cpu.ReadVirtualMemory32(descriptorAddress);
            if (DecFaulted()) return false;
            uint w1 = cpu.ReadVirtualMemory32(descriptorAddress + 4);
            if (DecFaulted()) return false;

            desc.Sgn = (int)((w0 >> 24) & 0x07);
            desc.Sc = (sbyte)((w0 >> 16) & 0xFF);
            desc.Fw = (int)(w0 & 0x1F);
            desc.Address = w1;
            if (desc.Fw == 0)
            {
                cpu.TrapDescriptorRange(regs.PC, descriptorAddress, 0, 0, 0);
                return false;
            }
            return true;
        }

        /// <summary>The add, subtract and compare restriction on the scaling difference.</summary>
        private static bool DecScaleDifferenceOk(in DecDesc a, in DecDesc b)
        {
            int t1 = (a.Fw + 1) / 2 * 2 - a.Sc;
            int t2 = (b.Fw + 1) / 2 * 2 - b.Sc;
            int d = t1 - t2;
            return d >= -32 && d <= 32;
        }

        /// <summary>
        /// Packed: FW nibbles including the sign, right justified in (FW+1)/2 bytes; with FW odd
        /// the leftmost nibble is not significant. Digits are 0000 to 1001; the sign is the
        /// rightmost nibble, plus being 0000 1010 1100 1110, minus 1011 1101, and 1111 unsigned,
        /// which is treated as plus. Anything else is an invalid operation.
        /// </summary>
        private DecRead DecReadPacked(in DecDesc desc, Dec outv)
        {
            int bytes = (desc.Fw + 1) / 2;
            byte[] nib = new byte[DecWork];
            for (int i = 0; i < bytes; i++)
            {
                byte b = (byte)(DecReadByte(desc, i) & 0xFF);
                if (DecFaulted()) return DecRead.Fault;
                nib[2 * i] = (byte)(b >> 4);
                nib[2 * i + 1] = (byte)(b & 0x0F);
            }
            int total = bytes * 2;
            int first = total - desc.Fw;          // 1 when FW is odd
            byte sign = nib[total - 1];

            DecZero(outv, desc.Sc);
            bool invalid = sign >= 1 && sign <= 9;
            outv.Negative = sign == 0x0B || sign == 0x0D;

            int n = 0;
            for (int i = total - 2; i >= first; i--)
            {
                byte d = nib[i];
                if (d > 9) invalid = true;
                if (n < DecCapacity) outv.Digit[n++] = (byte)(d > 9 ? 0 : d);
            }
            outv.Count = n > 0 ? n : 1;
            DecNormalise(outv);
            return invalid ? DecRead.Invalid : DecRead.Ok;
        }

        private static bool AsciiDigit(byte b, out byte d)
        {
            if (b >= 0x30 && b <= 0x39) { d = (byte)(b - 0x30); return true; }
            d = 0;
            return false;
        }

        private static bool AsciiEmbedded(byte b, out byte d, ref bool negative)
        {
            if (AsciiDigit(b, out d)) { negative = false; return true; }
            if (b == 0x7B) { d = 0; negative = false; return true; }
            if (b >= 0x41 && b <= 0x49) { d = (byte)(b - 0x40); negative = false; return true; }
            if (b == 0x7D) { d = 0; negative = true; return true; }
            if (b >= 0x4A && b <= 0x52) { d = (byte)(b - 0x49); negative = true; return true; }
            return false;
        }

        private static bool AsciiSeparate(byte b, ref bool negative)
        {
            if (b == 0x20 || b == 0x2B) { negative = false; return true; }
            if (b == 0x2D) { negative = true; return true; }
            return false;
        }

        /// <summary>
        /// ASCII: one byte a digit, zone 0011. An embedded sign, the "overpunch", is plus 0 = 07BH
        /// and 1 to 9 = 041H to 049H, minus 0 = 07DH and 1 to 9 = 04AH to 052H; a plain digit there
        /// is plus. A separate sign is 020H or 02BH for plus and 02DH for minus. The parity bit is
        /// ignored on input.
        /// </summary>
        private DecRead DecReadAscii(in DecDesc desc, Dec outv)
        {
            byte[] raw = new byte[DecWork];
            for (int i = 0; i < desc.Fw; i++)
            {
                raw[i] = (byte)(DecReadByte(desc, i) & 0x7F);
                if (DecFaulted()) return DecRead.Fault;
            }
            DecZero(outv, desc.Sc);
            if (desc.Sgn > DecUnsigned) return DecRead.Invalid;

            int fw = desc.Fw;
            int lo = 0, hi = fw;
            int embedded = -1;
            bool invalid = false;
            bool negative = false;
            switch (desc.Sgn)
            {
                case DecEmbeddedTrailing: embedded = fw - 1; break;
                case DecEmbeddedLeading: embedded = 0; break;
                case DecSeparateTrailing:
                    hi = fw - 1;
                    if (!AsciiSeparate(raw[fw - 1], ref negative)) invalid = true;
                    break;
                case DecSeparateLeading:
                    lo = 1;
                    if (!AsciiSeparate(raw[0], ref negative)) invalid = true;
                    break;
                default:
                    break;   // unsigned: a sign code anywhere is invalid
            }

            int n = 0;
            for (int i = hi - 1; i >= lo; i--)
            {
                byte d;
                bool ok = i == embedded ? AsciiEmbedded(raw[i], out d, ref negative)
                                        : AsciiDigit(raw[i], out d);
                if (!ok) { invalid = true; d = 0; }
                if (n < DecCapacity) outv.Digit[n++] = d;
            }
            outv.Count = n > 0 ? n : 1;
            outv.Negative = negative;
            DecNormalise(outv);
            return invalid ? DecRead.Invalid : DecRead.Ok;
        }

        private static void DecFromInt32(int value, Dec outv)
        {
            DecZero(outv, 0);
            ulong mag = value < 0 ? (ulong)(-(long)value) : (ulong)value;
            outv.Negative = value < 0;
            int n = 0;
            do
            {
                outv.Digit[n++] = (byte)(mag % 10);
                mag /= 10;
            }
            while (mag != 0);
            outv.Count = n;
            DecNormalise(outv);
        }

        /// <summary>The digits of v at scale sc, which must be at least v's own.</summary>
        private static int DecAlign(Dec v, int sc, byte[] buf)
        {
            int shift = sc - v.Sc;
            Array.Clear(buf, 0, buf.Length);
            for (int i = 0; i < v.Count && i + shift < DecWork; i++)
            {
                if (i + shift >= 0) buf[i + shift] = v.Digit[i];
            }
            int n = v.Count + shift;
            return n < DecWork ? n : DecWork;
        }

        private static int MagCompare(byte[] a, byte[] b, int n)
        {
            for (int i = n - 1; i >= 0; i--)
            {
                if (a[i] != b[i]) return a[i] > b[i] ? 1 : -1;
            }
            return 0;
        }

        private static void DecFromBuf(byte[] buf, int n, int sc, bool negative, Dec outv)
        {
            DecZero(outv, sc);
            if (n > DecCapacity) n = DecCapacity;
            for (int i = 0; i < n; i++) outv.Digit[i] = buf[i];
            outv.Count = n > 0 ? n : 1;
            outv.Negative = negative;
            DecNormalise(outv);
        }

        private static void DecAdd(Dec a, Dec b, bool subtract, Dec outv)
        {
            byte[] x = new byte[DecWork], y = new byte[DecWork], r = new byte[DecWork];
            int sc = a.Sc > b.Sc ? a.Sc : b.Sc;
            int nx = DecAlign(a, sc, x);
            int ny = DecAlign(b, sc, y);
            int n = (nx > ny ? nx : ny) + 1;
            if (n > DecWork) n = DecWork;
            bool na = a.Negative;
            bool nb = subtract ? !b.Negative : b.Negative;

            if (na == nb)
            {
                int carry = 0;
                for (int i = 0; i < n; i++)
                {
                    int s = x[i] + y[i] + carry;
                    r[i] = (byte)(s % 10);
                    carry = s / 10;
                }
                DecFromBuf(r, n, sc, na, outv);
                return;
            }
            int c = MagCompare(x, y, n);
            byte[] big = c >= 0 ? x : y;
            byte[] small = c >= 0 ? y : x;
            bool negative = c >= 0 ? na : nb;
            int borrow = 0;
            for (int i = 0; i < n; i++)
            {
                int s = big[i] - small[i] - borrow;
                borrow = s < 0 ? 1 : 0;
                r[i] = (byte)(s < 0 ? s + 10 : s);
            }
            DecFromBuf(r, n, sc, negative, outv);
        }

        private static void DecMul(Dec a, Dec b, Dec outv)
        {
            uint[] acc = new uint[DecWork];
            byte[] r = new byte[DecWork];
            for (int i = 0; i < a.Count; i++)
            {
                for (int j = 0; j < b.Count && i + j < DecWork; j++)
                {
                    acc[i + j] += (uint)a.Digit[i] * b.Digit[j];
                }
            }
            uint carry = 0;
            for (int i = 0; i < DecWork; i++)
            {
                uint s = acc[i] + carry;
                r[i] = (byte)(s % 10);
                carry = s / 10;
            }
            DecFromBuf(r, a.Count + b.Count, a.Sc + b.Sc, a.Negative != b.Negative, outv);
        }

        /// <summary>
        /// "An unsigned number is treated as positive, and positive and negative zero are equal."
        /// </summary>
        private static int DecCompare(Dec a, Dec b)
        {
            Dec d = new Dec();
            DecAdd(a, b, true, d);
            if (DecIsZero(d)) return 0;
            return d.Negative ? -1 : 1;
        }

        /// <summary>
        /// Scale to the destination, round if asked ("the leftmost digit not stored is inspected.
        /// If this digit is 5, 6, 7, 8 or 9 the least significant digit actually stored is
        /// incremented by 1"), then keep cap digits. More significant nonzero digits are a BCD
        /// overflow: "the result is replaced by the correctly signed least significant digits". A
        /// zero result is positive; a result that is zero only because digits were lost keeps its
        /// sign, and Z is set with S clear for it.
        /// </summary>
        private static void DecFit(Dec v, int sc, bool round, int cap, DecStored s)
        {
            byte[] buf = new byte[DecWork];
            int n;
            int shift = sc - v.Sc;
            if (shift >= 0)
            {
                for (int i = 0; i < v.Count && i + shift < DecWork; i++)
                {
                    if (i + shift >= 0) buf[i + shift] = v.Digit[i];
                }
                n = v.Count + shift;
            }
            else
            {
                int drop = -shift;
                for (int i = drop; i < v.Count; i++)
                {
                    if (i - drop < DecWork) buf[i - drop] = v.Digit[i];
                }
                n = v.Count - drop;
                bool up = round && drop - 1 < v.Count && drop - 1 >= 0 && v.Digit[drop - 1] >= 5;
                for (int i = 0; up && i < DecWork; i++)
                {
                    if (buf[i] == 9) { buf[i] = 0; } else { buf[i]++; up = false; }
                }
                n++;
            }
            if (n > DecWork) n = DecWork;
            if (n < 1) n = 1;

            bool allZero = true;
            for (int i = 0; i < n; i++) if (buf[i] != 0) { allZero = false; break; }
            s.Negative = v.Negative && !allZero;
            s.Overflow = false;
            for (int i = cap; i < n; i++) if (buf[i] != 0) { s.Overflow = true; break; }
            s.Zero = true;
            Array.Clear(s.Digit, 0, s.Digit.Length);
            for (int i = 0; i < cap && i < DecCapacity; i++)
            {
                s.Digit[i] = buf[i];
                if (buf[i] != 0) s.Zero = false;
            }
        }

        private bool DecStorePacked(in DecDesc dest, Dec v, bool round,
                                    out bool overflow, out bool zero, out bool negative)
        {
            overflow = zero = negative = false;
            int cap = dest.Fw - 1;
            DecStored s = new DecStored();
            DecFit(v, dest.Sc, round, cap, s);

            // "If bit 26 in the descriptor of the <dest> operand is set, the value is stored with
            // a sign code equal to 1111"; results otherwise use 1100 for plus and 1101 for minus.
            bool unsignedDest = (dest.Sgn & 0x04) != 0;
            byte sign = unsignedDest ? (byte)0x0F : (s.Negative ? (byte)0x0D : (byte)0x0C);

            int bytes = (dest.Fw + 1) / 2;
            int total = bytes * 2;
            byte[] nib = new byte[DecWork];
            nib[total - 1] = sign;
            for (int i = 0; i < cap; i++)
            {
                int at = total - 2 - i;
                if (at >= 0) nib[at] = s.Digit[i];
            }
            for (int i = 0; i < bytes; i++)
            {
                DecWriteByte(dest, i, (byte)((nib[2 * i] << 4) | nib[2 * i + 1]));
                if (DecFaulted()) return false;
            }
            overflow = s.Overflow;
            zero = s.Zero;
            // Not in the manual: S for an unsigned destination. The stored value has no sign, so
            // S is left clear.
            negative = !s.Zero && s.Negative && !unsignedDest;
            return true;
        }

        private bool DecStoreAscii(in DecDesc dest, Dec v, bool round,
                                   out bool overflow, out bool zero, out bool negative)
        {
            overflow = zero = negative = false;
            int fw = dest.Fw;
            bool separate = dest.Sgn == DecSeparateTrailing || dest.Sgn == DecSeparateLeading;
            int cap = separate ? fw - 1 : fw;
            DecStored s = new DecStored();
            DecFit(v, dest.Sc, round, cap, s);
            bool signless = dest.Sgn == DecUnsigned;

            // Digits, most significant first, "extended with leading ASCII zeros", parity zero.
            byte[] outb = new byte[DecWork];
            int lo = dest.Sgn == DecSeparateLeading ? 1 : 0;
            for (int i = 0; i < cap; i++)
            {
                int at = lo + cap - 1 - i;
                if (at >= 0 && at < DecWork) outb[at] = (byte)(0x30 + s.Digit[i]);
            }
            // Not in the manual: which of the two plus codes a separate sign uses. 053B is used.
            byte signByte = s.Negative ? (byte)0x2D : (byte)0x2B;
            switch (dest.Sgn)
            {
                case DecSeparateTrailing: outb[fw - 1] = signByte; break;
                case DecSeparateLeading: outb[0] = signByte; break;
                case DecEmbeddedTrailing:
                case DecEmbeddedLeading:
                {
                    int at = dest.Sgn == DecEmbeddedTrailing ? fw - 1 : 0;
                    byte d = (byte)(outb[at] - 0x30);
                    if (s.Negative) outb[at] = d == 0 ? (byte)0x7D : (byte)(0x49 + d);
                    else outb[at] = d == 0 ? (byte)0x7B : (byte)(0x40 + d);
                    break;
                }
                default:
                    break;
            }
            for (int i = 0; i < fw; i++)
            {
                DecWriteByte(dest, i, outb[i]);
                if (DecFaulted()) return false;
            }
            overflow = s.Overflow;
            zero = s.Zero;
            negative = !s.Zero && s.Negative && !signless;
            return true;
        }

        /// <summary>
        /// "The fractional part of the source is lost; no rounding is performed ... on integer
        /// overflow the result is the least significant 32 bits of the binary result."
        /// </summary>
        private static bool DecToInt32(Dec v, bool sumIsTestedBeforeTheSign, out uint result)
        {
            uint low = 0;
            ulong mag = 0;
            bool big = false;
            int top = v.Count - 1;
            int bottom = v.Sc > 0 ? v.Sc : 0;
            int zeros = v.Sc < 0 ? -v.Sc : 0;
            for (int i = top; i >= bottom; i--)
            {
                low = low * 10u + v.Digit[i];
                if (!big) { mag = mag * 10u + v.Digit[i]; if (mag > (1UL << 33)) big = true; }
            }
            for (int i = 0; i < zeros; i++)
            {
                low *= 10u;
                if (!big) { mag *= 10u; if (mag > (1UL << 33)) big = true; }
            }
            // The ND-500 builds the number as a positive sum and tests that sum for overflow (007253B; 007307B sets K, 005220B sets O);
            // only then 007255B turns the sign. So -2147483648 comes out as the right word, with O and K. The manual (17.9) does not
            // say so. The words of the ND-5000 for this have not been read: there the range is that of a 32 bit number.
            ulong largestNegative = sumIsTestedBeforeTheSign ? 0x7FFFFFFFUL : 0x80000000UL;
            bool overflow = big || (v.Negative ? mag > largestNegative : mag > 0x7FFFFFFFUL);
            result = v.Negative ? 0u - low : low;
            return overflow;
        }

        /// <summary>
        /// Z and S come from the stored value; C and O are not named and are reset; K is set by a
        /// BCD overflow or an invalid operation. Not in the manual: Z and S after an invalid
        /// operation, when nothing is stored - they are left clear.
        /// </summary>
        private void DecFinish(bool invalid, bool overflow, bool zero, bool negative)
        {
            regs.ST.Z = false;
            regs.ST.S = false;
            regs.ST.C = false;
            regs.ST.O = false;
            regs.ST.K = false;
            if (!invalid)
            {
                if (zero) regs.ST.Z = true;
                else if (negative) regs.ST.S = true;
            }
            if (invalid || overflow) regs.ST.K = true;
            if (overflow)
            {
                cpu.TrapBcdOverflow(regs.PC, "decimal overflow");
            }
            if (invalid)
            {
                cpu.TrapInvalidOperation(regs.PC, "decimal invalid operand");
            }
        }

        private bool DecOperands(int count, DecDesc[] desc)
        {
            var fi = regs.fetchedInstruction;
            if (fi.OperandCount != count)
            {
                cpu.TrapIllegalOperand(regs.PC, "decimal instruction operand count");
                return false;
            }
            for (int i = 0; i < count; i++)
            {
                if (!DecLoadDesc(fi.Operands[i].EffectiveAddress, out desc[i])) return false;
                desc[i].InAlternativeDomain = (fi.Operands[i].Prefix & OperandPrefix.ALT) != 0;
            }
            return true;
        }

        private void DecExecuteArith(DecOp op, bool round)
        {
            DecDesc[] d = new DecDesc[3];
            if (!DecOperands(3, d)) return;
            Dec a = new Dec(), b = new Dec(), r = new Dec();
            DecRead ra = DecReadPacked(d[0], a);
            if (ra == DecRead.Fault) return;
            DecRead rb = DecReadPacked(d[1], b);
            if (rb == DecRead.Fault) return;

            bool invalid = ra != DecRead.Ok || rb != DecRead.Ok;
            if (op == DecOp.Mul)
            {
                // "For PMPY and PMPYR, an operand with an invalid digit times zero gives the
                // result 0, not an invalid operation."
                if ((ra == DecRead.Ok && DecIsZero(a)) || (rb == DecRead.Ok && DecIsZero(b)))
                {
                    invalid = false;
                }
                DecMul(a, b, r);
            }
            else
            {
                if (!DecScaleDifferenceOk(d[0], d[1])) invalid = true;
                DecAdd(a, b, op == DecOp.Sub, r);
            }
            bool overflow = false, zero = false, negative = false;
            if (!invalid && !DecStorePacked(d[2], r, round, out overflow, out zero, out negative))
            {
                return;
            }
            DecFinish(invalid, overflow, zero, negative);
        }

        private void DecExecuteCompare()
        {
            DecDesc[] d = new DecDesc[2];
            if (!DecOperands(2, d)) return;
            Dec a = new Dec(), b = new Dec();
            DecRead ra = DecReadPacked(d[0], a);
            if (ra == DecRead.Fault) return;
            DecRead rb = DecReadPacked(d[1], b);
            if (rb == DecRead.Fault) return;
            bool invalid = ra != DecRead.Ok || rb != DecRead.Ok || !DecScaleDifferenceOk(d[0], d[1]);
            int c = DecCompare(a, b);
            DecFinish(invalid, false, c == 0, c < 0);
        }

        private void DecExecuteConvert(bool sourceAscii, bool destAscii, bool round)
        {
            DecDesc[] d = new DecDesc[2];
            if (!DecOperands(2, d)) return;
            Dec v = new Dec();
            DecRead rv = sourceAscii ? DecReadAscii(d[0], v) : DecReadPacked(d[0], v);
            if (rv == DecRead.Fault) return;
            bool invalid = rv != DecRead.Ok || (destAscii && d[1].Sgn > DecUnsigned);
            bool overflow = false, zero = false, negative = false;
            if (!invalid)
            {
                bool ok = destAscii ? DecStoreAscii(d[1], v, round, out overflow, out zero, out negative)
                                    : DecStorePacked(d[1], v, round, out overflow, out zero, out negative);
                if (!ok) return;
            }
            DecFinish(invalid, overflow, zero, negative);
        }

        private void DecExecutePwconv()
        {
            DecDesc[] d = new DecDesc[1];
            if (!DecOperands(1, d)) return;
            Dec v = new Dec();
            DecRead rv = DecReadPacked(d[0], v);
            if (rv == DecRead.Fault) return;
            bool invalid = rv != DecRead.Ok;
            uint value = 0;
            bool overflow = false;
            if (!invalid)
            {
                overflow = DecToInt32(v, cpu.Generation == Servicer.Nd500Generation.ND500, out value);
                WriteIntegerRegister(regs.fetchedInstruction.TargetRegister, value);
            }
            regs.ST.Z = false;
            regs.ST.S = false;
            regs.ST.C = false;
            regs.ST.O = false;
            regs.ST.K = false;
            if (!invalid)
            {
                if (value == 0) regs.ST.Z = true;
                if ((value & 0x80000000u) != 0) regs.ST.S = true;
            }
            if (overflow) { regs.ST.O = true; regs.ST.K = true; }
            if (invalid) regs.ST.K = true;
            if (overflow) cpu.TrapIntegerOverflow(regs.PC, "PWCONV integer overflow");
            if (invalid) cpu.TrapInvalidOperation(regs.PC, "PWCONV invalid operand");
        }

        private void DecExecuteWpconv()
        {
            DecDesc[] d = new DecDesc[1];
            if (!DecOperands(1, d)) return;
            Dec v = new Dec();
            DecFromInt32((int)ReadIntegerRegister(regs.fetchedInstruction.TargetRegister), v);
            // "If the scaling factor of the destination is negative, the least significant digits
            // are lost" - no rounding.
            if (!DecStorePacked(d[0], v, false, out bool overflow, out bool zero, out bool negative))
            {
                return;
            }
            DecFinish(false, overflow, zero, negative);
        }
    }
}
