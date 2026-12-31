// @MNEMONIC: MOVESR
// @TYPE: Direct
//
// Direct template for MOVESR instruction(s)
//
// Based on Musashi (https://github.com/kstenerud/Musashi),
// Copyright (c) 1998-2001 Karl Stenerud, MIT licence. See THIRD-PARTY-NOTICES.txt.

// @SECTION: BODY

        /// <summary>
        /// MOVE to CCR — Move to Condition Code Register.
        /// Loads the lower byte of the source operand into the CCR (lower 5 bits of SR).
        /// The upper byte of the source word is ignored.
        ///
        /// Encoding: 0100 0100 11XX XMMM  (0x44C0, mask 0xFFC0)
        /// Flags: Set from source operand.
        ///
        /// Musashi: move 16 toc . 0100010011...... (mask 0xFFC0, match 0x44C0)
        /// </summary>
        [Opcode(Mask = 0xFFC0, Match = 0x44C0, Mnemonic = "MOVESR", Cpu = CpuLevel.M68000, BaseCycles = 12, SourceEA = ValidEA.Data)]
        internal static void OpMOVE_ToCCR(ref CpuState cpu, ushort opcode)
        {
            AddressingMode mode = EADecoder.GetMode(opcode);
            int reg = EADecoder.GetRegister(opcode);

            uint value = EAExecute.ReadEA(ref cpu, mode, reg, OperationSize.Word);
            SRHelpers.SetCCR(ref cpu, (byte)(value & 0xFF));

#if CYCLE_ACCURATE
            cpu.Cycles += 12;
#endif
        }

        /// <summary>
        /// MOVE from SR — Move from Status Register (68000 version).
        /// Copies the SR to the destination EA (word size).
        /// On 68000, this is NOT privileged.
        ///
        /// Encoding: 0100 0000 11XX XMMM  (0x40C0, mask 0xFFC0)
        /// No flags affected (reads current SR).
        /// </summary>
        [Opcode(Mask = 0xFFC0, Match = 0x40C0, Mnemonic = "MOVESR", Cpu = CpuLevel.M68000, BaseCycles = 6, SourceEA = ValidEA.DataAlterable)]
        internal static void OpMOVE_FromSR(ref CpuState cpu, ushort opcode)
        {
            AddressingMode mode = EADecoder.GetMode(opcode);
            int reg = EADecoder.GetRegister(opcode);

            ushort sr = SRHelpers.GetSR(ref cpu);
            EAExecute.WriteEA(ref cpu, mode, reg, OperationSize.Word, sr);

#if CYCLE_ACCURATE
            if (mode == AddressingMode.DataRegDirect)
                cpu.Cycles += 6;
            else
            {
                EACycles.Add(ref cpu, mode, reg, OperationSize.Word);
                cpu.Cycles += 8;
            }
#endif
        }

        /// <summary>
        /// MOVE from SR — Move from Status Register (68010+ version).
        /// Same as 68000 version but PRIVILEGED — supervisor mode only.
        /// On 68010+, user code should use MOVE from CCR instead.
        /// </summary>
        [Opcode(Mask = 0xFFC0, Match = 0x40C0, Mnemonic = "MOVESR", Cpu = CpuLevel.M68010, BaseCycles = 6, SourceEA = ValidEA.DataAlterable)]
        internal static void OpMOVE_FromSR_Privileged(ref CpuState cpu, ushort opcode)
        {
            if (cpu.SupervisorFlag == 0)
            {
                cpu.PendingTrap = TrapVector.PrivilegeViolation;
                return;
            }

            AddressingMode mode = EADecoder.GetMode(opcode);
            int reg = EADecoder.GetRegister(opcode);

            ushort sr = SRHelpers.GetSR(ref cpu);
            EAExecute.WriteEA(ref cpu, mode, reg, OperationSize.Word, sr);

#if CYCLE_ACCURATE
            if (mode == AddressingMode.DataRegDirect)
                cpu.Cycles += 6;
            else
            {
                EACycles.Add(ref cpu, mode, reg, OperationSize.Word);
                cpu.Cycles += 8;
            }
#endif
        }

        /// <summary>
        /// MOVE from CCR — Move from Condition Code Register (68010+ only).
        /// Copies only the CCR (lower byte of SR) to the destination EA.
        /// NOT privileged — this is the 68010+ replacement for unprivileged MOVE from SR.
        ///
        /// Encoding: 0100 0010 11XX XMMM  (0x42C0, mask 0xFFC0)
        /// On 68000, this opcode space is unused (size=11 for CLR is invalid).
        /// </summary>
        [Opcode(Mask = 0xFFC0, Match = 0x42C0, Mnemonic = "MOVESR", Cpu = CpuLevel.M68010, BaseCycles = 6, SourceEA = ValidEA.DataAlterable)]
        internal static void OpMOVE_FromCCR(ref CpuState cpu, ushort opcode)
        {
            AddressingMode mode = EADecoder.GetMode(opcode);
            int reg = EADecoder.GetRegister(opcode);

            // Only the CCR (lower byte of SR) — upper byte is zero
            ushort ccr = (ushort)(SRHelpers.GetSR(ref cpu) & 0xFF);
            EAExecute.WriteEA(ref cpu, mode, reg, OperationSize.Word, ccr);

#if CYCLE_ACCURATE
            if (mode == AddressingMode.DataRegDirect)
                cpu.Cycles += 6;
            else
            {
                EACycles.Add(ref cpu, mode, reg, OperationSize.Word);
                cpu.Cycles += 8;
            }
#endif
        }

        /// <summary>
        /// MOVE to SR — Move to Status Register.
        /// Loads the source operand into the full SR. Privileged instruction.
        ///
        /// Encoding: 0100 0110 11XX XMMM  (0x46C0, mask 0xFFC0)
        /// Flags: Set from source operand (entire SR replaced).
        /// </summary>
        [Opcode(Mask = 0xFFC0, Match = 0x46C0, Mnemonic = "MOVESR", Cpu = CpuLevel.M68000, BaseCycles = 12, SourceEA = ValidEA.Data)]
        internal static void OpMOVE_ToSR(ref CpuState cpu, ushort opcode)
        {
            if (cpu.SupervisorFlag == 0)
            {
                cpu.PendingTrap = TrapVector.PrivilegeViolation;
                return;
            }

            AddressingMode mode = EADecoder.GetMode(opcode);
            int reg = EADecoder.GetRegister(opcode);

            uint value = EAExecute.ReadEA(ref cpu, mode, reg, OperationSize.Word);
            SRHelpers.SetSR(ref cpu, (ushort)value);

#if CYCLE_ACCURATE
            cpu.Cycles += 12;
#endif
        }

        /// <summary>
        /// MOVE USP — Move to/from User Stack Pointer.
        /// Privileged instruction. Transfers between USP and address register.
        ///
        /// Encoding:
        ///   MOVE An,USP: 0100 1110 0110 0yyy  (0x4E60, mask 0xFFF8) — An to USP
        ///   MOVE USP,An: 0100 1110 0110 1yyy  (0x4E68, mask 0xFFF8) — USP to An
        /// </summary>
        [Opcode(Mask = 0xFFF8, Match = 0x4E60, Mnemonic = "MOVE_USP", Cpu = CpuLevel.M68000, BaseCycles = 4)]
        internal static void OpMOVE_ToUSP(ref CpuState cpu, ushort opcode)
        {
            if (cpu.SupervisorFlag == 0)
            {
                cpu.PendingTrap = TrapVector.PrivilegeViolation;
                return;
            }

            int reg = opcode & 7;
            cpu.USP = RegisterAccess.ReadA(ref cpu, reg);

#if CYCLE_ACCURATE
            cpu.Cycles += 4;
#endif
        }

        [Opcode(Mask = 0xFFF8, Match = 0x4E68, Mnemonic = "MOVE_USP", Cpu = CpuLevel.M68000, BaseCycles = 4)]
        internal static void OpMOVE_FromUSP(ref CpuState cpu, ushort opcode)
        {
            if (cpu.SupervisorFlag == 0)
            {
                cpu.PendingTrap = TrapVector.PrivilegeViolation;
                return;
            }

            int reg = opcode & 7;
            RegisterAccess.WriteA(ref cpu, reg, cpu.USP);

#if CYCLE_ACCURATE
            cpu.Cycles += 4;
#endif
        }
