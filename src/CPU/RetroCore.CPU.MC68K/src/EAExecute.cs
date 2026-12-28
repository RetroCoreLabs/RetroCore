// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs

namespace RetroCore.CPU.MC68K
{
    /// <summary>
    /// Layer 2: EA execution — reads/writes values from/to effective addresses.
    /// Handles register direct, memory access, immediate data, pre-dec/post-inc.
    /// Instruction handlers call these methods.
    /// </summary>
    internal static class EAExecute
    {
        /// <summary>
        /// Read a value from the effective address specified by mode/reg.
        /// Handles all addressing modes including register direct and immediate.
        /// </summary>
        internal static uint ReadEA(ref CpuState cpu, AddressingMode mode, int reg, OperationSize size)
        {
            // Add EA access cycle cost (M68K manual Table 8-4)
#if CYCLE_ACCURATE
            EACycles.Add(ref cpu, mode, reg, size);
#endif

            switch (mode)
            {
                case AddressingMode.DataRegDirect: // Dn
                    return RegisterAccess.ReadD(ref cpu, reg) & MemoryAccess.SizeMask(size);

                case AddressingMode.AddrRegDirect: // An
                    return RegisterAccess.ReadA(ref cpu, reg) & MemoryAccess.SizeMask(size);

                case AddressingMode.AddrRegIndirect: // (An)
                case AddressingMode.Displacement: // (d16,An)
                case AddressingMode.Index: // (d8,An,Xn)
                {
                    uint addr = EADecoder.CalcEA(ref cpu, mode, reg, size);
                    return MemoryAccess.ReadSized(ref cpu, addr, size);
                }

                case AddressingMode.PostIncrement: // (An)+
                {
                    uint addr = EADecoder.CalcEA(ref cpu, mode, reg, size);
                    return MemoryAccess.ReadSized(ref cpu, addr, size);
                }

                case AddressingMode.PreDecrement: // -(An)
                {
                    // The two clocks this mode takes more than (An). A read has to wait for the
                    // address; a write to -(An) has the time already.
                    MemoryAccess.WorkWithoutBus(ref cpu, 2);
                    uint addr = EADecoder.CalcEA(ref cpu, mode, reg, size);
                    return MemoryAccess.ReadSized(ref cpu, addr, size);
                }

                case AddressingMode.Extended:
                    return ReadExtended(ref cpu, reg, size);

                default:
                    throw new Cpu68KTrapException(
                        TrapVector.IllegalInstruction, cpu.PC, cpu.PPC);
            }
        }

        /// <summary>
        /// Write a value to the effective address specified by mode/reg.
        /// Only valid for writable addressing modes (not immediate, not PC-relative).
        /// </summary>
        internal static void WriteEA(ref CpuState cpu, AddressingMode mode, int reg, OperationSize size, uint value)
        {
            switch (mode)
            {
                case AddressingMode.DataRegDirect: // Dn
                    RegisterAccess.WriteD(ref cpu, reg, value, size);
                    break;

                case AddressingMode.AddrRegDirect: // An — always writes full 32-bit
                    RegisterAccess.WriteA(ref cpu, reg, value);
                    break;

                case AddressingMode.AddrRegIndirect: // (An)
                case AddressingMode.Displacement: // (d16,An)
                case AddressingMode.Index: // (d8,An,Xn)
                {
                    uint addr = EADecoder.CalcEA(ref cpu, mode, reg, size);
                    MemoryAccess.WriteSized(ref cpu, addr, value, size);
                }
                break;

                case AddressingMode.PostIncrement: // (An)+
                {
                    uint addr = EADecoder.CalcEA(ref cpu, mode, reg, size);
                    MemoryAccess.WriteSized(ref cpu, addr, value, size);
                }
                break;

                case AddressingMode.PreDecrement: // -(An)
                {
                    uint addr = EADecoder.CalcEA(ref cpu, mode, reg, size);
                    MemoryAccess.WriteSized(ref cpu, addr, value, size);
                }
                break;

                case AddressingMode.Extended:
                    WriteExtended(ref cpu, reg, size, value);
                    break;

                default:
                    throw new Cpu68KTrapException(
                        TrapVector.IllegalInstruction, cpu.PC, cpu.PPC);
            }
        }

        /// <summary>
        /// Get the effective address without reading/writing.
        /// Used by LEA, PEA, JMP, JSR.
        /// Only valid for control addressing modes (no Dn, An, immediate, post-inc, pre-dec).
        /// </summary>
        internal static uint GetEffectiveAddress(ref CpuState cpu, AddressingMode mode, int reg, OperationSize size)
        {
            return EADecoder.CalcEA(ref cpu, mode, reg, size);
        }

        /// <summary>
        /// Read from a pre-calculated effective address.
        /// Used in read-modify-write patterns where the address is computed once.
        /// </summary>
        internal static uint ReadFromAddr(ref CpuState cpu, uint addr, OperationSize size)
        {
            return MemoryAccess.ReadSized(ref cpu, addr, size);
        }

        /// <summary>
        /// Write to a pre-calculated effective address.
        /// Used in read-modify-write patterns where the address is computed once.
        /// </summary>
        internal static void WriteToAddr(ref CpuState cpu, uint addr, uint value, OperationSize size)
        {
            MemoryAccess.WriteSized(ref cpu, addr, value, size);
        }

        /// <summary>
        /// Read-modify-write: read value from EA, return both the address and value.
        /// The address can then be used for the write-back.
        /// Only for memory EAs (not register direct, not immediate).
        /// </summary>
        internal static uint ReadEAWithAddress(ref CpuState cpu, AddressingMode mode, int reg, OperationSize size, out uint address)
        {
            // Add EA access cycle cost (M68K manual Table 8-4)
#if CYCLE_ACCURATE
            EACycles.Add(ref cpu, mode, reg, size);
#endif

            if (mode == AddressingMode.DataRegDirect)
            {
                address = 0; // No memory address for register direct
                return RegisterAccess.ReadD(ref cpu, reg) & MemoryAccess.SizeMask(size);
            }

            if (mode == AddressingMode.PreDecrement) MemoryAccess.WorkWithoutBus(ref cpu, 2);
            address = EADecoder.CalcEA(ref cpu, mode, reg, size);
            return MemoryAccess.ReadSized(ref cpu, address, size);
        }

        private static uint ReadExtended(ref CpuState cpu, int reg, OperationSize size)
        {
            switch ((ExtendedMode)reg)
            {
                case ExtendedMode.AbsoluteShort: // (xxx).W
                case ExtendedMode.AbsoluteLong: // (xxx).L
                case ExtendedMode.PCDisplacement: // (d16,PC)
                case ExtendedMode.PCIndex: // (d8,PC,Xn)
                {
                    uint addr = EADecoder.CalcEA(ref cpu, AddressingMode.Extended, reg, size);
                    return MemoryAccess.ReadSized(ref cpu, addr, size);
                }

                case ExtendedMode.Immediate: // #imm
                    return MemoryAccess.FetchImmediate(ref cpu, size);

                default:
                    throw new Cpu68KTrapException(
                        TrapVector.IllegalInstruction, cpu.PC, cpu.PPC);
            }
        }

        private static void WriteExtended(ref CpuState cpu, int reg, OperationSize size, uint value)
        {
            switch ((ExtendedMode)reg)
            {
                case ExtendedMode.AbsoluteShort: // (xxx).W
                case ExtendedMode.AbsoluteLong: // (xxx).L
                {
                    uint addr = EADecoder.CalcEA(ref cpu, AddressingMode.Extended, reg, size);
                    MemoryAccess.WriteSized(ref cpu, addr, value, size);
                }
                break;

                case ExtendedMode.PCDisplacement: // Read-only
                case ExtendedMode.PCIndex: // Read-only
                case ExtendedMode.Immediate: // Read-only
                    throw new Cpu68KTrapException(
                        TrapVector.IllegalInstruction, cpu.PC, cpu.PPC);

                default:
                    throw new Cpu68KTrapException(
                        TrapVector.IllegalInstruction, cpu.PC, cpu.PPC);
            }
        }
    }
}
