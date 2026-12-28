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
        /// Fetch one Z80 instruction from <paramref name="address"/>. Handles
        /// every prefix combination:
        /// <list type="bullet">
        ///   <item><description><b>No prefix</b> — look up in <see cref="Z80Instructionset.RootTable"/>. For relative-branch opcodes (JR, JR cc, DJNZ) the operand byte is the PC-relative displacement.</description></item>
        ///   <item><description><b>CB</b> — lookup in <see cref="Z80Instructionset.CbTable"/>. 2 bytes total.</description></item>
        ///   <item><description><b>DD / FD</b> — look up in <see cref="Z80Instructionset.DdTable"/> / <see cref="Z80Instructionset.FdTable"/>. If null, fall back to root with <see cref="Z80FetchedInstruction.IsPrefixFallback"/> set so cycle accounting adds the 4 T-states the prefix consumed.</description></item>
        ///   <item><description><b>ED</b> — lookup in <see cref="Z80Instructionset.EdTable"/>. Unregistered ED opcodes are 2-byte NOPs (8 T-states) per Zilog spec — the handler-table builder installs one dummy NOP that's re-used for every empty slot.</description></item>
        ///   <item><description><b>DDCB / FDCB</b> — 4-byte sequence: prefix1, prefix2, displacement, opcode. Displacement stored in <see cref="Z80FetchedInstruction.DisplacementOperand"/>, opcode looked up in <see cref="Z80Instructionset.DdcbTable"/> / <see cref="Z80Instructionset.FdcbTable"/>.</description></item>
        /// </list>
        ///
        /// <para>Operand bytes that follow the opcode (Immediate8/16, Relative8,
        /// Address16) are pre-fetched by this routine and stashed in
        /// <see cref="Z80FetchedInstruction.OperandData"/> so handler code
        /// never touches the bus for operand fetches. Displacement for DD / FD
        /// indexed addressing is NOT auto-fetched here — most DD opcodes take
        /// no displacement, so handlers pull it explicitly when needed.</para>
        /// </summary>
        /// <param name="address">Memory address of the first opcode / prefix byte (typically PC).</param>
        /// <returns>Pooled fetched-instruction record (always the same instance), or null if the bus is unavailable.</returns>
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

        /// <summary>Handle the <c>0xCB</c> prefix path — 2-byte instruction, second byte is the CB-table opcode.</summary>
        private void FetchCb(Z80FetchedInstruction di, uint address)
        {
            di.HasPrefix = true;
            byte opCb = Bus.ReadMemory(address + 1);
            di.InstructionSize = 2;
            di.OpCode = opCb;
            di.instruction = _inst.CbTable[opCb];
        }

        /// <summary>
        /// Handle the <c>0xDD</c> or <c>0xFD</c> prefix path. Both follow the
        /// same shape — only the prefix byte value and target table differ.
        /// Sub-case: a DD/FD followed by CB introduces the 4-byte DDCB/FDCB
        /// sequence; a DD/FD followed by another DD/FD, or by ED, is lost and
        /// is fetched as one byte of its own (<see cref="Z80FetchedInstruction.IsLostPrefix"/>).
        /// </summary>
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

        /// <summary>Handle the <c>0xED</c> prefix path — 2-byte minimum. Unregistered entries are 2-byte NOPs.</summary>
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
