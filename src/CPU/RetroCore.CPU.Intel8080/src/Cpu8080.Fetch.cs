//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Runtime.CompilerServices;
using RetroCore.Common;

namespace RetroCore.CPU.Intel8080
{
    public partial class Cpu8080
    {
        /// <summary>
        /// Single pooled <see cref="Intel8080FetchedInstruction"/> reused every fetch.
        /// The fetch pipeline overwrites its fields from scratch, so no per-instruction
        /// heap allocation occurs on the hot path. Legacy handler code that reads
        /// <c>_regs.fetched</c> continues to see a non-null reference because we also
        /// assign this instance onto <see cref="Intel8080Registers.fetchedInstructionRef"/>
        /// before each dispatch.
        /// </summary>
        private readonly Intel8080FetchedInstruction _pooledFetched = new Intel8080FetchedInstruction(0);

        /// <summary>
        /// Fetch one 8080 instruction from <paramref name="address"/> — reads the opcode
        /// byte, looks it up in the dispatch table, and pulls the trailing operand
        /// bytes (0, 1, or 2 depending on <see cref="OpcodeDataType"/>). Reuses a
        /// pooled <see cref="Intel8080FetchedInstruction"/> — zero allocations on the
        /// hot path.
        /// </summary>
        /// <param name="address">Memory address of the opcode byte (typically PC).</param>
        /// <returns>Pooled fetched-instruction record (always the same instance), or null if the bus is unavailable.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public Intel8080FetchedInstruction? FetchInstruction(uint address)
        {
            if (Bus == null) return null;

            Intel8080FetchedInstruction di = _pooledFetched;
            di.Clear();
            di.StartAddress = address;

            // Read opcode and move "PC"
            byte opcode = Bus.ReadMemory(address);
            di.InstructionSize = 1;
            di.OpCode = opcode;
            di.instruction = _inst.Lookup(opcode);

            if (di.instruction == null)
            {
                Logger.Log($"[CPU 8080] Invalid opcode {_regs.PC - 1:X6} {opcode:X2}", Logger.LogLevel.Error);
                return di;
            }

            switch (di.Instruction!.OpcodeData)
            {
                case OpcodeDataType.None:
                    break;
                case OpcodeDataType.ByteData:
                    di.OpcodeArgument = Bus.ReadMemory(address + 1);
                    di.InstructionSize = 2;
                    break;

                case OpcodeDataType.WordData:
                    di.OpcodeArgument = Bus.ReadMemory16(address + 1);
                    di.InstructionSize = 3;
                    break;

                case OpcodeDataType.WordAddress:
                    di.OpcodeArgument = Bus.ReadMemory16(address + 1);
                    di.InstructionSize = 3;
                    // Set effective address for CodeAnalyzer (branch/call target)
                    di.EffectiveAddress = di.OpcodeArgument;
                    di.IsEffectiveAddressCalculated = true;
                    break;
            }

            return di;
        }

    }

}
