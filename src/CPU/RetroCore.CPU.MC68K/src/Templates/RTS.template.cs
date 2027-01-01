// @MNEMONIC: RTS
// @TYPE: Direct
//
// Direct template for RTS instruction(s)

// @SECTION: BODY

        /// <summary>
        /// RTS — Return from Subroutine.
        /// Pops 32-bit return address from stack and sets PC.
        /// No flags affected.
        ///
        /// Encoding: 0100 1110 0111 0101 = 0x4E75
        /// </summary>
        [Opcode(Mask = 0xFFFF, Match = 0x4E75, Mnemonic = "RTS", Cpu = CpuLevel.M68000, BaseCycles = 16)]
        internal static void OpRTS(ref CpuState cpu, ushort opcode)
        {
            cpu.FlowChangeFlag = 1;
            cpu.PC = PopLong(ref cpu) ;
            cpu.Owner?.CallStack?.OnReturn(cpu.PC);
            cpu.Cycles += 16;
        }

        /// <summary>
        /// RTE — Return from Exception (supervisor only).
        /// Pops SR and PC from stack. 68010+ also pops format/vector word.
        /// ALL flags affected (restores full SR).
        ///
        /// Encoding: 0100 1110 0111 0011 = 0x4E73
        /// </summary>
        [Opcode(Mask = 0xFFFF, Match = 0x4E73, Mnemonic = "RTE", Cpu = CpuLevel.M68000, BaseCycles = 20)]
        internal static void OpRTE(ref CpuState cpu, ushort opcode)
        {
            cpu.FlowChangeFlag = 1;
            // Must be in supervisor mode
            if (cpu.SupervisorFlag == 0)
            {
                cpu.PendingTrap = TrapVector.PrivilegeViolation;
                return;
            }

            // Pop SR and PC (common to all frame formats)
            ushort newSR = PopWord(ref cpu);
            uint newPC = PopLong(ref cpu);

            // 68010+: also has format/vector word
            if (cpu.Is010Plus != 0)
            {
                // Read format nibble from stacked format/vector word
                ushort formatWord = PopWord(ref cpu);
                int format = (formatWord >> 12) & 0xF;
                if (cpu.Is040Plus != 0 && !AccessErrorFrames.IsKnown(ref cpu, format))
                {
                    cpu.PendingTrap = TrapVector.FormatError;
                    return;
                }
                cpu.InstructionDetail |= (uint)format;

                switch (format)
                {
                    case 0: // Format 0: 4-word normal frame — SR, PC, format already read
                        break;

                    case 1: // Format 1: throwaway frame (68020+)
                        // SR was read, PC and format discarded
                        // Set SR and process next frame
                        SRHelpers.SetSR(ref cpu, newSR);
                        cpu.InstructionDetail = 0x10;   // this frame, besides the next
                        // Recursive: process next frame
                        OpRTE(ref cpu, opcode);
                        return;

                    case 2: // Format 2: 6-word trap frame
                        // Skip the 32-bit instruction address
                        PopLong(ref cpu);
                        break;

                    case 3: // Format 3: 6-word floating-point post-instruction frame (68040, 68060)
                        PopLong(ref cpu);
                        break;

                    case 4: // Format 4: 8-word access error frame (68060)
                        PopLong(ref cpu);
                        PopLong(ref cpu);
                        break;

                    case 7: // Format 7: 30-word access error frame (68040), 26 after the format word
                        for (int i = 0; i < 13; i++) PopLong(ref cpu);
                        break;

                    case 8: // Format 8: 29-word bus/address error frame (68010)
                        // SR, PC, format/vector already popped (4 words).
                        // Remaining: SSW (1) + fault addr (2) + internal state (22) = 25 words.
                        PopWord(ref cpu);  // SSW
                        PopLong(ref cpu);  // Fault address

                        // 22 words of internal state (buffers, reserved, internal regs)
                        for (int i = 0; i < 22; i++)
                        {
                            PopWord(ref cpu);
                        }
                        break;

                    case 0xA: // Format A: 16-word short bus fault frame (68020)
                        // SR, PC, format/vector already popped (4 words).
                        // Remaining: 16 - 4 = 12 words.
                        for (int i = 0; i < 12; i++)
                        {
                            PopWord(ref cpu);
                        }
                        break;

                    case 0xB: // Format B: 46-word long bus fault frame (68020)
                        // SR, PC, format/vector already popped (4 words).
                        // Remaining: 46 - 4 = 42 words.
                        for (int i = 0; i < 42; i++)
                        {
                            PopWord(ref cpu);
                        }
                        break;

                    default:
                        // Unknown format — format error exception
                        cpu.PendingTrap = TrapVector.FormatError;
                        return;
                }
            }

            // Set PC and SR
            cpu.PC = newPC;
            SRHelpers.SetSR(ref cpu, newSR);
            // RTE unwinds an exception/interrupt frame — surfaces to the
            // call-stack tracker as a return to the interrupted PC.
            cpu.Owner?.CallStack?.OnReturn(cpu.PC);

            cpu.Cycles += 20;
        }

        /// <summary>
        /// RTR — Return and Restore Condition Codes.
        /// Pops CCR (from 16-bit word, low byte) and PC from stack.
        /// Only CCR flags (X, N, Z, V, C) are affected; supervisor byte unchanged.
        /// NOT a privileged instruction.
        ///
        /// Encoding: 0100 1110 0111 0111 = 0x4E77
        /// </summary>
        [Opcode(Mask = 0xFFFF, Match = 0x4E77, Mnemonic = "RTR", Cpu = CpuLevel.M68000, BaseCycles = 20)]
        internal static void OpRTR(ref CpuState cpu, ushort opcode)
        {
            cpu.FlowChangeFlag = 1;
            // Pop CCR (16-bit word, only low byte used)
            ushort ccrWord = PopWord(ref cpu);
            SRHelpers.SetCCR(ref cpu, (byte)(ccrWord & 0xFF));

            // Pop return address
            cpu.PC = PopLong(ref cpu) ;
            cpu.Owner?.CallStack?.OnReturn(cpu.PC);

            cpu.Cycles += 20;
        }
