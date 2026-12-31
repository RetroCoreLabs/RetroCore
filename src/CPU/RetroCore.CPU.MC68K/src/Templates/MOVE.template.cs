// @MNEMONIC: MOVE
// @TYPE: Direct
//
// Direct template for MOVE instruction(s)
//
// Based on Musashi (https://github.com/kstenerud/Musashi),
// Copyright (c) 1998-2001 Karl Stenerud, MIT licence. See THIRD-PARTY-NOTICES.txt.

// @SECTION: BODY

        /// <summary>
        /// MOVE — Move Data.
        /// Moves data from source EA to destination EA.
        /// Flags: N and Z set from result; V and C cleared; X unchanged.
        ///
        /// Encoding: 00ss xxxm mmXX XMMM
        ///   ss   = size (01=byte, 11=word, 10=long)
        ///   xxx  = destination register
        ///   mmm  = destination mode (NOTE: reversed field order vs source!)
        ///   XXX  = source register
        ///   MMM  = source mode
        ///
        /// The destination EA field has register and mode in REVERSED positions
        /// compared to the source EA field. Bits 11-9 = dst register, bits 8-6 = dst mode.
        ///
        /// Musashi masks:
        ///   Byte: 0001 xxx mmm XXXXXX  (top nibble = 0x1)
        ///   Long: 0010 xxx mmm XXXXXX  (top nibble = 0x2)
        ///   Word: 0011 xxx mmm XXXXXX  (top nibble = 0x3)
        /// </summary>
        [Opcode(Mask = 0xF000, Match = 0x1000, Mnemonic = "MOVE", Cpu = CpuLevel.M68000, BaseCycles = 4, SourceEA = ValidEA.Data, DestEA = ValidEA.DataAlterable)]
        [Opcode(Mask = 0xF000, Match = 0x2000, Mnemonic = "MOVE", Cpu = CpuLevel.M68000, BaseCycles = 4, SourceEA = ValidEA.All, DestEA = ValidEA.Alterable)]
        [Opcode(Mask = 0xF000, Match = 0x3000, Mnemonic = "MOVE", Cpu = CpuLevel.M68000, BaseCycles = 4, SourceEA = ValidEA.All, DestEA = ValidEA.Alterable)]
        internal static void OpMOVE(ref CpuState cpu, ushort opcode)
        {
            // Extract size from bits 13-12
            int sizeField = (opcode >> 12) & 3;

            // Map size field: 01=byte, 10=long, 11=word
            OperationSize size;
            switch (sizeField)
            {
                case 1: size = OperationSize.Byte; break;
                case 2: size = OperationSize.Long; break;
                case 3: size = OperationSize.Word; break;
                default:
                    // Size 00 is not a valid MOVE — let it fall through to ILLEGAL
                    cpu.PendingTrap = TrapVector.IllegalInstruction;
                    return;
            }

            // Source EA: mode = bits 5-3, register = bits 2-0
            AddressingMode srcMode = EADecoder.GetMode(opcode);
            int srcReg = EADecoder.GetRegister(opcode);

            // Destination EA: register = bits 11-9, mode = bits 8-6 (REVERSED from source!)
            int dstReg = (opcode >> 9) & 7;
            int dstModeField = (opcode >> 6) & 7;
            AddressingMode dstMode = (AddressingMode)dstModeField;

            // Check for MOVEA (destination mode = AddrRegDirect)
            // MOVEA has different flag behavior — delegate to MOVEA handler
            if (dstMode == AddressingMode.AddrRegDirect)
            {
                // MOVEA: word sign-extends, long direct copy, no flags affected
                OpMOVEA_Internal(ref cpu, srcMode, srcReg, dstReg, size);
                return;
            }

            // Read source value (adds source EA cycles)
            uint result = EAExecute.ReadEA(ref cpu, srcMode, srcReg, size);

            // Add destination EA cycles.
            // MOVE dest costs are same as source EXCEPT -(An) which saves 2 cycles
            // (pre-decrement overlaps with data transfer on writes).
#if CYCLE_ACCURATE
            EACycles.Add(ref cpu, dstMode, dstReg, size);
            if (dstMode == AddressingMode.PreDecrement)
            {
                cpu.Cycles -= 2;
            }
#endif

            // Write to destination
            EAExecute.WriteEA(ref cpu, dstMode, dstReg, size, result);

            // Set flags: N, Z from result; V, C cleared; X unchanged
            FlagHelpers.SetFlagsLogic(ref cpu, result, size);

            // Base cycles
#if CYCLE_ACCURATE
            cpu.Cycles += 4;
#endif
        }

        /// <summary>
        /// Internal MOVEA handler — called when MOVE destination is an address register.
        /// MOVEA.W sign-extends 16-bit to 32-bit. MOVEA.L copies directly.
        /// No flags are affected.
        /// </summary>
        private static void OpMOVEA_Internal(ref CpuState cpu, AddressingMode srcMode, int srcReg, int dstReg, OperationSize size)
        {
            uint value = EAExecute.ReadEA(ref cpu, srcMode, srcReg, size);

            // MOVEA.W: sign-extend 16-bit to 32-bit
            if (size == OperationSize.Word)
            {
                value = FlagHelpers.SignExtend16(value);
            }

            // Address register writes are always 32-bit
            RegisterAccess.WriteA(ref cpu, dstReg, value);

            // MOVEA does NOT affect flags
#if CYCLE_ACCURATE
            cpu.Cycles += 4;
#endif
        }
