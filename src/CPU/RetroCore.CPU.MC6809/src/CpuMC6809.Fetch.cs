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
    public partial class CpuMC6809
    {
        /// <summary>
        /// Single pooled <see cref="MC6809FetchedInstruction"/> reused every
        /// fetch — zero per-instruction heap allocation. Fetch pipeline
        /// overwrites its fields on every call; handlers read from it in
        /// place.
        /// </summary>
        private readonly MC6809FetchedInstruction _pooledFetched = new MC6809FetchedInstruction(0);

        /// <summary>
        /// Fetch one 6809 instruction at <paramref name="address"/>. Handles
        /// prefix selection (root / 0x10 / 0x11) and reads the operand bytes
        /// dictated by the instruction's addressing mode.
        /// </summary>
        /// <remarks>
        /// <para>Post-byte / indexed-offset decoding fills in the
        /// <see cref="MC6809FetchedInstruction"/> scratch fields (post-byte,
        /// offset, offset-width flags, register selector, indirect flag).
        /// Effective-address computation is deferred until execution because
        /// most indexed modes depend on current register state (X / Y / U /
        /// S / A / B / D).</para>
        /// </remarks>
        /// <param name="address">Memory address of the first opcode / prefix byte (typically PC).</param>
        /// <returns>Pooled fetched-instruction record (always the same instance), or null if the bus is unavailable.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public MC6809FetchedInstruction? FetchInstruction(uint address)
        {
            if (Bus == null) return null;

            MC6809FetchedInstruction di = _pooledFetched;
            di.Clear();
            di.StartAddress = address;

            byte first = Bus.ReadMemory(address);

            // Prefix select — 6809 accepts one prefix byte (0x10 or 0x11)
            // ahead of the real opcode.
            MC6809Instruction?[] table;
            uint opAddr;
            byte opByte;
            byte baseSize;

            if (first == 0x10)
            {
                table = _inst.Table10;
                opAddr = address + 1;
                opByte = Bus.ReadMemory(opAddr);
                baseSize = 2;
            }
            else if (first == 0x11)
            {
                table = _inst.Table11;
                opAddr = address + 1;
                opByte = Bus.ReadMemory(opAddr);
                baseSize = 2;
            }
            else
            {
                table = _inst.RootTable;
                opAddr = address;
                opByte = first;
                baseSize = 1;
            }

            di.OpCode = opByte;
            di.instruction = table[opByte];
            di.InstructionSize = baseSize;

            if (di.instruction == null)
            {
                Logger.Log($"[CPU MC6809] Invalid opcode at ${address:X4}, first byte = ${first:X2}", Logger.LogLevel.Error);
                return di;
            }

            // Operand-byte pre-fetch is driven by the addressing mode.
            // Effective-address computation for Direct / Indexed happens at
            // dispatch time (it needs current register state).
            // Inherent mode has no operand bytes — skip the call + switch
            // entirely. Measured +15–20 % on TightLoopNOP (pure Inherent),
            // neutral on mixed workloads where the branch is predictable.
            if (di.Instruction!.AddressingMode != MC6809AddressingMode.Inherent)
            {
                FetchOperandBytes(di, opAddr + 1u);
            }

            return di;
        }

        /// <summary>
        /// Pull the operand bytes that follow the opcode, sized by the
        /// fetched instruction's addressing mode. Updates the record's
        /// InstructionSize to the total length including prefix + operand
        /// bytes.
        /// </summary>
        /// <param name="di">Fetched record populated with opcode + prefix metadata.</param>
        /// <param name="operandStart">Address of the first operand byte.</param>
        private void FetchOperandBytes(MC6809FetchedInstruction di, uint operandStart)
        {
            MC6809Instruction inst = di.Instruction!;

            switch (inst.AddressingMode)
            {
                case MC6809AddressingMode.Inherent:
                    break;

                case MC6809AddressingMode.Immediate:
                    di.ImmediateValue = Bus.ReadMemory(operandStart);
                    di.InstructionSize += 1;
                    break;

                case MC6809AddressingMode.ImmediateW:
                    di.ImmediateValue = ReadBusWord(operandStart);
                    di.InstructionSize += 2;
                    break;

                case MC6809AddressingMode.Direct:
                    di.ImmediateValue = Bus.ReadMemory(operandStart);
                    di.InstructionSize += 1;
                    break;

                case MC6809AddressingMode.Extended:
                case MC6809AddressingMode.ExtendedW:
                    di.ImmediateValue = ReadBusWord(operandStart);
                    di.EffectiveAddress = di.ImmediateValue;
                    di.IsEffectiveAddressCalculated = true;
                    di.IsEffectiveAddressValidForDisassembly = true;
                    di.InstructionSize += 2;
                    break;

                case MC6809AddressingMode.Relative:
                    {
                        sbyte rel = (sbyte)Bus.ReadMemory(operandStart);
                        di.ImmediateValue = (ushort)(byte)rel;
                        // Effective address = PC after instruction + displacement.
                        ushort targetPc = (ushort)((operandStart + 1u) + rel);
                        di.EffectiveAddress = targetPc;
                        di.IsEffectiveAddressCalculated = true;
                        di.IsEffectiveAddressValidForDisassembly = true;
                        di.InstructionSize += 1;
                        break;
                    }

                case MC6809AddressingMode.RelativeW:
                    {
                        short rel = (short)ReadBusWord(operandStart);
                        di.ImmediateValue = (ushort)rel;
                        ushort targetPc = (ushort)((operandStart + 2u) + rel);
                        di.EffectiveAddress = targetPc;
                        di.IsEffectiveAddressCalculated = true;
                        di.IsEffectiveAddressValidForDisassembly = true;
                        di.InstructionSize += 2;
                        break;
                    }

                case MC6809AddressingMode.Indexed:
                case MC6809AddressingMode.IndexedW:
                    DecodeIndexedPostByte(di, operandStart);
                    break;
            }
        }

        /// <summary>
        /// Decode an indexed post-byte and any offset bytes that follow it.
        /// Sets <see cref="MC6809FetchedInstruction.PostByte"/>,
        /// <see cref="MC6809FetchedInstruction.IndexedOffset"/>,
        /// <see cref="MC6809FetchedInstruction.HasIndexedOffset8"/> /
        /// <see cref="MC6809FetchedInstruction.HasIndexedOffset16"/>,
        /// <see cref="MC6809FetchedInstruction.RequiresPostIncrement"/>,
        /// <see cref="MC6809FetchedInstruction.IndexRegisterDelta"/>,
        /// <see cref="MC6809FetchedInstruction.IndexedIndirect"/>, and
        /// <see cref="MC6809FetchedInstruction.IndexedRegister"/>. Effective
        /// address is resolved later from these fields against the current
        /// register state.
        /// </summary>
        private void DecodeIndexedPostByte(MC6809FetchedInstruction di, uint operandStart)
        {
            byte post = Bus.ReadMemory(operandStart);
            di.PostByte = post;
            di.InstructionSize += 1;

            // Register select: bits 6..5 — 00=X, 01=Y, 10=U, 11=S.
            di.IndexedRegister = (byte)((post >> 5) & 0x03);

            // 5-bit offset (post-byte bit 7 clear): ,R + signed 5-bit offset.
            if ((post & 0x80) == 0)
            {
                // No additional operand bytes — the 5-bit offset lives in the
                // post-byte itself. Store it sign-extended for execution-time
                // EA computation.
                di.IndexedOffset = (ushort)(sbyte)((post & 0x1F) | ((post & 0x10) != 0 ? 0xE0 : 0));
                di.HasIndexedOffset8 = false;
                di.HasIndexedOffset16 = false;
                di.IndexedIndirect = false;
                return;
            }

            // Extended post-byte (bit 7 set). Low 4 bits select the sub-mode.
            int mode = post & 0x0F;
            di.IndexedIndirect = (post & 0x10) != 0;

            switch (mode)
            {
                case 0x0: // ,R+  — post-increment by 1
                case 0x1: // ,R++ — post-increment by 2
                    di.RequiresPostIncrement = true;
                    di.IndexRegisterDelta = (short)(mode == 0 ? 1 : 2);
                    break;

                case 0x2: // ,-R  — pre-decrement by 1
                case 0x3: // ,--R — pre-decrement by 2
                    di.RequiresPostIncrement = false; // handled inline at EA-compute
                    di.IndexRegisterDelta = (short)(mode == 2 ? -1 : -2);
                    break;

                case 0x4: // ,R  — no offset
                    break;

                case 0x5: // B,R — B accumulator offset
                case 0x6: // A,R — A accumulator offset
                case 0xB: // D,R — D accumulator offset
                    break;

                case 0x8: // n,R — signed 8-bit offset
                    di.IndexedOffset = Bus.ReadMemory(operandStart + 1u);
                    di.HasIndexedOffset8 = true;
                    di.InstructionSize += 1;
                    break;

                case 0x9: // n,R — signed 16-bit offset
                    di.IndexedOffset = ReadBusWord(operandStart + 1u);
                    di.HasIndexedOffset16 = true;
                    di.InstructionSize += 2;
                    break;

                case 0xC: // n,PC — 8-bit PC-relative
                    di.IndexedOffset = Bus.ReadMemory(operandStart + 1u);
                    di.HasIndexedOffset8 = true;
                    di.InstructionSize += 1;
                    break;

                case 0xD: // n,PC — 16-bit PC-relative
                    di.IndexedOffset = ReadBusWord(operandStart + 1u);
                    di.HasIndexedOffset16 = true;
                    di.InstructionSize += 2;
                    break;

                case 0xF: // [n] — extended indirect (indirect only, bit 4 ignored for distinction — but spec requires bit 4 set, i.e., 0x9F)
                    di.IndexedOffset = ReadBusWord(operandStart + 1u);
                    di.HasIndexedOffset16 = true;
                    di.IndexedIndirect = true;
                    di.InstructionSize += 2;
                    break;

                default:
                    // Other sub-modes don't take additional operand bytes
                    // (auto-inc/dec variants with bit 7 set already covered).
                    break;
            }
        }

        /// <summary>
        /// Read a big-endian 16-bit word from the bus. 6809 is big-endian on
        /// the wire — the high byte is at the lower address.
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private ushort ReadBusWord(uint address)
        {
            byte hi = Bus.ReadMemory(address);
            byte lo = Bus.ReadMemory(address + 1u);
            return (ushort)((hi << 8) | lo);
        }
    }
}
