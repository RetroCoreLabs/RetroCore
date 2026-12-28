// @MNEMONIC: Bcc
// @TYPE: Direct
//
// Direct template for Bcc instruction(s)

// @SECTION: BODY

        /// <summary>
        /// BRA — Branch Always.
        /// Unconditional relative branch. Displacement in low byte of opcode,
        /// or 0x00 = 16-bit extension, 0xFF = 32-bit extension (68020+ only).
        /// Displacement is relative to PC+2 (address of extension word / next instruction).
        /// No flags affected.
        ///
        /// Encoding: 0110 0000 dddddddd
        /// </summary>
        [Opcode(Mask = 0xFF00, Match = 0x6000, Mnemonic = "BRA", Cpu = CpuLevel.M68000, BaseCycles = 10)]
        internal static void OpBRA(ref CpuState cpu, ushort opcode)
        {
            cpu.FlowChangeFlag = 1;
            MemoryAccess.WorkWithoutBus(ref cpu, 2);
            int disp8 = opcode & 0xFF;

            if (disp8 == 0)
            {
                // BRA.W — 16-bit signed displacement follows
                short disp16 = (short)MemoryAccess.FetchWord(ref cpu);
                // PC currently points past extension word; displacement is relative to extension word address
                cpu.PC = (uint)((int)cpu.PC - 2 + disp16);
            }
            else if (disp8 == 0xFF && cpu.Is020Plus != 0)
            {
                // BRA.L — 32-bit displacement (68020+ only)
                int disp32 = (int)MemoryAccess.FetchLong(ref cpu);
                cpu.PC = (uint)((int)cpu.PC - 4 + disp32);
            }
            else
            {
                // BRA.B — 8-bit signed displacement
                int signed8 = (sbyte)(byte)disp8;
                cpu.PC = (uint)((int)cpu.PC + signed8);
            }

#if CYCLE_ACCURATE
            cpu.Cycles += 10;
#endif
        }

        /// <summary>
        /// BSR — Branch to Subroutine.
        /// Pushes return address (address of next instruction) to stack, then branches.
        /// No flags affected.
        ///
        /// Encoding: 0110 0001 dddddddd
        /// </summary>
        [Opcode(Mask = 0xFF00, Match = 0x6100, Mnemonic = "BSR", Cpu = CpuLevel.M68000, BaseCycles = 18)]
        internal static void OpBSR(ref CpuState cpu, ushort opcode)
        {
            cpu.FlowChangeFlag = 1;
            MemoryAccess.WorkWithoutBus(ref cpu, 2);
            int disp8 = opcode & 0xFF;
            uint callerPc = cpu.PPC;

            if (disp8 == 0)
            {
                // BSR.W — 16-bit displacement
                short disp16 = (short)MemoryAccess.FetchWord(ref cpu);
                // Push return address (past extension word)
                uint returnAddr = cpu.PC;
                PushLong(ref cpu, returnAddr);
                // Branch: displacement relative to extension word address
                cpu.PC = (uint)((int)returnAddr - 2 + disp16);
                cpu.Owner?.CallStack?.OnCall(callerPc, cpu.PC, returnAddr);
            }
            else if (disp8 == 0xFF && cpu.Is020Plus != 0)
            {
                // BSR.L — 32-bit displacement (68020+ only)
                int disp32 = (int)MemoryAccess.FetchLong(ref cpu);
                uint returnAddr = cpu.PC;
                PushLong(ref cpu, returnAddr);
                cpu.PC = (uint)((int)returnAddr - 4 + disp32);
                cpu.Owner?.CallStack?.OnCall(callerPc, cpu.PC, returnAddr);
            }
            else
            {
                // BSR.B — 8-bit displacement
                uint returnAddr = cpu.PC;
                PushLong(ref cpu, returnAddr);
                int signed8 = (sbyte)(byte)disp8;
                cpu.PC = (uint)((int)returnAddr + signed8);
                cpu.Owner?.CallStack?.OnCall(callerPc, cpu.PC, returnAddr);
            }

#if CYCLE_ACCURATE
            cpu.Cycles += 18;
#endif
        }

        /// <summary>
        /// Bcc — Branch Conditionally.
        /// Tests condition code (bits 11:8) and branches if true.
        /// Conditions 0 (T/BRA) and 1 (F/BSR) are handled by OpBRA/OpBSR
        /// due to higher mask specificity.
        /// No flags affected.
        ///
        /// Encoding: 0110 cccc dddddddd
        ///   cccc = condition (0010-1111 = HI,LS,CC,CS,NE,EQ,VC,VS,PL,MI,GE,LT,GT,LE)
        /// </summary>
        [Opcode(Mask = 0xF000, Match = 0x6000, Mnemonic = "Bcc", Cpu = CpuLevel.M68000, BaseCycles = 10)]
        internal static void OpBcc(ref CpuState cpu, ushort opcode)
        {
            int condition = (opcode >> 8) & 0xF;
            int disp8 = opcode & 0xFF;

            if (ConditionCodes.Evaluate(ref cpu, condition))
            {
                // Branch taken — flow change for T0 trace
                cpu.FlowChangeFlag = 1;
                MemoryAccess.WorkWithoutBus(ref cpu, 2);
                if (disp8 == 0)
                {
                    // Bcc.W — 16-bit displacement
                    short disp16 = (short)MemoryAccess.FetchWord(ref cpu);
                    cpu.PC = (uint)((int)cpu.PC - 2 + disp16);
                }
                else if (disp8 == 0xFF && cpu.Is020Plus != 0)
                {
                    // Bcc.L — 32-bit displacement (68020+ only)
                    int disp32 = (int)MemoryAccess.FetchLong(ref cpu);
                    cpu.PC = (uint)((int)cpu.PC - 4 + disp32);
                }
                else
                {
                    // Bcc.B — 8-bit displacement
                    int signed8 = (sbyte)(byte)disp8;
                    cpu.PC = (uint)((int)cpu.PC + signed8);
                }

#if CYCLE_ACCURATE
                cpu.Cycles += 10;
#endif
            }
            else
            {
                // Branch not taken — skip extension words if any
                if (disp8 == 0)
                {
                    // Skip 16-bit extension word
                    cpu.PC += 2;
#if CYCLE_ACCURATE
                    cpu.Cycles += 12; // 68000 not-taken word = 12 cycles
#endif
                }
                else if (disp8 == 0xFF && cpu.Is020Plus != 0)
                {
                    // Skip 32-bit extension
                    cpu.PC += 4;
#if CYCLE_ACCURATE
                    cpu.Cycles += 6;
#endif
                }
                else
                {
#if CYCLE_ACCURATE
                    cpu.Cycles += 8; // 68000 not-taken byte = 8 cycles
#endif
                }
            }
        }

        /// <summary>
        /// Push a 32-bit value onto the stack (SP -= 4, write to SP).
        /// </summary>
        private static void PushLong(ref CpuState cpu, uint value)
        {
            uint sp = RegisterAccess.ReadA(ref cpu, 7) - 4;
            RegisterAccess.WriteA(ref cpu, 7, sp);
            MemoryAccess.WriteLong(ref cpu, sp, value);
        }

        /// <summary>
        /// Push a 16-bit value onto the stack (SP -= 2, write to SP).
        /// </summary>
        private static void PushWord(ref CpuState cpu, ushort value)
        {
            uint sp = RegisterAccess.ReadA(ref cpu, 7) - 2;
            RegisterAccess.WriteA(ref cpu, 7, sp);
            MemoryAccess.WriteWord(ref cpu, sp, value);
        }

        /// <summary>
        /// Pop a 32-bit value from the stack (read from SP, SP += 4).
        /// </summary>
        private static uint PopLong(ref CpuState cpu)
        {
            uint sp = RegisterAccess.ReadA(ref cpu, 7);
            uint value = MemoryAccess.ReadLong(ref cpu, sp);
            RegisterAccess.WriteA(ref cpu, 7, sp + 4);
            return value;
        }

        /// <summary>
        /// Pop a 16-bit value from the stack (read from SP, SP += 2).
        /// </summary>
        private static ushort PopWord(ref CpuState cpu)
        {
            uint sp = RegisterAccess.ReadA(ref cpu, 7);
            ushort value = MemoryAccess.ReadWord(ref cpu, sp);
            RegisterAccess.WriteA(ref cpu, 7, sp + 2);
            return value;
        }
