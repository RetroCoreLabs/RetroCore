// @MNEMONIC: ROXR
// @BASE_MATCH: E010
// @TYPE: RotateExtend
// @DIRECTION: Right
//
// Template for ROXR instruction — generates 7 specialized methods
// Musashi reference: m68k_in.c (roxr handlers)
//
// Based on Musashi (https://github.com/kstenerud/Musashi),
// Copyright (c) 1998-2001 Karl Stenerud, MIT licence. See THIRD-PARTY-NOTICES.txt.

// @SECTION: HEADER

        // ROXR — Rotate Right Through Extend
        //
        // Rotates all bits of the operand to the right through the X flag.
        // The rotation width is size+1 (9/17/33 bits including X).
        // The LSB shifts into X and C. The old X shifts into the MSB.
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
            ulong extended = src | ((ulong)((cpu.XFlag >> 8) & 1) << {{SIZEMAX}});
            ulong rotated = (extended >> shift) | (extended << ({{SIZEMAX}} + 1 - shift));

            cpu.XFlag = cpu.CFlag = (int)(rotated >> ({{SIZEMAX}} - 8));
            uint res = (uint)rotated & {{SIZEMASK}};

            RegisterAccess.WriteD(ref cpu, dy, res, OperationSize.{{SIZE}});

            cpu.NFlag = (int)(res >> ({{SIZEMAX}} - 8));
            cpu.NotZFlag = (int)res;
            cpu.VFlag = 0;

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
            int origShift = (int)(RegisterAccess.ReadD(ref cpu, dx) & 0x3F);

            if (origShift == 0)
            {
                cpu.CFlag = cpu.XFlag;
                uint srcVal = RegisterAccess.ReadD(ref cpu, dy) & {{SIZEMASK}};
                cpu.NFlag = (int)(srcVal >> ({{SIZEMAX}} - 8));
                cpu.NotZFlag = (int)srcVal;
                cpu.VFlag = 0;
#if CYCLE_ACCURATE
                cpu.Cycles += {{CYCLES}};
#endif
                return;
            }

#if CYCLE_ACCURATE
            cpu.Cycles += {{CYCLES}} + (origShift << 1);
#endif

            int shift = origShift % ({{SIZEMAX}} + 1);
            uint src = RegisterAccess.ReadD(ref cpu, dy) & {{SIZEMASK}};
            ulong extended = src | ((ulong)((cpu.XFlag >> 8) & 1) << {{SIZEMAX}});
            ulong rotated = (extended >> shift) | (extended << ({{SIZEMAX}} + 1 - shift));

            cpu.XFlag = cpu.CFlag = (int)(rotated >> ({{SIZEMAX}} - 8));
            uint res = (uint)rotated & {{SIZEMASK}};

            RegisterAccess.WriteD(ref cpu, dy, res, OperationSize.{{SIZE}});
            cpu.NFlag = (int)(res >> ({{SIZEMAX}} - 8));
            cpu.NotZFlag = (int)res;
            cpu.VFlag = 0;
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

            // 17-bit rotation right by 1: [X:src] >> 1
            uint extended = src | (uint)(((cpu.XFlag >> 8) & 1) << 16);
            uint rotated = (extended >> 1) | (extended << 16);

            cpu.XFlag = cpu.CFlag = (int)(rotated >> 8);
            uint res = rotated & 0xFFFF;

            MemoryAccess.WriteWord(ref cpu, ea, (ushort)res);

            cpu.NFlag = (int)(res >> 8);
            cpu.NotZFlag = (int)res;
            cpu.VFlag = 0;

#if CYCLE_ACCURATE
            cpu.Cycles += {{CYCLES}};
#endif
        }
