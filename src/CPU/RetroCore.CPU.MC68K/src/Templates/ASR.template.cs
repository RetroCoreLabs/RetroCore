// @MNEMONIC: ASR
// @BASE_MATCH: E000
// @TYPE: Arithmetic
// @DIRECTION: Right
//
// Template for ASR instruction — generates 7 specialized methods
// Musashi reference: m68k_in.c (asr handlers)
//
// Based on Musashi (https://github.com/kstenerud/Musashi),
// Copyright (c) 1998-2001 Karl Stenerud, MIT licence. See THIRD-PARTY-NOTICES.txt.

// @SECTION: HEADER

        // ASR — Arithmetic Shift Right
        //
        // Shifts all bits of the operand to the right. The MSB (sign bit)
        // is replicated into itself (sign extension). The LSB is shifted
        // into C and X. V is always cleared.
        //
        // Condition Codes: X=✓ N=✓ Z=✓ V=0 C=✓

// @SECTION: REGISTER_IMM

        [Opcode(Mask = {{MASK}}, Match = {{MATCH}}, Mnemonic = "{{MNEMONIC}}", Cpu = CpuLevel.M68000, BaseCycles = {{CYCLES}})]
        internal static void Op{{MNEMONIC}}_{{SIZE}}_{{SUFFIX}}(ref CpuState cpu, ushort opcode)
        {
            int dy = opcode & 7;
            int shift = ((opcode >> 9) - 1) & 7;
            shift++;  // Convert 0-7 to 1-8

            uint src = RegisterAccess.ReadD(ref cpu, dy) & {{SIZEMASK}};
            uint res = src >> shift;

            // Sign extension: if MSB was set, fill high bits with 1s
            if ((src & ({{SIZEMASK}} - ({{SIZEMASK}} >> 1))) != 0)
                res |= {{SIZEMASK_ARRAY}}[shift];

            RegisterAccess.WriteD(ref cpu, dy, res, OperationSize.{{SIZE}});

            cpu.NFlag = (int)(res >> ({{SIZEMAX}} - 8));
            cpu.NotZFlag = (int)res;
            cpu.VFlag = 0;
            cpu.XFlag = cpu.CFlag = (int)(src << (9 - shift));

#if CYCLE_ACCURATE
            cpu.Cycles += {{CYCLES}} + (shift << 1);
#endif
        }

// @SECTION: REGISTER_REG

        [Opcode(Mask = {{MASK}}, Match = {{MATCH}}, Mnemonic = "{{MNEMONIC}}", Cpu = CpuLevel.M68000, BaseCycles = {{CYCLES}})]
        internal static void Op{{MNEMONIC}}_{{SIZE}}_{{SUFFIX}}(ref CpuState cpu, ushort opcode)
        {
            int dy = opcode & 7;
            int dx = (opcode >> 9) & 7;
            int count = (int)(RegisterAccess.ReadD(ref cpu, dx) & 0x3F);

            uint src = RegisterAccess.ReadD(ref cpu, dy) & {{SIZEMASK}};

            if (count == 0)
            {
                cpu.CFlag = 0;
                cpu.NFlag = (int)(src >> ({{SIZEMAX}} - 8));
                cpu.NotZFlag = (int)src;
                cpu.VFlag = 0;
#if CYCLE_ACCURATE
                cpu.Cycles += {{CYCLES}};
#endif
                return;
            }

#if CYCLE_ACCURATE
            cpu.Cycles += {{CYCLES}} + (count << 1);
#endif

            if (count < {{SIZEMAX}})
            {
                uint res = src >> count;
                if ((src & ({{SIZEMASK}} - ({{SIZEMASK}} >> 1))) != 0)
                    res |= {{SIZEMASK_ARRAY}}[count];

                RegisterAccess.WriteD(ref cpu, dy, res, OperationSize.{{SIZE}});
                cpu.XFlag = cpu.CFlag = (int)((src >> (count - 1)) << 8);
                cpu.NFlag = (int)(res >> ({{SIZEMAX}} - 8));
                cpu.NotZFlag = (int)res;
                cpu.VFlag = 0;
            }
            else
            {
                // Shift >= size: result is all sign bits
                cpu.InstructionDetail = (uint)(count - {{SIZEMAX}});
                if ((src & ({{SIZEMASK}} - ({{SIZEMASK}} >> 1))) != 0)
                {
                    RegisterAccess.WriteD(ref cpu, dy, {{SIZEMASK}}, OperationSize.{{SIZE}});
                    cpu.CFlag = 0x100;
                    cpu.XFlag = 0x100;
                    cpu.NFlag = 0x80;
                    cpu.NotZFlag = 1;
                    cpu.VFlag = 0;
                }
                else
                {
                    RegisterAccess.WriteD(ref cpu, dy, 0, OperationSize.{{SIZE}});
                    cpu.CFlag = 0;
                    cpu.XFlag = 0;
                    cpu.NFlag = 0;
                    cpu.NotZFlag = 0;
                    cpu.VFlag = 0;
                }
            }
        }

// @SECTION: MEMORY

        [Opcode(Mask = {{MASK}}, Match = {{MATCH}}, Mnemonic = "{{MNEMONIC}}", Cpu = CpuLevel.M68000, SourceEA = ValidEA.MemoryAlterable, BaseCycles = {{CYCLES}})]
        internal static void Op{{MNEMONIC}}_Mem(ref CpuState cpu, ushort opcode)
        {
            AddressingMode mode = EADecoder.GetMode(opcode);
            int reg = EADecoder.GetRegister(opcode);
            uint ea = EAExecute.GetEffectiveAddress(ref cpu, mode, reg, OperationSize.Word);
#if CYCLE_ACCURATE
            EACycles.Add(ref cpu, mode, reg, OperationSize.Word);
#endif
            uint src = MemoryAccess.ReadWord(ref cpu, ea);
            uint res = src >> 1;

            // Sign extension: replicate bit 15
            if ((src & 0x8000) != 0)
                res |= 0x8000;

            MemoryAccess.WriteWord(ref cpu, ea, (ushort)res);

            cpu.NFlag = (int)(res >> 8);
            cpu.NotZFlag = (int)res;
            cpu.VFlag = 0;
            cpu.XFlag = cpu.CFlag = (int)(src << 8);  // LSB to bit 8

#if CYCLE_ACCURATE
            cpu.Cycles += {{CYCLES}};
#endif
        }
