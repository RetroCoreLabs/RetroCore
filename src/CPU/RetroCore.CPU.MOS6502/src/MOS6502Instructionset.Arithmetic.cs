//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.CPU.MOS6502
{
    /// <summary>
    /// Arithmetic + compare instruction category — <c>ADC / SBC / CMP / CPX / CPY /
    /// INC / DEC / INX / DEX / INY / DEY</c>. Decimal-mode ADC / SBC logic preserved
    /// verbatim from the legacy port; this was the most painful part of the original
    /// implementation to get right (see legacy comments referencing
    /// http://6502.org/tutorials/decimal_mode.html).
    ///
    /// <para><b>BCD-mode flag caveats from the legacy source</b> (copied verbatim so
    /// we don't lose context):</para>
    ///
    /// <para>The N, V and Z flags do not work correctly in BCD mode:</para>
    /// <list type="bullet">
    ///   <item><description>N will always carry bit 7.</description></item>
    ///   <item><description>V will always be ((U eor N) nand (U eor V)) (while U is bit 7 of operand 1, V is bit 7 of operand 2 and N is the N flag after the ADC is performed).</description></item>
    ///   <item><description>SBC is truly ADC with an inverted operand.</description></item>
    ///   <item><description>Z will be 0 when the non-BCD operation WOULD have resulted in $00, no matter what value the result of the BCD operation is.</description></item>
    /// </list>
    /// </summary>
    public partial class MOS6502Instructionset
    {
        /// <summary>
        /// ADC — Add with Carry. Adds memory operand to accumulator along with the
        /// carry bit. In decimal (D) mode interprets both operands as packed BCD.
        /// Legacy decimal-mode logic preserved byte-for-byte.
        /// </summary>
        internal void ADC()
        {
            uint calculated;
            byte penalty = 0;

            calculated = (uint)(_regs.FetchedValue + _regs.State.A + (_regs.State.C ? 1 : 0));

            _regs.State.Z = (calculated & 0xFF) == 0;   // Z reflects the non-BCD result regardless of decimal mode.

            if (_regs.State.D && _cpuLevel == CpuLevel6502.CMOS_65C02)
            {
                // 65C02 decimal ADC: N, V and Z reflect the BCD-corrected result (unlike NMOS, where
                // they follow the binary add). Algorithm per Bruce Clark (6502.org decimal-mode tutorial
                // §4); the +1 cycle for decimal mode is the documented 65C02 penalty.
                int a = _regs.State.A;
                int b = _regs.FetchedValue;
                int cin = _regs.State.C ? 1 : 0;

                int al = (a & 0x0F) + (b & 0x0F) + cin;
                if (al >= 0x0A) al = ((al + 0x06) & 0x0F) + 0x10;
                int res = (a & 0xF0) + (b & 0xF0) + al;

                // V is latched during the high-nibble add — from the intermediate, BEFORE the $A0 fix.
                _regs.State.V = (~(a ^ b) & (a ^ res) & 0x80) != 0;

                if (res >= 0xA0) res += 0x60;
                _regs.State.C = res >= 0x100;
                _regs.State.A = (byte)res;
                // N and Z come from the FINAL accumulator (verified against SingleStepTests/wdc65c02).
                _regs.State.N = ((byte)res & 0x80) != 0;
                _regs.State.Z = (byte)res == 0;

                penalty = 1;
            }
            else if (_regs.State.D)
            {
                byte decimalOne = (byte)((_regs.State.A & 0xF) + (_regs.FetchedValue & 0xF) + (_regs.State.C ? 1 : 0));
                byte decimalTen = (byte)((_regs.State.A >> 4) + (_regs.FetchedValue >> 4));

                if (decimalOne > 9)
                {
                    decimalOne -= 10;
                    decimalOne &= 0x0F;
                    decimalTen += 1;
                }

                _regs.State.N = (decimalTen & 8) != 0;
                _regs.State.V = ((_regs.State.A ^ _regs.FetchedValue) & 0x80) == 0
                                && ((_regs.State.A ^ (decimalTen << 4)) & 0x80) != 0;

                _regs.State.C = false;
                if (decimalTen > 9)
                {
                    _regs.State.C = true;
                    decimalTen -= 10;
                    decimalTen &= 0xF;
                }

                _regs.State.A = (byte)((decimalTen << 4) | (decimalOne & 0xF));

                // The NMOS 6502 does decimal mode in the same cycles as binary: no penalty.
            }
            else
            {
                _regs.State.V = ((_regs.State.A ^ _regs.FetchedValue) & 0x80) == 0
                                && ((_regs.State.A ^ calculated) & 0x80) != 0;
                _regs.State.C = calculated > 0xFF;
                _regs.State.N = (calculated & 0x80) != 0;
                _regs.State.A = (byte)calculated;
            }

            // Only the 65C02's decimal mode costs a cycle (penalty above); the table holds the rest.
            _regs.State.Cycles += penalty;
        }

        /// <summary>
        /// SBC — Subtract with Carry. Subtracts memory operand from accumulator along
        /// with the inverted carry bit. Decimal-mode handling preserved verbatim from
        /// the legacy port. All flags except V follow the non-BCD calculation.
        /// </summary>
        internal void SBC()
        {
            int origA = _regs.State.A;
            int operand = _regs.FetchedValue;
            uint calculated = (uint)(origA - operand - (_regs.State.C ? 0 : 1));

            if (_regs.State.D && _cpuLevel == CpuLevel6502.CMOS_65C02)
            {
                // 65C02 decimal SBC = binary subtract, then decimal-adjust each nibble that BORROWED
                // (subtract $06 if the low nibble borrowed, $60 if the high nibble borrowed). This is
                // the silicon behaviour and is correct even for invalid-BCD operands — verified against
                // every SingleStepTests/wdc65c02 vector. N and Z reflect the adjusted result; C and V
                // still come from the binary subtraction (handled below).
                int borrowIn = _regs.State.C ? 0 : 1;
                int t = origA - operand - borrowIn;
                int adjusted = t;
                if (((origA & 0x0F) - (operand & 0x0F) - borrowIn) < 0) adjusted -= 0x06;  // low nibble borrowed
                if (t < 0) adjusted -= 0x60;                                               // high nibble borrowed

                byte result = (byte)adjusted;
                _regs.State.A = result;
                _regs.State.N = (result & 0x80) != 0;
                _regs.State.Z = result == 0;
            }
            else if (_regs.State.D)
            {
                byte decimalOne = (byte)((origA & 0x0F) - (operand & 0x0F) - (_regs.State.C ? 0 : 1));
                byte decimalTen = (byte)((origA >> 4) - (operand >> 4));

                if ((decimalOne & 0x10) != 0)
                {
                    decimalOne = (byte)((decimalOne - 6) & 0x0F);
                    decimalTen--;
                }

                if ((decimalTen & 0x10) != 0)
                {
                    decimalTen = (byte)((decimalTen - 6) & 0x0F);
                }

                _regs.State.A = (byte)((decimalTen << 4) | (decimalOne & 0x0F));
                // NMOS: N / Z follow the binary subtraction (the documented "broken in BCD" behaviour).
                _regs.State.N = (calculated & 0x80) != 0;
                _regs.State.Z = (calculated & 0xFF) == 0;
            }
            else
            {
                _regs.State.A = (byte)calculated;
                _regs.State.N = (calculated & 0x80) != 0;
                _regs.State.Z = (calculated & 0xFF) == 0;
            }

            // C and V always follow the binary subtraction (both NMOS and 65C02).
            _regs.State.C = (calculated & 0x100) == 0;
            _regs.State.V = (((origA ^ (int)calculated) & 0x80) != 0)
                            && (((origA ^ operand) & 0x80) != 0);

            // The 65C02 spends one more cycle in decimal mode, as for ADC; the NMOS 6502 does not.
            if (_regs.State.D && _cpuLevel == CpuLevel6502.CMOS_65C02)
            {
                _regs.State.Cycles += 1;
            }
        }

        /// <summary>CMP — Compare accumulator with memory; Z / C / N flags updated, A unchanged.</summary>
        internal void CMP()
        {
            byte calculated = (byte)(_regs.State.A - _regs.FetchedValue);
            _regs.State.C = _regs.State.A >= _regs.FetchedValue;
            _regs.State.Z = calculated == 0;
            _regs.State.N = (calculated & 0x80) != 0;
            // No cycle is added here: the table holds the full count and the addressing mode adds
            // the page-cross cycle (checked against SingleStepTests/65x02, 2026-11-01).
        }

        /// <summary>CPX — Compare X register with memory; Z / C / N flags updated.</summary>
        internal void CPX()
        {
            byte calculated = (byte)(_regs.State.X - _regs.FetchedValue);
            _regs.State.C = _regs.State.X >= _regs.FetchedValue;
            _regs.State.Z = calculated == 0;
            _regs.State.N = (calculated & 0x80) != 0;
        }

        /// <summary>CPY — Compare Y register with memory; Z / C / N flags updated.</summary>
        internal void CPY()
        {
            byte calculated = (byte)(_regs.State.Y - _regs.FetchedValue);
            _regs.State.C = _regs.State.Y >= _regs.FetchedValue;
            _regs.State.Z = calculated == 0;
            _regs.State.N = (calculated & 0x80) != 0;
        }

        /// <summary>
        /// DEC — Decrement memory. Pre-writes the read byte back to memory before the
        /// decrement (matters for IO devices — verified against the visual6502 netlist
        /// simulator).
        /// </summary>
        internal void DEC()
        {
            byte calculated = (byte)(_regs.FetchedValue - 1);
            store(_regs.FetchedValue);   // legacy bugfix: write the read byte back first for IO side-effects.
            store(calculated);

            _regs.State.Z = calculated == 0;
            _regs.State.N = (calculated & 0x80) != 0;
        }

        /// <summary>INC — Increment memory. Same pre-write-back behaviour as DEC.</summary>
        internal void INC()
        {
            byte calculated = (byte)(_regs.FetchedValue + 1);
            store(_regs.FetchedValue);   // legacy bugfix: write the read byte back first for IO side-effects.
            store(calculated);

            _regs.State.Z = calculated == 0;
            _regs.State.N = (calculated & 0x80) != 0;
        }

        /// <summary>INX — Increment X register.</summary>
        internal void INX()
        {
            SetX(_regs.State.X + 1);
        }

        /// <summary>DEX — Decrement X register.</summary>
        internal void DEX()
        {
            SetX(_regs.State.X - 1);
        }

        /// <summary>INY — Increment Y register.</summary>
        internal void INY()
        {
            SetY(_regs.State.Y + 1);
        }

        /// <summary>DEY — Decrement Y register.</summary>
        internal void DEY()
        {
            SetY(_regs.State.Y - 1);
        }
    }
}
