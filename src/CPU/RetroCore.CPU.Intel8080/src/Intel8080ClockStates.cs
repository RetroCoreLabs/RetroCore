//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.CPU.Intel8080
{
    /// <summary>
    /// Clock states one opcode takes on the 8080 and on the 8085. A conditional instruction has the
    /// count for "not taken"; its handler adds the rest when it is taken.
    /// </summary>
    /// <remarks>
    /// <para>
    /// 8085: Intel, MCS-80/85 Family User's Manual, January 1983, table 5-1 on page 5-19, and the
    /// States line of each instruction on pages 5-4 to 5-18. The two agree everywhere.
    /// </para>
    /// <para>
    /// 8080: the same table and pages, and Intel, 8080 Microcomputer Systems User's Manual, September
    /// 1975, the summary on page 4-15 and the States lines on pages 4-4 to 4-14. They agree everywhere.
    /// </para>
    /// <para>
    /// Ten opcodes have no line in Intel's books. Their 8085 counts are from Tundra, 8000 Series
    /// Components Manual, 1996, table 2-10 on page 2-16, which describes the CA80C85B; that Intel's own
    /// 8085 takes the same is not documented. Their 8080 counts, and those of 20 and 30 (RIM and SIM,
    /// which are 8085 only), are worked out, not documented: each takes what the instruction it acts
    /// as takes.
    /// </para>
    /// </remarks>
    /// <param name="On8080">
    /// States on the 8080.
    /// </param>
    /// <param name="On8085">
    /// States on the 8085.
    /// </param>
    internal readonly record struct Intel8080ClockStates(byte On8080, byte On8085)
    {
        /// <summary>
        /// The register number that stands for the memory byte HL points at (M).
        /// </summary>
        private const int Memory = 0b110;

        /// <summary>
        /// Gives the states of an opcode. Called once for each opcode when the instruction table is
        /// built, never while instructions run.
        /// </summary>
        /// <param name="opcode">
        /// The opcode.
        /// </param>
        /// <returns>
        /// The states on both processors.
        /// </returns>
        internal static Intel8080ClockStates Of(byte opcode)
        {
            // The code is made of three fields, as the manual prints it: 2 bits, DDD and SSS.
            int destination = (opcode >> 3) & 7;
            int source = opcode & 7;

            return (opcode >> 6) switch
            {
                0b00 => OfLoadsAndCounts(opcode, destination, source),
                0b01 => OfMove(destination, source),
                0b10 => OfAccumulatorWith(source),
                _ => OfBranchStackAndControl(opcode, source),
            };
        }

        /// <summary>
        /// 01 DDD SSS: MOV, and HLT where "MOV M,M" would be.
        /// </summary>
        private static Intel8080ClockStates OfMove(int destination, int source)
        {
            if (destination == Memory && source == Memory)
            {
                return new(7, 5); // HLT
            }

            return destination == Memory || source == Memory
                ? new(7, 7)  // MOV M,r  MOV r,M
                : new(5, 4); // MOV r,r
        }

        /// <summary>
        /// 10 xxx SSS: ADD, ADC, SUB, SBB, ANA, XRA, ORA and CMP.
        /// </summary>
        private static Intel8080ClockStates OfAccumulatorWith(int source)
        {
            return source == Memory ? new(7, 7) : new(4, 4);
        }

        /// <summary>
        /// 00 xxx xxx: immediate loads, direct loads and stores, counting, DAD, rotates.
        /// </summary>
        private static Intel8080ClockStates OfLoadsAndCounts(byte opcode, int destination, int source)
        {
            switch (source)
            {
                case 0b000:
                    return opcode switch
                    {
                        0x00 => new(4, 4), // NOP

                        // On the 8080 the rest act as NOP: 4, worked out, not documented.
                        0x20 or 0x30 => new(4, 4), // RIM  SIM
                        0x10 => new(4, 7),         // ARHL (Tundra)
                        _ => new(4, 10),           // 08 DSUB  18 RDEL  28 LDHI  38 LDSI (Tundra)
                    };
                case 0b001:
                    return new(10, 10); // LXI rp  DAD rp
                case 0b010:
                    return opcode switch
                    {
                        0x22 or 0x2A => new(16, 16), // SHLD  LHLD
                        0x32 or 0x3A => new(13, 13), // STA  LDA
                        _ => new(7, 7),              // STAX B,D  LDAX B,D
                    };
                case 0b011:
                    return new(5, 6); // INX rp  DCX rp
                case 0b100:
                case 0b101:
                    return destination == Memory
                        ? new(10, 10) // INR M  DCR M
                        : new(5, 4);  // INR r  DCR r
                case 0b110:
                    return destination == Memory
                        ? new(10, 10) // MVI M
                        : new(7, 7);  // MVI r
                default:
                    return new(4, 4); // RLC  RRC  RAL  RAR  DAA  CMA  STC  CMC
            }
        }

        /// <summary>
        /// 11 xxx xxx: jumps, calls, returns, stack, immediate arithmetic, I/O and control.
        /// </summary>
        private static Intel8080ClockStates OfBranchStackAndControl(byte opcode, int source)
        {
            switch (source)
            {
                case 0b000:
                    return new(5, 6); // Rcc not taken; taken 11 and 12
                case 0b001:
                    return opcode switch
                    {
                        0xE9 or 0xF9 => new(5, 6), // PCHL  SPHL
                        0xD9 => new(10, 10),       // 8080: acts as RET, worked out. 8085: SHLX (Tundra)
                        _ => new(10, 10),          // POP rp  POP PSW  RET
                    };
                case 0b010:
                    return new(10, 7); // Jcc not taken; taken 10 and 10
                case 0b011:
                    return opcode switch
                    {
                        0xC3 => new(10, 10),         // JMP
                        0xCB => new(10, 6),          // 8080: acts as JMP, worked out. 8085: RSTV not taken; taken 12 (Tundra)
                        0xD3 or 0xDB => new(10, 10), // OUT  IN
                        0xE3 => new(18, 16),         // XTHL
                        _ => new(4, 4),              // XCHG  DI  EI
                    };
                case 0b100:
                    return new(11, 9); // Ccc not taken; taken 17 and 18
                case 0b101:
                    return opcode switch
                    {
                        0xCD => new(17, 18), // CALL

                        // On the 8080 these three act as CALL: 17, worked out, not documented.
                        0xDD or 0xFD => new(17, 7), // JNUI  JUI not taken; taken 10 (Tundra)
                        0xED => new(17, 10),        // LHLX (Tundra)
                        _ => new(11, 12),           // PUSH rp  PUSH PSW
                    };
                case 0b110:
                    return new(7, 7); // ADI  ACI  SUI  SBI  ANI  XRI  ORI  CPI
                default:
                    return new(11, 12); // RST n
            }
        }
    }
}
