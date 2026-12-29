//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.CPU.Base; using RetroCore.CPU.Base.Registers; using RetroCore.Abstractions; using RetroCore.Abstractions.Bus; using RetroCore.Debugger.Abstractions; using RetroCore.Debugger.Symbols; using RetroCore.CPU.ND100.OldFramework.CPU;

namespace RetroCore.CPU.ND500
{
    /// <summary>
    /// ND-500 instruction decoder implementing IInstructionDecoder interface.
    /// Wraps existing CpuND500 instruction fetching functionality for CodeAnalyzer integration.
    ///
    /// ND-500 Architecture Characteristics:
    /// - 32-bit big-endian architecture
    /// - Variable-length instructions (1-22 bytes)
    /// - Hexadecimal numeric presentation (standard for ND-500)
    /// - Big endian byte order
    /// - Null-terminated strings (C convention)
    /// - Complex addressing modes with prefixes (ALT, DESC)
    /// </summary>
    [ArchitectureMetadata(
        WordSize = 32,                              // ND-500 uses 32-bit words
        DefaultNumericBase = NumericBase.Hexadecimal, // Hex is standard for ND-500
        HasPrefixBytes = true,                      // ALT and DESC prefixes
        StringTerminator = '\0',                    // Null-terminated strings
        MaxInstructionSize = 22,                    // Variable length up to 22 bytes
        EmbeddedDataPattern = EmbeddedDataPattern.None,  // No embedded data pattern
        ByteOrder = Endianness.BigEndian            // MSB first
    )]
    public class ND500InstructionDecoder : IInstructionDecoder
    {
        private readonly CpuND500 _cpu;

        /// <summary>
        /// Create ND-500 instruction decoder for specified CPU instance.
        /// </summary>
        /// <param name="cpu">ND-500 CPU instance to use for instruction fetching</param>
        public ND500InstructionDecoder(CpuND500 cpu)
        {
            _cpu = cpu ?? throw new System.ArgumentNullException(nameof(cpu));
        }

        /// <summary>
        /// Fetch instruction at specified address.
        /// Delegates to existing CpuND500.FetchInstruction() method.
        /// For code analysis, catches CPUException and returns a placeholder for invalid instructions.
        /// </summary>
        /// <param name="address">Virtual memory address to fetch from</param>
        /// <returns>Fetched instruction with decoded metadata, or placeholder for invalid instructions</returns>
        public FetchedInstructionBase FetchInstruction(uint address)
        {
            try
            {
                // Use existing CPU fetch logic
                return _cpu.FetchInstruction(address);
            }
            catch (CPUException)
            {
                // Invalid instruction or trap condition - return placeholder for analysis
                // This allows code analysis to continue past invalid/unknown instructions
                return CreateInvalidInstruction(address);
            }
            catch (System.Exception)
            {
                // Any other exception (memory access, etc.) - return placeholder
                return CreateInvalidInstruction(address);
            }
        }

        /// <summary>
        /// Create a placeholder instruction for invalid/unknown opcodes.
        /// Used when FetchInstruction fails so analysis can continue.
        /// </summary>
        private FetchedInstructionBase CreateInvalidInstruction(uint address)
        {
            var invalid = new FetchedInstruction(address)
            {
                Mnemonic = "???",
                TotalLength = 1,  // Assume 1 byte so we can skip past it
                InstructionClass = InstructionClass.UNKNOWN,
                OperandCount = 0
            };
            invalid.InstructionSize = 1;
            return invalid;
        }

        /// <summary>
        /// Get instruction size in memory units (bytes for ND-500).
        /// ND-500 instructions are variable length (1-22 bytes).
        /// </summary>
        /// <param name="fetched">Fetched instruction</param>
        /// <returns>Size in bytes</returns>
        public uint GetInstructionSize(FetchedInstructionBase fetched)
        {
            if (fetched == null)
                return 1; // Default to 1 byte if null

            // ND-500 FetchedInstruction stores total length in TotalLength/InstructionSize
            var nd500Fetched = fetched as FetchedInstruction;
            if (nd500Fetched != null)
            {
                return nd500Fetched.TotalLength;
            }

            // Fallback to base class InstructionSize
            return fetched.InstructionSize > 0 ? (uint)fetched.InstructionSize : 1u;
        }

        /// <summary>
        /// Get what the instruction does to the program flow and to memory. On the ND-500 the entry
        /// in the instruction table says it.
        /// </summary>
        /// <param name="fetched">Fetched instruction</param>
        /// <returns>The marks, none when the instruction is unknown</returns>
        public InstructionFlags GetFlags(FetchedInstructionBase fetched)
        {
            return fetched?.instruction?.Flags ?? InstructionFlags.None;
        }

        /// <summary>
        /// Add the places the instruction can go to, other than the next instruction.
        /// </summary>
        /// <param name="fetched">Fetched instruction</param>
        /// <param name="targets">The list the addresses are added to</param>
        public void AddJumpTargets(FetchedInstructionBase fetched, System.Collections.Generic.List<uint> targets)
        {
            const InstructionFlags jumps = InstructionFlags.IsCallInstruction | InstructionFlags.IsControlInstruction | InstructionFlags.IsConditionalBranch;
            if ((GetFlags(fetched) & jumps) == InstructionFlags.None) return;

            uint? target = GetEffectiveAddress(fetched);
            if (target.HasValue) targets.Add(target.Value);
        }

        /// <summary>
        /// Get effective address for memory operations.
        /// Returns calculated effective address if instruction performs memory access.
        /// </summary>
        /// <param name="fetched">Fetched instruction</param>
        /// <returns>Effective address or null if not applicable</returns>
        public uint? GetEffectiveAddress(FetchedInstructionBase fetched)
        {
            if (fetched == null)
                return null;

            var nd500Fetched = fetched as FetchedInstruction;
            if (nd500Fetched == null)
                return null;

            // Check operands for effective addresses
            // First operand with NeedsMemoryRead and computed EffectiveAddress wins
            for (int i = 0; i < nd500Fetched.OperandCount; i++)
            {
                var operand = nd500Fetched.Operands[i];
                if (operand != null && operand.NeedsMemoryRead && operand.EffectiveAddress != 0)
                {
                    return operand.EffectiveAddress;
                }
            }

            // Check for branch/jump targets in constant operands
            if (nd500Fetched.IsBranch || nd500Fetched.IsCall)
            {
                for (int i = 0; i < nd500Fetched.OperandCount; i++)
                {
                    var operand = nd500Fetched.Operands[i];
                    if (operand != null)
                    {
                        // For ABSOLUTE mode, use absolute address
                        if (operand.Mode == AddressingMode.ABSOLUTE || operand.Mode == AddressingMode.ABSOLUTE_PI)
                        {
                            return operand.AbsoluteAddress;
                        }
                        // For constants (could be target addresses), return value
                        if (operand.Mode == AddressingMode.CONSTANT || operand.Mode == AddressingMode.CONSTANT_SHORT)
                        {
                            return (uint)operand.ConstantValue;
                        }
                    }
                }
            }

            // ND-500 may store effective address in base class field
            if (fetched.IsEffectiveAddressCalculated && fetched.EffectiveAddress >= 0)
                return (uint)fetched.EffectiveAddress;

            return null;
        }

        /// <summary>
        /// Read the byte at an address.
        /// </summary>
        /// <param name="address">Byte address</param>
        /// <param name="data">The list the byte is added to</param>
        public void ReadData(uint address, System.Collections.Generic.List<byte> data)
        {
            data.Add(_cpu.Bus.ReadMemory(address));
        }

        /// <summary>
        /// Get cycle count for instruction execution.
        /// Returns CPU cycles required to execute this instruction.
        /// </summary>
        /// <param name="fetched">Fetched instruction</param>
        /// <returns>Cycle count or 0 if unknown</returns>
        public int GetCycleCount(FetchedInstructionBase fetched)
        {
            if (fetched?.instruction == null)
                return 0;

            return fetched.instruction.Cycles;
        }
    }
}
