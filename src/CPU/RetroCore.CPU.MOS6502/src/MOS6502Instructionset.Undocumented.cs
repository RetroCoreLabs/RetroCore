//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.CPU.MOS6502
{
    /// <summary>
    /// Undocumented / illegal NMOS 6502 opcodes — all 81 entries ported verbatim from
    /// the legacy <c>Emulated.HW\MOS\CPU\MOS6502\Instructions.cs</c> block that was
    /// gated behind <c>#if _implement_undocumented_instructions_</c>. These opcodes
    /// are valid only on the NMOS variant; the 65C02 replaces each of them with an
    /// explicit NOP of the same size (the dispatch table builder remaps them there).
    ///
    /// <para>Reference material:</para>
    /// <list type="bullet">
    ///   <item><description>http://www.ffd2.com/fridge/docs/6502-NMOS.extra.opcodes</description></item>
    ///   <item><description>http://www.oxyron.de/html/opcodes02.html</description></item>
    ///   <item><description>http://visual6502.org/wiki/index.php?title=6502_Opcode_8B_(XAA,_ANE) — for the highly unstable ANE / LXA / SHA / SHX / SHY / TAS class.</description></item>
    /// </list>
    ///
    /// <para><b>Stability</b>: <c>ANE</c>, <c>LAX_unstable</c> (LXA), <c>SHA</c>,
    /// <c>SHX</c>, <c>SHY</c>, <c>TAS</c> are temperature-/chip-dependent on real
    /// silicon. The legacy port picks <c>$EE</c> as the "magic constant" for ANE / LXA
    /// and implements the high-byte+1 store variants deterministically so tests have
    /// a fixed reference.</para>
    /// </summary>
    public partial class MOS6502Instructionset
    {
        // ── Combinations of two operations with the same addressing mode ─────

        /// <summary>
        /// SLO (ASO) — Shift Left OR. <c>{adr} = {adr} * 2; A = A OR {adr}</c>.
        /// Flags N / Z / C may update.
        /// </summary>
        internal void SLO()
        {
            WriteBack();   // the value read is written back first, as in ASL and INC
            byte calculated = _regs.FetchedValue;
            _regs.State.C = (calculated & 0x80) != 0;
            calculated <<= 1;
            SetA(_regs.State.A | calculated);
            store(calculated);
        }

        /// <summary>RLA — ROL + AND. <c>{adr} = rol {adr}; A = A AND {adr}</c>. Flags N / Z / C may update.</summary>
        internal void RLA()
        {
            WriteBack();   // the value read is written back first, as in ASL and INC
            ushort calculated = (ushort)((_regs.FetchedValue << 1) | (_regs.State.C ? 1 : 0));
            SetA(_regs.State.A & calculated);
            _regs.State.C = (calculated & 0x100) != 0;
            store((byte)calculated);
        }

        /// <summary>SRE (LSE) — LSR + EOR. <c>{adr} = LSR {adr}; A = A EOR {adr}</c>.</summary>
        internal void SRE()
        {
            WriteBack();   // the value read is written back first, as in ASL and INC
            _regs.State.C = (_regs.FetchedValue & 0x1) != 0;
            byte calculated = (byte)(_regs.FetchedValue >> 1);
            SetA(_regs.State.A ^ calculated);
            store(calculated);
        }

        /// <summary>RRA — ROR + ADC. Decimal-mode ADC applies via the shared <see cref="ADC"/> handler.</summary>
        internal void RRA()
        {
            WriteBack();   // the value read is written back first, as in ASL and INC
            byte calculated = (byte)(_regs.FetchedValue >> 1);
            if (_regs.State.C) calculated |= 0x80;
            _regs.State.C = (_regs.FetchedValue & 0x1) != 0;

            _regs.FetchedValue = calculated;
            ADC();

            store(calculated);
        }

        /// <summary>DCP (DCM) — DEC + CMP. <c>{adr} = {adr} - 1; A cmp {adr}</c>.</summary>
        internal void DCP()
        {
            WriteBack();   // the value read is written back first, as in ASL and INC
            byte calculated = (byte)(_regs.FetchedValue - 1);
            _regs.FetchedValue = calculated;
            CMP();
            store(calculated);
        }

        /// <summary>ISC (ISB / INS) — INC + SBC.</summary>
        internal void ISC()
        {
            WriteBack();   // the value read is written back first, as in ASL and INC
            byte calculated = (byte)(_regs.FetchedValue + 1);
            _regs.FetchedValue = calculated;
            SBC();
            store(calculated);
        }

        // ── Combinations of an immediate and an implied command ──────────────

        /// <summary>
        /// ANC — AND #imm + put bit 7 of A into C. Equivalent to <c>AND #imm</c>
        /// followed by either <c>ASL A</c> or <c>ROL A</c> (the carry bit matches the
        /// N flag after the AND).
        /// </summary>
        internal void ANC()
        {
            byte calculated = (byte)(_regs.FetchedValue & _regs.State.A);
            SetA(calculated);
            _regs.State.C = _regs.State.N;
        }

        /// <summary>ALR (ASR) — AND #imm + LSR. <c>A = (A AND #imm) / 2</c>.</summary>
        internal void ALR()
        {
            byte calculated = (byte)(_regs.FetchedValue & _regs.State.A);
            _regs.State.C = (calculated & 0x1) != 0;
            calculated = (byte)(calculated >> 1);
            SetA(calculated);
        }

        /// <summary>
        /// ARR: AND #imm, then ROR A, with C and V from the adder. The adder's decimal correction works
        /// on the result when D is set.
        /// </summary>
        /// <remarks>
        /// From the text of "64doc" (J. Sonninen, J. Valta, J. West, M. Makela), "$6B ARR":
        /// <para> - Binary mode: N and Z follow the result, C is its bit 6, V is bit 6 XOR bit 5.</para>
        /// <para> - Decimal mode: N and Z follow the result before the correction (N is the old carry), V
        /// tells whether bit 6 changed in the rotate. Each digit is corrected by itself: 6 is added to a
        /// digit of the rotated value when that digit of the masked value is 5 or more. Nothing is
        /// carried from the low digit to the high one. C is set when the high digit was corrected.</para>
        /// </remarks>
        internal void ARR()
        {
            int masked = _regs.State.A & _regs.FetchedValue;
            int rotated = (masked >> 1) | (_regs.State.C ? 0x80 : 0);
            SetA((byte)rotated);   // N and Z: in both modes those of the uncorrected result

            if (!_regs.State.D)
            {
                _regs.State.C = (rotated & 0x40) != 0;
                _regs.State.V = ((rotated ^ (rotated << 1)) & 0x40) != 0;
                return;
            }

            _regs.State.V = ((masked ^ rotated) & 0x40) != 0;

            int lowDigit = rotated & 0x0F;
            if ((masked & 0x0F) >= 0x05)
            {
                lowDigit = (lowDigit + 0x06) & 0x0F;
            }

            int highDigit = rotated & 0xF0;
            bool highCorrected = (masked & 0xF0) >= 0x50;
            if (highCorrected)
            {
                highDigit = (highDigit + 0x60) & 0xF0;
            }

            _regs.State.C = highCorrected;
            _regs.State.A = (byte)(highDigit | lowDigit);
        }

        /// <summary>
        /// ANE (XAA) — A = (A OR CONST) AND X AND #imm. Highly unstable on
        /// real silicon — CONST is chip- / temperature-dependent, see
        /// <see cref="CpuMOS6502.AneConstant"/>. Bit 0 of it drops out when RDY holds the operand
        /// fetch (the ane program of the C64 test collection, seen on a real C64).
        /// </summary>
        internal void ANE()
        {
            int constant = _cpu.LastReadWasHeld ? _cpu.AneConstant & 0xEE : _cpu.AneConstant;
            SetA((_regs.State.A | constant) & _regs.State.X & _regs.FetchedValue);
        }

        /// <summary>LAX — <c>A = X = {adr}</c>. Combines LDA + TAX.</summary>
        internal void LAX()
        {
            _regs.State.X = _regs.FetchedValue;
            SetA(_regs.FetchedValue);
        }

        /// <summary>
        /// LAX_unstable (LXA / ATX / OAL / ANX) — A = X = (A OR CONST) AND #imm.
        /// Opcode $AB. Unstable; CONST = $EE per legacy.
        /// </summary>
        internal void LAX_unstable()
        {
            const byte CONST = 0xEE;
            _regs.State.X = (byte)((_regs.State.A | CONST) & _regs.FetchedValue);
            SetA(_regs.State.X);
        }

        /// <summary>SAX (AXS / AAX) — <c>{adr} = A AND X</c>. No flags affected.</summary>
        internal void SAX()
        {
            store((byte)(_regs.State.A & _regs.State.X));
        }

        /// <summary>
        /// SBX — <c>X = (A AND X) - #imm</c>. Flags set like CMP (N / Z / C); does NOT
        /// respect decimal mode.
        /// </summary>
        internal void SBX()
        {
            ushort calculated = (ushort)(_regs.State.A & _regs.State.X);
            calculated = (ushort)(calculated - _regs.FetchedValue);

            _regs.State.C = calculated < 0x100;
            SetX(calculated & 0xFF);
        }

        // ── Undocumented SH-family (SHA/SHX/SHY/TAS): silicon-quirk semantics ──
        //
        // Reference: "64doc" (J. Sonninen, J. Valta, J. West, M. Makela), http://www.atarihq.com/danb/files/64doc.txt,
        // "SHA"/"SHX"/"SHY"/"SHS".
        //
        // The famous "AND with H+1" instructions. Two silicon quirks must be
        // emulated to match real-hardware traces (Tom Harte SingleStepTests):
        //
        // 1. The "H" in (H+1) is the high byte of the UN-INDEXED BASE address,
        //    NOT the indexed effective address. Our EA decoder produces the
        //    post-indexed address; we recover BASE_high by subtracting the
        //    index register before extracting the high byte.
        //
        // 2. When the index causes a page-cross (low+index > 0xFF), the silicon
        //    address-bus corruption kicks in: the effective address's HIGH
        //    byte is replaced with (BASE_high & value_being_stored). Without
        //    this, the store lands at the wrong page on page-cross cases.
        //
        // No-page-cross case: target = base + index (unchanged), value = REG & (BASE_high + 1).
        // Page-cross case:    target = ((value) << 8) | low_byte_of_effective, value as above.

        /// <summary>
        /// SHA (AXA / AHX) — store A AND X AND (BASE_high + 1) at base+index;
        /// page-cross corruption applies. Used by abs,Y ($9F) and (ind),Y ($93).
        /// </summary>
        internal void SHA()
        {
            // Both SHA variants ($9F abs,Y and $93 (ind),Y) index by Y.
            ExecuteShStore((byte)(_regs.State.A & _regs.State.X), _regs.State.Y);
        }

        /// <summary>SHY (A11 / SYA / SAY) — store Y AND (BASE_high + 1); page-cross corruption applies. abs,X only ($9C).</summary>
        internal void SHY()
        {
            ExecuteShStore(_regs.State.Y, _regs.State.X);
        }

        /// <summary>SHX (A11 / SXA / XAS) — store X AND (BASE_high + 1); page-cross corruption applies. abs,Y only ($9E).</summary>
        internal void SHX()
        {
            ExecuteShStore(_regs.State.X, _regs.State.Y);
        }

        /// <summary>
        /// TAS (XAS / SHS) — SP = A AND X, then store SP AND (BASE_high + 1).
        /// No flags affected. abs,Y only ($9B). Page-cross corruption applies.
        /// </summary>
        internal void TAS()
        {
            byte ax = (byte)(_regs.State.A & _regs.State.X);
            _regs.State.SP = ax;
            ExecuteShStore(ax, _regs.State.Y);
        }

        /// <summary>
        /// Shared implementation of the silicon-quirk store for SHA/SHX/SHY/TAS.
        /// </summary>
        /// <param name="register">The register value to AND with (BASE_high+1).</param>
        /// <param name="index">The X or Y index that was added to BASE to form the effective address.</param>
        private void ExecuteShStore(byte register, byte index)
        {
            // Recover the un-indexed BASE address. AddressAbsolute = BASE + index.
            uint baseAddr = (uint)((_regs.AddressAbsolute - index) & 0xFFFF);
            byte baseHigh = (byte)((baseAddr >> 8) & 0xFF);
            byte baseLow = (byte)(baseAddr & 0xFF);

            // Value to store: register AND (BASE_high + 1).
            byte value = (byte)(register & (baseHigh + 1));

            // Page-cross detection: low byte + index > 0xFF.
            bool pageCross = (baseLow + index) > 0xFF;

            // Effective address: normally base + index. On page-cross, silicon
            // corrupts the high byte by ANDing with the stored value.
            ushort targetAddr;
            if (pageCross)
            {
                byte effLow = (byte)((baseLow + index) & 0xFF);
                byte effHigh = value; // Silicon-corrupt: high byte becomes the value
                targetAddr = (ushort)((effHigh << 8) | effLow);
            }
            else
            {
                targetAddr = (ushort)_regs.AddressAbsolute;
            }

            // When RDY holds the read before the write, the AND with the high byte is lost from the
            // value, though not from the address. Seen on real machines by the sha, shs and shxy
            // programs of the C64 test collection.
            _cpu.ReportAccess(1, targetAddr, isWrite: true);
            _cpu.WriteBus(targetAddr, _cpu.LastReadWasHeld ? register : value);
        }

        /// <summary>LAS (LAR) — <c>A = X = SP = {adr} AND SP</c>. Flags N / Z updated.</summary>
        internal void LAS()
        {
            byte res = (byte)(_regs.FetchedValue & _regs.State.SP);

            SetA(res);
            SetX(res);
            _regs.State.SP = res;

            NOP();   // legacy: re-trigger the multi-byte NOP cycle-penalty logic.
        }
    }
}
