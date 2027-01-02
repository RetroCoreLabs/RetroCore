//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Runtime.CompilerServices;
using RetroCore.Common;

namespace RetroCore.CPU.Z80
{
    public partial class CpuZ80
    {
        /// <summary>
        /// Single pooled <see cref="Z80FetchedInstruction"/> reused every fetch —
        /// zero per-instruction heap allocation. Fetch pipeline overwrites its
        /// fields on every call; handlers read from it in place.
        /// </summary>
        private readonly Z80FetchedInstruction _pooledFetched = new Z80FetchedInstruction(0);

        /// <summary>
        /// Fetches one Z80 instruction from <paramref name="address"/>, with any prefix.
        /// </summary>
        /// <remarks>
        /// The prefix combinations:
        ///  - No prefix: looked up in <see cref="Z80Instructionset.RootTable"/>. For relative-branch opcodes (JR, JR
        ///    cc, DJNZ) the operand byte is the PC-relative displacement.
        ///  - CB: looked up in <see cref="Z80Instructionset.CbTable"/>, 2 bytes total.
        ///  - DD and FD: looked up in <see cref="Z80Instructionset.DdTable"/> and
        ///    <see cref="Z80Instructionset.FdTable"/>. If the slot is null, falls back to the root table with
        ///    <see cref="Z80FetchedInstruction.IsPrefixFallback"/> set, so cycle accounting adds the 4 T-states the
        ///    prefix consumed.
        ///  - ED: looked up in <see cref="Z80Instructionset.EdTable"/>. Unregistered ED opcodes are 2-byte NOPs (8
        ///    T-states) per Zilog; their slots are null.
        ///  - DDCB and FDCB: a 4-byte sequence of prefix, prefix, displacement and opcode. The displacement goes to
        ///    <see cref="Z80FetchedInstruction.DisplacementOperand"/>, the opcode is looked up in
        ///    <see cref="Z80Instructionset.DdcbTable"/> or <see cref="Z80Instructionset.FdcbTable"/>.
        /// <para>
        /// Operand bytes that follow the opcode (Immediate8, Immediate16, Relative8, Address16) are fetched here too
        /// and kept in <see cref="Z80FetchedInstruction.OperandData"/>, and the displacement of indexed addressing in
        /// <see cref="Z80FetchedInstruction.DisplacementOperand"/>, so the handlers do not touch the bus for them. Only
        /// LD (IX+d),n and LD (IY+d),n read their second operand, n, in the handler.
        /// </para>
        /// </remarks>
        /// <param name="address">
        /// Memory address of the first opcode / prefix byte (typically PC).
        /// </param>
        /// <returns>
        /// Pooled fetched-instruction record (always the same instance), or null if the bus is unavailable.
        /// </returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public Z80FetchedInstruction? FetchInstruction(uint address)
        {
            if (Bus == null) return null;

            Z80FetchedInstruction di = _pooledFetched;
            di.Clear();
            di.StartAddress = address;

            byte first = Bus.ReadMemory(address);
            di.InstructionSize = 1;

            switch (first)
            {
                case 0xCB:
                    FetchCb(di, address);
                    break;
                case 0xDD:
                    FetchDdOrFd(di, address, isDD: true);
                    break;
                case 0xED:
                    FetchEd(di, address);
                    break;
                case 0xFD:
                    FetchDdOrFd(di, address, isDD: false);
                    break;
                default:
                    di.OpCode = first;
                    di.instruction = _inst.RootTable[first];
                    FetchOperandAfterOpcode(di, address);
                    break;
            }

            if (di.instruction == null && !di.IsLostPrefix)
            {
                Logger.Log($"[CPU Z80] Invalid opcode at {address:X4}, first byte = {first:X2}", Logger.LogLevel.Error);
            }

            return di;
        }

        /// <summary>
        /// Handle the <c>0xCB</c> prefix path — 2-byte instruction, second byte is the CB-table opcode.
        /// </summary>
        /// <param name="di">
        /// The record to fill.
        /// </param>
        /// <param name="address">
        /// Address of the first byte of the instruction.
        /// </param>
        private void FetchCb(Z80FetchedInstruction di, uint address)
        {
            di.HasPrefix = true;
            byte opCb = Bus.ReadMemory(address + 1);
            di.InstructionSize = 2;
            di.OpCode = opCb;
            di.instruction = _inst.CbTable[opCb];
        }

        /// <summary>
        /// Handles the <c>0xDD</c> or <c>0xFD</c> prefix path. Both have the same shape; only the prefix byte and the
        /// target table differ.
        /// </summary>
        /// <remarks>
        /// A DD or FD followed by CB introduces the 4-byte DDCB or FDCB sequence. A DD or FD followed by another DD or
        /// FD, or by ED, is lost and is fetched as one byte of its own
        /// (<see cref="Z80FetchedInstruction.IsLostPrefix"/>).
        /// </remarks>
        /// <param name="di">
        /// The record to fill.
        /// </param>
        /// <param name="address">
        /// Address of the first byte of the instruction.
        /// </param>
        /// <param name="isDD">
        /// True for the prefix DD, false for FD.
        /// </param>
        private void FetchDdOrFd(Z80FetchedInstruction di, uint address, bool isDD)
        {
            di.HasPrefix = true;
            byte op2 = Bus.ReadMemory(address + 1);
            di.InstructionSize = 2;

            if (op2 == 0xCB)
            {
                // DDCB / FDCB — displacement precedes the opcode.
                di.DisplacementOperand = (sbyte)Bus.ReadMemory(address + 2);
                byte op4 = Bus.ReadMemory(address + 3);
                di.InstructionSize = 4;
                di.OpCode = op4;
                di.instruction = isDD ? _inst.DdcbTable[op4] : _inst.FdcbTable[op4];
                return;
            }

            if (op2 == 0xDD || op2 == 0xFD || op2 == 0xED)
            {
                // Sean Young, "The Undocumented Z80 Documented", section 3.7: DD and FD only say
                // "use IX or IY instead of HL"; in a row of them the last one counts, and ED with
                // the byte after it is an instruction of its own. This byte therefore does nothing,
                // and the next fetch begins at op2.
                di.OpCode = isDD ? (ushort)0xDD : (ushort)0xFD;
                di.InstructionSize = 1;
                di.IsPrefixFallback = true;
                di.IsLostPrefix = true;
                return;
            }

            // Plain DD / FD + opcode.
            di.OpCode = op2;
            Z80Instruction?[] primaryTable = isDD ? _inst.DdTable : _inst.FdTable;
            Z80Instruction? inst = primaryTable[op2];

            if (inst == null)
            {
                // Invalid DD/FD opcode — prefix was a no-op, the following byte
                // executes from the root table. Legacy Z80 silicon wastes 4
                // T-states on the prefix fetch; IsPrefixFallback flags this
                // so cycle accounting can add them back.
                inst = _inst.RootTable[op2];
                di.IsPrefixFallback = true;
            }

            di.instruction = inst;

            // DD / FD instructions that take a displacement byte (IX+d / IY+d
            // addressing) pull it inline. The ones that take an immediate or
            // word operand use the same pre-fetch path as the root table.
            // Handler code consults Z80Instruction.OperandKind to know what's
            // been pre-fetched.
            FetchOperandAfterOpcode(di, address);
        }

        /// <summary>
        /// Handle the <c>0xED</c> prefix path — 2-byte minimum. Unregistered entries are 2-byte NOPs.
        /// </summary>
        /// <param name="di">
        /// The record to fill.
        /// </param>
        /// <param name="address">
        /// Address of the first byte of the instruction.
        /// </param>
        private void FetchEd(Z80FetchedInstruction di, uint address)
        {
            di.HasPrefix = true;
            byte opEd = Bus.ReadMemory(address + 1);
            di.InstructionSize = 2;
            di.OpCode = opEd;
            di.instruction = _inst.EdTable[opEd];
            // Unregistered ED entries are intentionally null here — the
            // execute path treats a null instruction as "2-byte NOP, 8 T-states"
            // per Zilog's documented behaviour.
            if (di.instruction != null) FetchOperandAfterOpcode(di, address);
        }

        /// <summary>
        /// For instructions whose <see cref="Z80Instruction.OperandKind"/>
        /// specifies trailing operand bytes, read them from memory after the
        /// opcode and stash them in <see cref="Z80FetchedInstruction.OperandData"/>
        /// (or <see cref="Z80FetchedInstruction.DisplacementOperand"/> for
        /// index-displacement cases). Also sets the branch-target effective
        /// address so the debugger / call-stack tracker can follow relative
        /// jumps.
        /// </summary>
        /// <param name="di">
        /// The record to fill.
        /// </param>
        /// <param name="address">
        /// Address of the first byte of the instruction.
        /// </param>
        private void FetchOperandAfterOpcode(Z80FetchedInstruction di, uint address)
        {
            Z80Instruction? inst = di.Instruction;
            if (inst == null) return;

            switch (inst.OperandKind)
            {
                case Z80OperandKind.None:
                    break;

                case Z80OperandKind.Immediate8:
                    di.OperandData = Bus.ReadMemory(address + di.InstructionSize);
                    di.InstructionSize++;
                    break;

                case Z80OperandKind.Relative8:
                    // Signed PC-relative displacement — JR, JR cc, DJNZ.
                    sbyte rel = (sbyte)Bus.ReadMemory(address + di.InstructionSize);
                    di.OperandData = (ushort)(byte)rel;
                    // Effective address is PC after the instruction + displacement.
                    di.EffectiveAddress = (int)(ushort)((address + di.InstructionSize + 1) + rel);
                    di.IsEffectiveAddressCalculated = true;
                    di.InstructionSize++;
                    break;

                case Z80OperandKind.Displacement8:
                    // IX+d / IY+d displacement (used by DD / FD variants of memory opcodes).
                    di.DisplacementOperand = (sbyte)Bus.ReadMemory(address + di.InstructionSize);
                    di.InstructionSize++;
                    break;

                case Z80OperandKind.Immediate16:
                    di.OperandData = Bus.ReadMemory16(address + di.InstructionSize);
                    di.InstructionSize += 2;
                    break;

                case Z80OperandKind.Address16:
                    di.OperandData = Bus.ReadMemory16(address + di.InstructionSize);
                    di.EffectiveAddress = di.OperandData;
                    di.IsEffectiveAddressCalculated = true;
                    di.InstructionSize += 2;
                    break;
            }
        }
    }
}
