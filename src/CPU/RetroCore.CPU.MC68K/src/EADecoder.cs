// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs

namespace RetroCore.CPU.MC68K
{
    /// <summary>
    /// Layer 1: Pure structural EA decoder. Extracts mode and register from opcode bits.
    /// No state mutation, no memory access — shared by execution AND disassembly.
    /// </summary>
    internal static class EADecoder
    {
        /// <summary>
        /// Extract EA mode from bits 5:3 of the opcode.
        /// </summary>
        internal static AddressingMode GetMode(ushort opcode)
        {
            return (AddressingMode)((opcode >> 3) & 7);
        }

        /// <summary>
        /// Extract EA register from bits 2:0 of the opcode.
        /// </summary>
        internal static int GetRegister(ushort opcode)
        {
            return opcode & 7;
        }

        /// <summary>
        /// Extract destination register from bits 11:9 of the opcode.
        /// Used for instructions like MOVE where destination is encoded in the upper bits.
        /// </summary>
        internal static int GetDestRegister(ushort opcode)
        {
            return (opcode >> 9) & 7;
        }

        /// <summary>
        /// Extract destination mode from bits 8:6 of the opcode.
        /// Used for MOVE instruction (destination EA in bits 11:6).
        /// Note: MOVE swaps mode and register in destination encoding.
        /// </summary>
        internal static AddressingMode GetDestMode(ushort opcode)
        {
            return (AddressingMode)((opcode >> 6) & 7);
        }

        /// <summary>
        /// Extract operation size from bits 7:6 of the opcode (common encoding).
        /// 00=Byte, 01=Word, 10=Long
        /// </summary>
        internal static OperationSize GetSize76(ushort opcode)
        {
            return (OperationSize)((opcode >> 6) & 3);
        }

        /// <summary>
        /// Extract opmode from bits 8:6 (used by ADD, SUB, AND, OR, etc.).
        /// </summary>
        internal static int GetOpmode(ushort opcode)
        {
            return (opcode >> 6) & 7;
        }

        /// <summary>
        /// Determine if this EA mode is a register direct mode (no memory access).
        /// </summary>
        internal static bool IsRegisterDirect(AddressingMode mode)
        {
            return mode == AddressingMode.DataRegDirect || mode == AddressingMode.AddrRegDirect;
        }

        /// <summary>
        /// Determine if this EA mode accesses memory (all modes except Dn, An, Immediate).
        /// </summary>
        internal static bool IsMemory(AddressingMode mode, int reg)
        {
            if (mode == AddressingMode.DataRegDirect || mode == AddressingMode.AddrRegDirect)
            {
                return false;
            }
            if (mode == AddressingMode.Extended && reg == (int)ExtendedMode.Immediate)
            {
                return false;
            }
            return true;
        }

        /// <summary>
        /// Get the extended sub-mode when mode == Extended (7).
        /// The register field determines the actual mode.
        /// </summary>
        internal static ExtendedMode GetExtendedMode(int reg)
        {
            return (ExtendedMode)reg;
        }

        /// <summary>
        /// Calculate effective address for any addressing mode.
        /// Reads extension words from the instruction stream as needed.
        /// Applies pre-decrement/post-increment for those modes.
        /// </summary>
        internal static uint CalcEA(ref CpuState cpu, AddressingMode mode, int reg, OperationSize size)
        {
            switch (mode)
            {
                case AddressingMode.AddrRegIndirect: // (An)
                    return RegisterAccess.ReadA(ref cpu, reg);

                case AddressingMode.PostIncrement: // (An)+
                {
                    uint addr = RegisterAccess.ReadA(ref cpu, reg);
                    RegisterAccess.IncA(ref cpu, reg, size);
                    return addr;
                }

                case AddressingMode.PreDecrement: // -(An)
                {
                    RegisterAccess.DecA(ref cpu, reg, size);
                    return RegisterAccess.ReadA(ref cpu, reg);
                }

                case AddressingMode.Displacement: // (d16,An)
                {
                    short disp = (short)MemoryAccess.FetchWord(ref cpu);
                    return (uint)((int)RegisterAccess.ReadA(ref cpu, reg) + disp);
                }

                case AddressingMode.Index: // (d8,An,Xn)
                {
                    uint baseAddr = RegisterAccess.ReadA(ref cpu, reg);
                    return CalcIndexEA(ref cpu, baseAddr);
                }

                case AddressingMode.Extended:
                    return CalcExtendedEA(ref cpu, reg, size);

                default:
                    // DataRegDirect and AddrRegDirect don't have a memory address
                    return 0;
            }
        }

        /// <summary>
        /// Calculate effective address for indexed mode (mode 110 or PC+index).
        /// Handles both brief (68000/010) and full (68020+) extension word formats.
        /// </summary>
        internal static uint CalcIndexEA(ref CpuState cpu, uint baseAddr)
        {
            MemoryAccess.WorkWithoutBus(ref cpu, 2);   // the two clocks more than (d16,An)
            ushort ext = MemoryAccess.FetchWord(ref cpu);

            // Index register: D/A bit at 15, register number at 14:12
            int idxReg = (ext >> 12) & 0xF;
            uint xn;
            if (idxReg < 8)
            {
                xn = RegisterAccess.ReadD(ref cpu, idxReg);
            }
            else
            {
                xn = RegisterAccess.ReadA(ref cpu, idxReg - 8);
            }

            // W/L bit 11: 0 = sign-extend word to long, 1 = use full long
            if ((ext & 0x0800) == 0)
            {
                xn = (uint)(short)(ushort)xn;
            }

            // 68000/010: ALWAYS brief format. Bits 10:8 are don't-care on real hardware.
            // Only 68020+ supports scaling (bits 10:9) and full extension words (bit 8).
            if (cpu.Is020Plus == 0)
            {
                // Brief format only: base + Xn + sign-extended 8-bit displacement
                sbyte d8 = (sbyte)(ext & 0xFF);
                return (uint)((int)baseAddr + (int)xn + d8);
            }

            // === 68020+ from here ===
            cpu.IndexWords = (cpu.IndexWords << 16) | ext;

            // Check for brief vs full extension format (bit 8)
            if ((ext & 0x0100) == 0)
            {
                // Brief format: 8-bit signed displacement + optional scale
                sbyte d8 = (sbyte)(ext & 0xFF);

                int scale = (ext >> 9) & 3;
                if (scale != 0)
                {
                    xn <<= scale;
                }

                return (uint)((int)baseAddr + (int)xn + d8);
            }

            // Full extension format (68020+)
            int scale020 = (ext >> 9) & 3;
            if (scale020 != 0)
            {
                xn <<= scale020;
            }

            // BS bit 7: suppress base register
            if ((ext & 0x0080) != 0)
            {
                baseAddr = 0;
            }

            // IS bit 6: suppress index register
            if ((ext & 0x0040) != 0)
            {
                xn = 0;
            }

            // Base displacement: bits 5:4 encode BD size
            uint bd = 0;
            int bdSize = (ext >> 4) & 3;
            switch (bdSize)
            {
                case 0: // Reserved
                case 1: // Null (no base displacement)
                    break;
                case 2: // Word
                    bd = (uint)(short)MemoryAccess.FetchWord(ref cpu);
                    break;
                case 3: // Long
                    bd = MemoryAccess.FetchLong(ref cpu);
                    break;
            }

            // I/IS field: bits 2:0 — memory indirect
            int iis = ext & 7;
            if (iis == 0)
            {
                // No memory indirect
                return (uint)((int)baseAddr + (int)bd + (int)xn);
            }

            // Outer displacement
            uint od = 0;
            if ((iis & 3) == 2)
            {
                od = (uint)(short)MemoryAccess.FetchWord(ref cpu);
            }
            else if ((iis & 3) == 3)
            {
                od = MemoryAccess.FetchLong(ref cpu);
            }

            if ((ext & 0x0004) != 0) // Postindex
            {
                uint intermediateAddr = (uint)((int)baseAddr + (int)bd);
                uint intermediate = MemoryAccess.ReadLong(ref cpu, intermediateAddr);
                return (uint)((int)intermediate + (int)xn + (int)od);
            }
            else // Preindex
            {
                uint intermediateAddr = (uint)((int)baseAddr + (int)bd + (int)xn);
                uint intermediate = MemoryAccess.ReadLong(ref cpu, intermediateAddr);
                return (uint)((int)intermediate + (int)od);
            }
        }

        /// <summary>
        /// Calculate EA for extended modes (mode 111).
        /// </summary>
        private static uint CalcExtendedEA(ref CpuState cpu, int reg, OperationSize size)
        {
            switch ((ExtendedMode)reg)
            {
                case ExtendedMode.AbsoluteShort: // (xxx).W
                    return (uint)(short)MemoryAccess.FetchWord(ref cpu);

                case ExtendedMode.AbsoluteLong: // (xxx).L
                    return MemoryAccess.FetchLong(ref cpu);

                case ExtendedMode.PCDisplacement: // (d16,PC)
                {
                    uint oldPC = cpu.PC;
                    short disp = (short)MemoryAccess.FetchWord(ref cpu);
                    return (uint)((int)oldPC + disp);
                }

                case ExtendedMode.PCIndex: // (d8,PC,Xn)
                {
                    uint baseAddr = cpu.PC;
                    return CalcIndexEA(ref cpu, baseAddr);
                }

                case ExtendedMode.Immediate: // #imm — no address
                    return 0;

                default:
                    throw new Cpu68KTrapException(
                        TrapVector.IllegalInstruction, cpu.PC, cpu.PPC);
            }
        }
    }
}
