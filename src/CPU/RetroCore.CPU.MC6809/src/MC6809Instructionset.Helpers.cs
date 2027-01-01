//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Runtime.CompilerServices;
using RetroCore.Common;

namespace RetroCore.CPU.MC6809
{
    /// <summary>
    /// Helper methods used by the instruction handlers — stack push/pull,
    /// flag set/clear/test, sign-extension, effective-address computation,
    /// fetch/store through the bus. Not on the public API surface; these
    /// stay <c>internal</c> so the CPU package exposes only the handler
    /// mnemonics and the dispatch tables.
    /// </summary>
    public partial class MC6809Instructionset
    {
        /// <summary>Which stack is targeted by a PSH / PUL operation.</summary>
        public enum Stack
        {
            /// <summary>System (hardware) stack (S register).</summary>
            SystemStack,

            /// <summary>User (software) stack (U register).</summary>
            UserStack,
        }

        /// <summary>6809 interrupt / exception vector addresses.</summary>
        public enum InterruptVectors : ushort
        {
            /// <summary>Reset vector (0xFFFE).</summary>
            RESET = 0xFFFE,
            /// <summary>Non-maskable interrupt vector (0xFFFC).</summary>
            NMI = 0xFFFC,
            /// <summary>Software interrupt vector (0xFFFA).</summary>
            SWI = 0xFFFA,
            /// <summary>Maskable interrupt vector (0xFFF8).</summary>
            IRQ = 0xFFF8,
            /// <summary>Fast interrupt vector (0xFFF6).</summary>
            FIRQ = 0xFFF6,
            /// <summary>Software interrupt 2 vector (0xFFF4).</summary>
            SWI2 = 0xFFF4,
            /// <summary>Software interrupt 3 vector (0xFFF2).</summary>
            SWI3 = 0xFFF2,
        }

        // Pages with A-, D- or 1- are of Motorola's MC6809-MC6809E Microprocessor Programming Manual, M6809PM(AD), 1981.

        // ── Addition and subtraction ─────────────────────────────────────────

        private const uint ByteSign = 0x80;
        private const uint WordSign = 0x8000;

        /// <summary>
        /// C as the number that ADC adds, SBC subtracts and the rotates shift in.
        /// </summary>
        private uint CarryIn => (uint)(_regs.State.CC & CCFlags.C);

        /// <summary>
        /// left + right + carry with N, Z, V and C, for 8 and for 16 bits.
        /// </summary>
        /// <param name="left">
        /// The register.
        /// </param>
        /// <param name="right">
        /// The operand.
        /// </param>
        /// <param name="carry">
        /// 1 to add one more, else 0.
        /// </param>
        /// <param name="sign">
        /// The top bit: <see cref="ByteSign"/> or <see cref="WordSign"/>.
        /// </param>
        /// <returns>
        /// The sum; the bits above the top bit are for the caller to drop.
        /// </returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private uint Add(uint left, uint right, uint carry, uint sign)
        {
            uint sum = left + right + carry;

            // Two numbers of the same sign cannot have a sum of the other sign: then the signed result did not fit.
            uint overflow = ~(left ^ right) & (left ^ sum) & sign;
            SetArithmeticFlags(sum, overflow, sign);
            return sum;
        }

        /// <summary>
        /// left - right - borrow with N, Z, V and C, for 8 and for 16 bits.
        /// </summary>
        /// <param name="left">
        /// The register.
        /// </param>
        /// <param name="right">
        /// The operand.
        /// </param>
        /// <param name="borrow">
        /// 1 to subtract one more, else 0.
        /// </param>
        /// <param name="sign">
        /// The top bit: <see cref="ByteSign"/> or <see cref="WordSign"/>.
        /// </param>
        /// <returns>
        /// The difference; the bits above the top bit are for the caller to drop.
        /// </returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private uint Subtract(uint left, uint right, uint borrow, uint sign)
        {
            // Below zero every bit above the top bit becomes 1, so the bit next to it is the borrow. C is that borrow,
            // the inverse of the carry of an adder (A-65).
            uint difference = left - right - borrow;

            // Numbers of different signs: the difference must have the sign of the first, else it did not fit.
            uint overflow = (left ^ right) & (left ^ difference) & sign;
            SetArithmeticFlags(difference, overflow, sign);
            return difference;
        }

        /// <summary>
        /// N, Z, V and C of an addition or a subtraction (page 1-5). The other flags stay.
        /// </summary>
        /// <param name="result">
        /// The result with its carry or borrow in the bit above the top bit.
        /// </param>
        /// <param name="overflow">
        /// Not 0 when the signed result did not fit.
        /// </param>
        /// <param name="sign">
        /// The top bit of the result.
        /// </param>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private void SetArithmeticFlags(uint result, uint overflow, uint sign)
        {
            uint carryBit = sign << 1;
            CCFlags flags = _regs.State.CC & ~(CCFlags.N | CCFlags.Z | CCFlags.V | CCFlags.C);
            if ((result & sign) != 0) flags |= CCFlags.N;
            if ((result & (carryBit - 1)) == 0) flags |= CCFlags.Z;
            if (overflow != 0) flags |= CCFlags.V;
            if ((result & carryBit) != 0) flags |= CCFlags.C;
            _regs.State.CC = flags;
        }

        /// <summary>
        /// An 8-bit addition. It is the only kind that sets H, for DAA (page 1-5).
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private byte Add8(byte left, byte right, uint carry)
        {
            SetFlag(CCFlags.H, (left & 0x0Fu) + (right & 0x0Fu) + carry > 0x0F);
            return (byte)Add(left, right, carry, ByteSign);
        }

        /// <summary>
        /// A 16-bit addition. H is not affected (A-6).
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private ushort Add16(ushort left, ushort right) => (ushort)Add(left, right, 0, WordSign);

        /// <summary>
        /// An 8-bit subtraction; a compare drops the result. The manual calls H undefined (A-65); it stays as it was.
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private byte Subtract8(byte left, byte right, uint borrow) => (byte)Subtract(left, right, borrow, ByteSign);

        /// <summary>
        /// A 16-bit subtraction; a compare drops the result. H is not affected (A-66).
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private ushort Subtract16(ushort left, ushort right) => (ushort)Subtract(left, right, 0, WordSign);

        // ── The other work on one byte ───────────────────────────────────────

        /// <summary>
        /// Flags of AND, BIT, EOR, OR and TST: N and Z from the result, V cleared, H and C not affected.
        /// </summary>
        /// <param name="result">
        /// The result in the low 8 bits.
        /// </param>
        /// <returns>
        /// The low 8 bits.
        /// </returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private byte Logic(int result)
        {
            byte value = (byte)result;
            ClearFlag(CCFlags.V);
            SetNZ(value);
            return value;
        }

        /// <summary>
        /// CLR: the value 0, with Z set and N, V and C cleared (A-31).
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private byte Clear()
        {
            ClearFlag(CCFlags.C);
            return Logic(0);
        }

        /// <summary>
        /// COM: every bit turned over. C is always set (A-34).
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private byte Complement(byte operand)
        {
            SetFlag(CCFlags.C, true);
            return Logic(~operand);
        }

        /// <summary>
        /// INC: V when $7F becomes $80. C is not affected, so that a loop can count between two ADC (A-40).
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private byte Increment(byte operand)
        {
            byte result = (byte)(operand + 1);
            SetFlag(CCFlags.V, operand == 0x7F);
            SetNZ(result);
            return result;
        }

        /// <summary>
        /// DEC: V when $80 becomes $7F. C is not affected, as for INC (A-37).
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private byte Decrement(byte operand)
        {
            byte result = (byte)(operand - 1);
            SetFlag(CCFlags.V, operand == 0x80);
            SetNZ(result);
            return result;
        }

        /// <summary>
        /// ASL, LSL and ROL: C takes bit 7, V is bit 7 exclusive-or bit 6 of the operand (A-46, A-57).
        /// </summary>
        /// <param name="operand">
        /// The byte to shift.
        /// </param>
        /// <param name="bit0">
        /// What comes in at the right: 0 or 1.
        /// </param>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private byte ShiftLeft(byte operand, int bit0)
        {
            byte result = (byte)((operand << 1) | bit0);
            SetFlag(CCFlags.C, (operand & 0x80) != 0);
            SetFlag(CCFlags.V, ((operand ^ result) & 0x80) != 0);   // bit 6 is now bit 7
            SetNZ(result);
            return result;
        }

        /// <summary>
        /// ASR, LSR and ROR: C takes bit 0, V is not affected (A-10, A-47, A-58).
        /// </summary>
        /// <param name="operand">
        /// The byte to shift.
        /// </param>
        /// <param name="bit7">
        /// What comes in at the left: 0 or $80.
        /// </param>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private byte ShiftRight(byte operand, int bit7)
        {
            byte result = (byte)((operand >> 1) | bit7);
            SetFlag(CCFlags.C, (operand & 0x01) != 0);
            SetNZ(result);
            return result;
        }

        // ── Flags ────────────────────────────────────────────────────────────


        // ── Flag helpers ──────────────────────────────────────────────────────

        /// <summary>Set or clear a specific condition-code flag.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal void SetFlag(CCFlags flag, bool value)
        {
            if (value) _regs.State.CC |= flag;
            else _regs.State.CC &= ~flag;
        }

        /// <summary>True when the specified CC bit is set.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal bool CheckFlag(CCFlags flag) => (_regs.State.CC & flag) != 0;

        /// <summary>Clear a CC bit.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal void ClearFlag(CCFlags flag) => _regs.State.CC &= ~flag;

        /// <summary>Set the N and Z flags based on an 8-bit result (V is cleared / preserved per the caller).</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal void SetNZ(byte b)
        {
            if ((b & 0x80) != 0) _regs.State.CC |= CCFlags.N; else _regs.State.CC &= ~CCFlags.N;
            if (b == 0) _regs.State.CC |= CCFlags.Z; else _regs.State.CC &= ~CCFlags.Z;
        }

        /// <summary>Set the N and Z flags based on a 16-bit result.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal void SetNZW(ushort w)
        {
            if ((w & 0x8000) != 0) _regs.State.CC |= CCFlags.N; else _regs.State.CC &= ~CCFlags.N;
            if (w == 0) _regs.State.CC |= CCFlags.Z; else _regs.State.CC &= ~CCFlags.Z;
        }

        // ── Stack push / pull ────────────────────────────────────────────────

        /// <summary>Push an 8-bit value onto the chosen stack — pre-decrement the pointer, write byte.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal void StackPushByte(Stack stack, byte val)
        {
            if (stack == Stack.SystemStack)
                _bus.WriteMemory(--_regs.State.S, val);
            else
                _bus.WriteMemory(--_regs.State.U, val);
        }

        /// <summary>Push a 16-bit word onto the chosen stack. Pushed low byte first, then high byte (so word appears big-endian when read back).</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal void StackPushWord(Stack stack, ushort val)
        {
            if (stack == Stack.SystemStack)
            {
                _bus.WriteMemory(--_regs.State.S, (byte)val);
                _bus.WriteMemory(--_regs.State.S, (byte)(val >> 8));
            }
            else
            {
                _bus.WriteMemory(--_regs.State.U, (byte)val);
                _bus.WriteMemory(--_regs.State.U, (byte)(val >> 8));
            }
        }

        /// <summary>Pull an 8-bit value off the chosen stack — read byte, post-increment the pointer.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal byte StackPullByte(Stack stack)
        {
            if (stack == Stack.SystemStack)
                return _bus.ReadMemory(_regs.State.S++);
            return _bus.ReadMemory(_regs.State.U++);
        }

        /// <summary>Pull a 16-bit word off the chosen stack. Reads high byte first, then low byte.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal ushort StackPullWord(Stack stack)
        {
            if (stack == Stack.SystemStack)
            {
                ushort retval = (ushort)(_bus.ReadMemory(_regs.State.S++) << 8);
                retval += _bus.ReadMemory(_regs.State.S++);
                return retval;
            }
            else
            {
                ushort retval = (ushort)(_bus.ReadMemory(_regs.State.U++) << 8);
                retval += _bus.ReadMemory(_regs.State.U++);
                return retval;
            }
        }

        // ── Effective-address computation ────────────────────────────────────

        /// <summary>
        /// Compute the effective address for the current fetched instruction
        /// at dispatch time. Uses the decoded post-byte / offset fields from
        /// <see cref="MC6809FetchedInstruction"/>. For indexed modes applies
        /// auto-increment and pre-decrement to the underlying register.
        /// </summary>
        internal ushort GetEffectiveAddress()
        {
            MC6809FetchedInstruction di = _regs.fetchedInstructionRef!;
            MC6809AddressingMode mode = di.Instruction!.AddressingMode;

            switch (mode)
            {
                case MC6809AddressingMode.Inherent:
                case MC6809AddressingMode.Immediate:
                case MC6809AddressingMode.ImmediateW:
                    return 0;

                case MC6809AddressingMode.Direct:
                    {
                        byte offset = (byte)(di.ImmediateValue & 0xFF);
                        return (ushort)((_regs.State.DP << 8) | offset);
                    }

                case MC6809AddressingMode.Extended:
                case MC6809AddressingMode.ExtendedW:
                    return (ushort)di.EffectiveAddress;

                case MC6809AddressingMode.Relative:
                    {
                        sbyte rel = (sbyte)(di.ImmediateValue & 0xFF);
                        return (ushort)((_regs.State.PC + rel) & 0xFFFF);
                    }

                case MC6809AddressingMode.RelativeW:
                    {
                        short rel = (short)di.ImmediateValue;
                        return (ushort)((_regs.State.PC + rel) & 0xFFFF);
                    }

                case MC6809AddressingMode.Indexed:
                case MC6809AddressingMode.IndexedW:
                    return CalculateIndexedEA(di);
            }

            return 0;
        }

        /// <summary>
        /// Compute the indexed-mode effective address from the pre-decoded
        /// post-byte and offset fields. Applies auto-increment (post) and
        /// pre-decrement (pre) to the selected index register, adds
        /// per-sub-mode cycle costs, and finalises the indirect-mode extra
        /// memory read when the post-byte's indirect bit is set.
        /// </summary>
        private ushort CalculateIndexedEA(MC6809FetchedInstruction di)
        {
            byte post = di.PostByte;
            ushort ea;
            ushort indexReg = GetIndexRegisterValue(post);

            // 5-bit offset (bit 7 = 0).
            if ((post & 0x80) == 0)
            {
                ea = (ushort)(indexReg + FiveBitOffset(post));
                // The 5-bit offset costs one cycle more than the base indexed count
                // (MC6809 datasheet, indexed addressing table: "n,R 5-bit offset ~ 1").
                // The bus spends it as a dummy cycle while the offset is added. So
                // LEAX -1,X takes 4 + 1 = 5 cycles, LDA 5,X takes 4 + 1 = 5. Leaving it
                // out ran every delay loop built on a 5-bit offset fast, which raised the
                // pitch of the Dragon's DAC and 1-bit tones.
                _regs.extraCycles += 1;
                return ea;
            }

            // Extended sub-mode: low 4 bits select behaviour, bit 4 = indirect.
            // The cycles of each are those of Table F-2 (page F-3) of Motorola's programming manual M6809PM(AD), 1981, the
            // same as Table 2 of the MC6809 (page 17) and MC6809E data sheets. Indirection adds 3 to each.
            byte mode = (byte)(post & 0x0F);
            bool indirect = (post & 0x10) != 0;

            switch (mode)
            {
                case 0x0: // ,R+
                    ea = indexReg;
                    SetIndexRegisterValue(post, (ushort)(indexReg + 1));
                    _regs.extraCycles += 2;
                    break;

                case 0x1: // ,R++
                    ea = indexReg;
                    SetIndexRegisterValue(post, (ushort)(indexReg + 2));
                    _regs.extraCycles += 3;
                    break;

                case 0x2: // ,-R
                    indexReg = (ushort)(indexReg - 1);
                    SetIndexRegisterValue(post, indexReg);
                    ea = indexReg;
                    _regs.extraCycles += 2;
                    break;

                case 0x3: // ,--R
                    indexReg = (ushort)(indexReg - 2);
                    SetIndexRegisterValue(post, indexReg);
                    ea = indexReg;
                    _regs.extraCycles += 3;
                    break;

                case 0x4: // ,R
                    ea = indexReg;
                    break;

                case 0x5: // B,R
                    ea = (ushort)(indexReg + (sbyte)_regs.State.B);
                    _regs.extraCycles += 1;
                    break;

                case 0x6: // A,R
                    ea = (ushort)(indexReg + (sbyte)_regs.State.A);
                    _regs.extraCycles += 1;
                    break;

                case 0x8: // n,R (8-bit offset)
                    ea = (ushort)(indexReg + (short)(sbyte)di.IndexedOffset);
                    _regs.extraCycles += 1;
                    break;

                case 0x9: // n,R (16-bit offset)
                    ea = (ushort)(indexReg + (short)di.IndexedOffset);
                    _regs.extraCycles += 4;
                    break;

                case 0xB: // D,R
                    ea = (ushort)(indexReg + (short)((_regs.State.A << 8) | _regs.State.B));
                    _regs.extraCycles += 4;
                    break;

                case 0xC: // n,PC (8-bit)
                    ea = (ushort)(_regs.State.PC + (short)(sbyte)di.IndexedOffset);
                    _regs.extraCycles += 1;
                    break;

                case 0xD: // n,PC (16-bit)
                    ea = (ushort)(_regs.State.PC + (short)di.IndexedOffset);
                    _regs.extraCycles += 5;
                    break;

                case 0xF: // [,address] — extended indirect (indirect bit must be set via 0x9F)
                    ea = di.IndexedOffset;
                    indirect = true; // 0x9F is always indirect
                    _regs.extraCycles += 2;
                    break;

                default:
                    Logger.Log($"[MC6809] Unhandled indexed mode {mode:X2} PC={_regs.State.PC:X4}", Logger.LogLevel.Error);
                    ea = 0;
                    break;
            }

            if (indirect)
            {
                ea = ReadWord(ea);
                _regs.extraCycles += 3;
            }

            return ea;
        }

        /// <summary>
        /// The offset in bits 4 to 0 of an indexed postbyte, a twos complement number from -16 to +15 (page 2-3).
        /// </summary>
        /// <param name="postByte">
        /// The postbyte.
        /// </param>
        /// <returns>
        /// The signed offset.
        /// </returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static int FiveBitOffset(byte postByte)
        {
            // Bit 4 is the sign: move it to bit 7 of a signed byte, and the shift back copies it into the bits above.
            return (sbyte)(postByte << 3) >> 3;
        }

        /// <summary>Read the indexed register (bits 6..5 of the post-byte select X, Y, U, or S).</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private ushort GetIndexRegisterValue(byte postByte)
        {
            int reg = (postByte >> 5) & 0x03;
            switch (reg)
            {
                case 0: return _regs.State.X;
                case 1: return _regs.State.Y;
                case 2: return _regs.State.U;
                default: return _regs.State.S;
            }
        }

        /// <summary>Write the indexed register (bits 6..5 of the post-byte select X, Y, U, or S).</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private void SetIndexRegisterValue(byte postByte, ushort value)
        {
            int reg = (postByte >> 5) & 0x03;
            switch (reg)
            {
                case 0: _regs.State.X = value; break;
                case 1: _regs.State.Y = value; break;
                case 2: _regs.State.U = value; break;
                case 3: _regs.State.S = value; break;
            }
        }

        // ── Fetch / Store (addressing-mode-aware) ────────────────────────────

        /// <summary>Read a big-endian 16-bit word from the bus.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal ushort ReadWord(uint address)
        {
            byte hi = _bus.ReadMemory(address);
            byte lo = _bus.ReadMemory(address + 1u);
            return (ushort)((hi << 8) | lo);
        }

        /// <summary>Write a big-endian 16-bit word to the bus.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal void WriteWord(uint address, ushort value)
        {
            _bus.WriteMemory(address, (byte)(value >> 8));
            _bus.WriteMemory(address + 1u, (byte)(value & 0xFF));
        }

        /// <summary>
        /// Fetch the 8-bit operand for the current instruction — returns the
        /// immediate byte for <see cref="MC6809AddressingMode.Immediate"/>,
        /// or the byte at <c>AddressAbsolute</c> otherwise. Also stamps the
        /// <c>FetchedValue</c> / <c>FetchedFlag</c> debug fields.
        /// </summary>
        internal byte Fetch()
        {
            MC6809AddressingMode mode = _regs.fetchedInstructionRef!.Instruction!.AddressingMode;

            switch (mode)
            {
                case MC6809AddressingMode.Inherent:
                    _regs.FetchedFlag = true;
                    break;
                case MC6809AddressingMode.Immediate:
                    _regs.FetchedFlag = true;
                    return (byte)_regs.FetchedValue;

                case MC6809AddressingMode.Indexed:
                case MC6809AddressingMode.Direct:
                case MC6809AddressingMode.Extended:
                    _regs.FetchedFlag = true;
                    _regs.FetchedValue = _bus.ReadMemory(_regs.AddressAbsolute);
                    break;
                default:
                    Logger.Log("[MC6809] Unexpected Fetch addressing mode", Logger.LogLevel.Error);
                    break;
            }

            return (byte)_regs.FetchedValue;
        }

        /// <summary>
        /// Fetch the 16-bit operand for the current instruction. Immediate-W
        /// returns the inline constant; Relative / RelativeW return the
        /// pre-computed branch-target EA; other word-operand modes read the
        /// two-byte big-endian operand from memory.
        /// </summary>
        internal ushort FetchW()
        {
            MC6809AddressingMode mode = _regs.fetchedInstructionRef!.Instruction!.AddressingMode;

            switch (mode)
            {
                case MC6809AddressingMode.Inherent:
                    break;
                case MC6809AddressingMode.ImmediateW:
                    _regs.FetchedFlag = true;
                    return _regs.FetchedValue;

                case MC6809AddressingMode.RelativeW:
                case MC6809AddressingMode.Relative:
                    _regs.FetchedFlag = true;
                    return (ushort)_regs.AddressAbsolute;

                case MC6809AddressingMode.IndexedW:
                case MC6809AddressingMode.Direct:
                case MC6809AddressingMode.ExtendedW:
                    _regs.FetchedFlag = true;
                    _regs.FetchedValue = ReadWord(_regs.AddressAbsolute);
                    break;
                default:
                    Logger.Log("[MC6809] Unexpected FetchW addressing mode", Logger.LogLevel.Error);
                    break;
            }

            return _regs.FetchedValue;
        }

        /// <summary>Store an 8-bit value to <c>AddressAbsolute</c> (no-op for inherent mode).</summary>
        internal void Store(byte value)
        {
            _regs.StoredValue = 0x00;
            _regs.StoredFlag = false;

            MC6809AddressingMode mode = _regs.fetchedInstructionRef!.Instruction!.AddressingMode;
            if (mode != MC6809AddressingMode.Inherent)
            {
                _bus.WriteMemory(_regs.AddressAbsolute, value);
                _regs.StoredValue = value;
                _regs.StoredFlag = true;
            }
        }

        /// <summary>Store a 16-bit value to <c>AddressAbsolute</c> (no-op for inherent mode).</summary>
        internal void StoreW(ushort value)
        {
            _regs.StoredValue = 0x00;
            _regs.StoredFlag = false;

            MC6809AddressingMode mode = _regs.fetchedInstructionRef!.Instruction!.AddressingMode;
            if (mode != MC6809AddressingMode.Inherent)
            {
                WriteWord(_regs.AddressAbsolute, value);
                _regs.StoredValue = value;
                _regs.StoredFlag = true;
            }
        }

        // ── Interrupt-entry helpers shared by SWI* handlers ──────────────────

        /// <summary>
        /// Push the standard interrupt register frame onto the system stack.
        /// <paramref name="entire"/> controls whether the full frame (sets E)
        /// or the FIRQ frame (clears E, pushes only PC+CC) is written.
        /// </summary>
        internal void PushRegistersIRQ(bool entire)
        {
            if (entire)
            {
                SetFlag(CCFlags.E, true);
                StackPushWord(Stack.SystemStack, _regs.State.PC);
                StackPushWord(Stack.SystemStack, _regs.State.U);
                StackPushWord(Stack.SystemStack, _regs.State.Y);
                StackPushWord(Stack.SystemStack, _regs.State.X);

                StackPushByte(Stack.SystemStack, _regs.State.DP);
                StackPushByte(Stack.SystemStack, _regs.State.B);
                StackPushByte(Stack.SystemStack, _regs.State.A);
                StackPushByte(Stack.SystemStack, _regs.CalculateFlagsToByte());
            }
            else
            {
                ClearFlag(CCFlags.E);
                StackPushWord(Stack.SystemStack, _regs.State.PC);
                StackPushByte(Stack.SystemStack, _regs.CalculateFlagsToByte());
            }
        }
    }
}
