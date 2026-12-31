// @MNEMONIC: ASL
// @BASE_MATCH: E100
// @TYPE: Arithmetic
// @DIRECTION: Left
//
// Template for ASL instruction — generates 7 specialized methods
// Musashi reference: m68k_in.c (asl handlers)
//
// Based on Musashi (https://github.com/kstenerud/Musashi),
// Copyright (c) 1998-2001 Karl Stenerud, MIT licence. See THIRD-PARTY-NOTICES.txt.

// @SECTION: HEADER

        // ShiftMask tables are in ShiftRotateTables.cs (shared with ASR)

        // ASL — Arithmetic Shift Left
        //
        // Shifts all bits of the operand to the left. The MSB is shifted into C and X.
        // Zero is shifted into the LSB. V is set if the MSB changes during the shift.
        //
        // Syntax:
        //   ASL.B #<count>,Dy      ; Immediate count (1-8)
        //   ASL.W #<count>,Dy
        //   ASL.L #<count>,Dy
        //   ASL.B Dx,Dy            ; Register count (0-63)
        //   ASL.W Dx,Dy
        //   ASL.L Dx,Dy
        //   ASL.W <ea>             ; Memory shift by 1
        //
        // Condition Codes: X=✓ N=✓ Z=✓ V=✓ C=✓
        //
        // Musashi reference (m68k_in.c):
        //   asl  8  s  .  1110...100000...  cycles: 6/6/8/8/8
        //   asl 16  s  .  1110...101000...  cycles: 6/6/8/8/8
        //   asl 32  s  .  1110...110000...  cycles: 8/8/8/8/8
        //   asl  8  r  .  1110...100100...  cycles: 6/6/8/8/8
        //   asl 16  r  .  1110...101100...  cycles: 6/6/8/8/8
        //   asl 32  r  .  1110...110100...  cycles: 8/8/8/8/8
        //   asl 16  .  .  1110000111......  cycles: 8/8/6/6/6  EA=A+-DXWL

// @SECTION: REGISTER_IMM

        [Opcode(Mask = {{MASK}}, Match = {{MATCH}}, Mnemonic = "{{MNEMONIC}}", Cpu = CpuLevel.M68000, BaseCycles = {{CYCLES}})]
        internal static void Op{{MNEMONIC}}_{{SIZE}}_{{SUFFIX}}(ref CpuState cpu, ushort opcode)
        {
            int dy = opcode & 7;
            int count = ((opcode >> 9) - 1) & 7;
            count++;  // Convert 0-7 to 1-8

            uint src = RegisterAccess.ReadD(ref cpu, dy) & {{SIZEMASK}};
            uint res = (uint)((ulong)src << count) & {{SIZEMASK}};

            RegisterAccess.WriteD(ref cpu, dy, res, OperationSize.{{SIZE}});

            cpu.XFlag = cpu.CFlag = (int)((ulong)src << count >> ({{SIZEMAX}} - 8));
            cpu.NFlag = (int)(res >> ({{SIZEMAX}} - 8));
            cpu.NotZFlag = (int)res;

            uint vSrc = src & {{SIZEMASK_ARRAY}}[count + 1];
            cpu.VFlag = (vSrc != 0 && (vSrc != {{SIZEMASK_ARRAY}}[count + 1] || count >= {{SIZEMAX}})) ? 0x80 : 0;

#if CYCLE_ACCURATE
            cpu.Cycles += {{CYCLES}} + (count << 1);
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
                uint res = (uint)((ulong)src << count) & {{SIZEMASK}};
                RegisterAccess.WriteD(ref cpu, dy, res, OperationSize.{{SIZE}});
                cpu.XFlag = cpu.CFlag = (int)((ulong)src << count >> ({{SIZEMAX}} - 8));
                cpu.NFlag = (int)(res >> ({{SIZEMAX}} - 8));
                cpu.NotZFlag = (int)res;
                uint vSrc = src & {{SIZEMASK_ARRAY}}[count + 1];
                cpu.VFlag = (vSrc != 0 && vSrc != {{SIZEMASK_ARRAY}}[count + 1]) ? 0x80 : 0;
            }
            else if (count == {{SIZEMAX}})
            {
                RegisterAccess.WriteD(ref cpu, dy, 0, OperationSize.{{SIZE}});
                cpu.XFlag = cpu.CFlag = (int)((src & 1) << 8);
                cpu.NFlag = 0;
                cpu.NotZFlag = 0;
                cpu.VFlag = (src != 0) ? 0x80 : 0;
            }
            else
            {
                RegisterAccess.WriteD(ref cpu, dy, 0, OperationSize.{{SIZE}});
                cpu.XFlag = cpu.CFlag = 0;
                cpu.NFlag = 0;
                cpu.NotZFlag = 0;
                cpu.VFlag = (src != 0) ? 0x80 : 0;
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
            uint res = (src << 1) & 0xFFFF;

            MemoryAccess.WriteWord(ref cpu, ea, (ushort)res);

            cpu.NFlag = (int)(res >> 8);
            cpu.NotZFlag = (int)res;
            cpu.XFlag = cpu.CFlag = (int)(src >> 7);  // Bit 15 to bit 8

            uint vSrc = src & 0xC000;  // Top 2 bits
            cpu.VFlag = (vSrc != 0 && vSrc != 0xC000) ? 0x80 : 0;

#if CYCLE_ACCURATE
            cpu.Cycles += {{CYCLES}};
#endif
        }
