//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions;
using RetroCore.Abstractions.Memory;

namespace RetroCore.Machines.Base.Cassette
{
    /// <summary>
    /// Where the tape read routines of one BASIC ROM are, and what they look like: the description
    /// <see cref="CasRomQuickLoader"/> works from.
    /// </summary>
    /// <remarks>
    /// <para><b>Sources</b></para>
    /// Two ROM listings, named below by these short names:
    ///  - DRL: the Dragon ROM disassembly, https://github.com/prime6809/DragonRom, DragonROM.asm with the names of
    ///    defs/romdefs.asm: ReadCasInBit to CasReadLeader ($BD8A to $BE11 in the Dragon 32) and the delay loop at
    ///    $BBC8.
    ///  - CBU: Spectral Associates, "Color BASIC Unravelled II", in the edition revised by Walter K. Zydhek on
    ///    26 December 1999, appendix B pages B11 to B13: the listing of Color BASIC 1.2 from $A749 to $A7D7, and
    ///    pages B1 and B2 for the names of the bytes in the direct page.
    /// <para><b>The routines</b></para>
    /// Both ROMs hold the same four routines with the same instructions; the order in the ROM, the bytes of the
    /// direct page and a few details differ:
    ///  - Bit in (DRL CasBitIn, CBU LA755): times one cycle of the tape signal with the period counter and
    ///    compares it with the middle between the two tones.
    ///  - Byte in (DRL CasByteIn, CBU LA749): eight times bit in, each bit rotated into A.
    ///  - The wait after the motor is switched on (DRL CasMotorOn from its LDX, CBU LA7D1): X is loaded from a
    ///    word of the direct page and counted down to zero.
    ///  - The search for the leader (DRL CasReadLeader from $BDED, CBU CASON from LA782): half cycles are timed
    ///    until 96 pairs of a short and a long one came in a row, and the order of the pair is stored as the phase.
    /// A description is only made when the bytes of the ROM are the bytes of the listing
    /// (<see cref="ForDragonBasic"/>, <see cref="ForColorBasic"/>), so every address in it is an address of a
    /// routine that is known byte by byte.
    /// <para><b>ROMs whose bytes were compared</b></para>
    /// The Dragon 32 ROM, both ROMs of the Dragon 64, Color BASIC 1.2 and 1.3, and the Color BASIC part of the
    /// Color Computer 3 ROM. UNKNOWN: Color BASIC 1.0 and 1.1; a ROM with other bytes gets no description.
    /// </remarks>
    public sealed class CasRomRoutines
    {
        // DRL, ReadCasInBit ($BD8A) to the RTS of CasBitIn ($BDAC).
        private static readonly byte[] s_dragonBit =
        {
            0x0C, 0x82, 0xF6, 0xFF, 0x20, 0x56, 0x39, 0x0F, 0x82, 0x0D, 0x84, 0x26, 0x07, 0x8D, 0x07, 0x8D,
            0xEF, 0x24, 0xFC, 0x39, 0x8D, 0xF9, 0x8D, 0xE8, 0x25, 0xFC, 0x39, 0x8D, 0xEA, 0xD6, 0x82, 0x5A,
            0xD1, 0x92, 0x39,
        };

        // DRL, CasByteIn ($BDAD to $BDB8).
        private static readonly byte[] s_dragonByte =
        {
            0x86, 0x08, 0x97, 0x83, 0x8D, 0xF2, 0x46, 0x0A, 0x83, 0x26, 0xF9, 0x39,
        };

        // DRL, the two routines that time one half cycle for the leader search ($BDB9 to $BDCE).
        private static readonly byte[] s_dragonMeasure =
        {
            0x0F, 0x82, 0x8D, 0xE3, 0x20, 0x04, 0x0F, 0x82, 0x8D, 0xD6, 0xD6, 0x82, 0xD1, 0x94, 0x22, 0x03,
            0xD1, 0x93, 0x39, 0x0F, 0x83, 0x39,
        };

        // DRL, the end of CasMotorOn ($BDD7): LDX CasMotorDelay and the opcode of the LBRA to the delay loop. The two
        // bytes after it are the distance to the loop, which is not the same in every ROM.
        private static readonly byte[] s_dragonMotor = { 0x9E, 0x95, 0x16 };

        // DRL, the loop of CasReadLeader ($BDED to $BE11).
        private static readonly byte[] s_dragonLeader =
        {
            0x8D, 0xA8, 0x8D, 0xC8, 0x22, 0x0C, 0x8D, 0xCA, 0x25, 0x0C, 0x0C, 0x83, 0x96, 0x83, 0x81, 0x60,
            0x20, 0x0E, 0x8D, 0xBE, 0x22, 0xEC, 0x8D, 0xB4, 0x25, 0xEC, 0x0A, 0x83, 0x96, 0x83, 0x8B, 0x60,
            0x26, 0xDE, 0x97, 0x84, 0x39,
        };

        // DRL, the delay loop ($BBC8): LEAX -1,X ; BNE ; RTS.
        private static readonly byte[] s_delayLoop = { 0x30, 0x1F, 0x26, 0xFC, 0x39 };

        // CBU page B12, LA749 to $A754: a byte from the tape.
        private static readonly byte[] s_colorByte =
        {
            0x86, 0x08, 0x97, 0x82, 0x8D, 0x06, 0x46, 0x0A, 0x82, 0x26, 0xF9, 0x39,
        };

        // CBU pages B12 and B13, LA755 to $A77B: a bit from the tape, the timing loop and the read of the input.
        private static readonly byte[] s_colorBit =
        {
            0x8D, 0x06, 0xD6, 0x83, 0x5A, 0xD1, 0x8F, 0x39, 0x0F, 0x83, 0x0D, 0x84, 0x26, 0x10, 0x8D, 0x07,
            0x25, 0xFC, 0x8D, 0x03, 0x24, 0xFC, 0x39, 0x0C, 0x83, 0xF6, 0xFF, 0x20, 0x56, 0x39, 0x8D, 0xF7,
            0x24, 0xFC, 0x8D, 0xF3, 0x25, 0xFC, 0x39,
        };

        // CBU page B13, LA782 to $A7BC: the loop of CASON and the two routines that time one half cycle.
        private static readonly byte[] s_colorLeader =
        {
            0x8D, 0xDF, 0x8D, 0x27, 0x22, 0x0F, 0x8D, 0x1D, 0x25, 0x0F, 0x0A, 0x82, 0x96, 0x82, 0x81, 0xA0,
            0x26, 0xEE, 0x97, 0x84, 0x39, 0x8D, 0x0E, 0x22, 0xE9, 0x8D, 0x10, 0x25, 0xE9, 0x0C, 0x82, 0x96,
            0x82, 0x80, 0x60, 0x20, 0xEB, 0x0F, 0x83, 0x8D, 0xBC, 0x20, 0x04, 0x0F, 0x83, 0x8D, 0xC6, 0xD6,
            0x83, 0xD1, 0x90, 0x22, 0x03, 0xD1, 0x91, 0x39, 0x0F, 0x82, 0x39,
        };

        // CBU page B13, LA7D1 to $A7D7: LDX ZERO and the delay loop.
        private static readonly byte[] s_colorDelay = { 0x9E, 0x8A, 0x30, 0x1F, 0x26, 0xFC, 0x39 };

        // Offset in a Dragon BASIC ROM of the jump table entry "JMP CasBitIn" (DRL, L8027).
        private const int DragonBitInJump = 0x27;

        // Address of the word that points to CASON in Color BASIC (CBU page B1, CSRDON at $A004).
        private const int ColorCasOnVector = 0xA004;

        // The bytes each step-over relies on, as pieces of ROM: what is compared with memory when the routines may
        // run from RAM.
        private readonly Piece[] _bitPieces;
        private readonly Piece[] _bytePieces;
        private readonly Piece[] _delayPieces;
        private readonly Piece[] _leaderPieces;

        private CasRomRoutines(
            string name, ushort bitIn, ushort byteIn, ushort motorDelay, ushort leaderSearch,
            Piece[] bitPieces, Piece[] bytePieces, Piece[] delayPieces, Piece[] leaderPieces)
        {
            Name = name;
            BitIn = bitIn;
            ByteIn = byteIn;
            MotorDelay = motorDelay;
            LeaderSearch = leaderSearch;
            _bitPieces = bitPieces;
            _bytePieces = bytePieces;
            _delayPieces = delayPieces;
            _leaderPieces = leaderPieces;
        }

        /// <summary>
        /// The listing the routines are known from: "Dragon BASIC" or "Color BASIC".
        /// </summary>
        public string Name { get; }

        /// <summary>
        /// The address of the first instruction of the bit in routine.
        /// </summary>
        public ushort BitIn { get; }

        /// <summary>
        /// The address of the first instruction of the byte in routine.
        /// </summary>
        public ushort ByteIn { get; }

        /// <summary>
        /// The address of the instruction that loads the count of the wait after the motor is switched on.
        /// </summary>
        public ushort MotorDelay { get; }

        /// <summary>
        /// The address of the first instruction of the loop that searches for the leader.
        /// </summary>
        public ushort LeaderSearch { get; }

        // ── The direct page (DRL defs/romdefs.asm; CBU pages B1 and B2) ──────────────────────────
        // The period counter (DRL CasTemp $82, CBU CPERTM $83).
        internal byte Timer { get; private init; }

        // The bit counter of byte in and the counter of the leader search (DRL CasBitCount $83, CBU CPULWD $82).
        internal byte Count { get; private init; }

        // Which edge the bits start on; the leader search stores it (DRL CasPhaseFlag, CBU CBTPHA; $84 in both).
        internal byte Phase { get; private init; }

        // The middle between the two tones, which bit in compares with (DRL CasPartrt $92, CBU CMPMID $8F).
        internal byte Middle { get; private init; }

        // The limit the leader search compares a half cycle with first: above it the counter starts again
        // (DRL $94, CBU CMP0 $90), and the limit it compares with after that (DRL $93, CBU CMP1 $91). The two
        // names in the comments of DRL do not agree with each other, so only the addresses are used here.
        internal byte FirstLimit { get; private init; }

        internal byte SecondLimit { get; private init; }

        // The word the wait after motor on loads into X (DRL CasMotorDelay $95, CBU ZERO $8A).
        internal byte DelayWord { get; private init; }

        // ── The timing loop ──────────────────────────────────────────────────────────────────────
        // The two waits of one cycle when the phase byte is zero, and when it is not.
        internal WaitPair LowThenHigh { get; private init; }

        internal WaitPair HighThenLow { get; private init; }

        // ── Byte in ──────────────────────────────────────────────────────────────────────────────
        // The BSR to bit in inside byte in.
        internal ushort ByteLoop { get; private init; }

        // ── The leader search ────────────────────────────────────────────────────────────────────
        // The two routines that time one half cycle: the one that waits for low and the one that waits for high,
        // the wait loop each calls, and which of the two ends with a BRA to the part they share.
        internal ushort MeasureLow { get; private init; }

        internal ushort MeasureHigh { get; private init; }

        internal ushort MeasureLowLoop { get; private init; }

        internal ushort MeasureHighLoop { get; private init; }

        internal bool BranchAfterMeasureLow { get; private init; }

        // The five calls of the loop, in the order of the Dragon listing:
        //   Call0  BSR the two waits (low, then high)
        //   Call1  BSR measure low  ; BHI Call3
        //   Call2  BSR measure high ; BCS Call4 ; first end
        //   Call3  BSR measure high ; BHI Call1
        //   Call4  BSR measure low  ; BCS Call2 ; second end
        internal ushort Call1 { get; private init; }

        internal ushort Call2 { get; private init; }

        internal ushort Call3 { get; private init; }

        internal ushort Call4 { get; private init; }

        // The first end counts up (Dragon: INC, CMPA #$60) or down (Color BASIC: DEC, CMPA #$A0).
        internal bool FirstEndCountsUp { get; private init; }

        internal byte FirstEndCompare { get; private init; }

        // The second end counts the other way and then adds (Dragon: ADDA #$60) or subtracts (Color BASIC:
        // SUBA #$60).
        internal bool SecondEndAdds { get; private init; }

        internal byte SecondEndValue { get; private init; }

        // Which end has a BRA to the BNE that closes the loop: the first in the Dragon, the second in Color BASIC.
        internal bool BranchAfterFirstEnd { get; private init; }

        // ── The wait after motor on ──────────────────────────────────────────────────────────────
        // True when an LBRA leads from the LDX to the delay loop (Dragon); false when the loop follows the LDX.
        internal bool LongBranchToDelay { get; private init; }

        /// <summary>
        /// Describes the tape routines of a Dragon BASIC ROM, found through the jump table at its start.
        /// </summary>
        /// <param name="rom">
        /// A 16 KB Dragon BASIC ROM.
        /// </param>
        /// <param name="romBase">
        /// The CPU address the ROM is mapped at ($8000, or $C000 for the second ROM of the Dragon 64).
        /// </param>
        /// <returns>
        /// The description, or null when the ROM does not hold the routines of the listing.
        /// </returns>
        public static CasRomRoutines? ForDragonBasic(byte[]? rom, int romBase)
        {
            if (rom == null || rom.Length < DragonBitInJump + 3 || rom[DragonBitInJump] != 0x7E)
            {
                return null;
            }

            // E is CasBitIn; every other address is at a fixed distance in the listing.
            int e = (rom[DragonBitInJump + 1] << 8) | rom[DragonBitInJump + 2];
            int motor = e + 0x32;
            if (!Holds(rom, romBase, e - 0x1B, s_dragonBit) || !Holds(rom, romBase, e + 0x08, s_dragonByte)
                || !Holds(rom, romBase, e + 0x14, s_dragonMeasure) || !Holds(rom, romBase, motor, s_dragonMotor)
                || !Holds(rom, romBase, e + 0x48, s_dragonLeader))
            {
                return null;
            }

            // LBRA: the target is the address after the instruction plus the signed word.
            int at = motor + 3 - romBase;
            int loop = (motor + 5 + ((rom[at] << 8) | rom[at + 1])) & 0xFFFF;
            if (!Holds(rom, romBase, loop, s_delayLoop))
            {
                return null;
            }

            Piece bit = new Piece(e - 0x1B, s_dragonBit);
            Piece[] delay =
            {
                new Piece(motor, s_dragonMotor),
                new Piece(motor + 3, new[] { rom[at], rom[at + 1] }),
                new Piece(loop, s_delayLoop),
            };
            return new CasRomRoutines(
                "Dragon BASIC", (ushort)e, (ushort)(e + 0x08), (ushort)motor, (ushort)(e + 0x48),
                new[] { bit },
                new[] { bit, new Piece(e + 0x08, s_dragonByte) },
                delay,
                new[] { bit, new Piece(e + 0x14, s_dragonMeasure), new Piece(e + 0x48, s_dragonLeader) })
            {
                Timer = 0x82,
                Count = 0x83,
                Phase = 0x84,
                Middle = 0x92,
                FirstLimit = 0x94,
                SecondLimit = 0x93,
                DelayWord = 0x95,

                // LBD97: BSR LBDA0 (low) ; LBD99: wait for high. LBD9E: BSR LBD99 (high) ; LBDA0: wait for low.
                LowThenHigh = new WaitPair(true, (ushort)(e - 0x05), (ushort)(e - 0x0C), false),
                HighThenLow = new WaitPair(true, (ushort)(e - 0x0C), (ushort)(e - 0x05), true),
                ByteLoop = (ushort)(e + 0x0C),
                MeasureLow = (ushort)(e + 0x14),
                MeasureHigh = (ushort)(e + 0x1A),
                MeasureLowLoop = (ushort)(e - 0x05),
                MeasureHighLoop = (ushort)(e - 0x0C),
                BranchAfterMeasureLow = true,
                Call1 = (ushort)(e + 0x4A),
                Call2 = (ushort)(e + 0x4E),
                Call3 = (ushort)(e + 0x5A),
                Call4 = (ushort)(e + 0x5E),
                FirstEndCountsUp = true,
                FirstEndCompare = 0x60,
                SecondEndAdds = true,
                SecondEndValue = 0x60,
                BranchAfterFirstEnd = true,
                LongBranchToDelay = true,
            };
        }

        /// <summary>
        /// Describes the tape routines of Color BASIC, found through the word at $A004 that points to CASON.
        /// </summary>
        /// <param name="rom">
        /// A ROM that holds Color BASIC at $A000: the 8 KB ROM, a 16 KB image with Extended Color BASIC in front, or
        /// the 32 KB ROM of the Color Computer 3.
        /// </param>
        /// <param name="romBase">
        /// The CPU address of the first byte of <paramref name="rom"/> ($A000 or $8000).
        /// </param>
        /// <returns>
        /// The description, or null when the ROM does not hold the routines of the listing.
        /// </returns>
        public static CasRomRoutines? ForColorBasic(byte[]? rom, int romBase)
        {
            int vector = ColorCasOnVector - romBase;
            if (rom == null || vector < 0 || vector + 2 > rom.Length)
            {
                return null;
            }

            // C is CASON ($A77C in Color BASIC 1.2); every other address is at a fixed distance in the listing.
            int c = (rom[vector] << 8) | rom[vector + 1];
            if (!Holds(rom, romBase, c - 0x33, s_colorByte) || !Holds(rom, romBase, c - 0x27, s_colorBit)
                || !Holds(rom, romBase, c + 0x06, s_colorLeader) || !Holds(rom, romBase, c + 0x55, s_colorDelay))
            {
                return null;
            }

            Piece bit = new Piece(c - 0x27, s_colorBit);
            return new CasRomRoutines(
                "Color BASIC", (ushort)(c - 0x27), (ushort)(c - 0x33), (ushort)(c + 0x55), (ushort)(c + 0x06),
                new[] { bit },
                new[] { bit, new Piece(c - 0x33, s_colorByte) },
                new[] { new Piece(c + 0x55, s_colorDelay) },
                new[] { bit, new Piece(c + 0x06, s_colorLeader) })
            {
                Count = 0x82,
                Timer = 0x83,
                Phase = 0x84,
                Middle = 0x8F,
                FirstLimit = 0x90,
                SecondLimit = 0x91,
                DelayWord = 0x8A,

                // LA763: wait for low ; LA767: wait for high. LA773: wait for high ; LA777: wait for low.
                LowThenHigh = new WaitPair(false, (ushort)(c - 0x19), (ushort)(c - 0x15), false),
                HighThenLow = new WaitPair(false, (ushort)(c - 0x09), (ushort)(c - 0x05), true),
                ByteLoop = (ushort)(c - 0x2F),
                MeasureHigh = (ushort)(c + 0x2B),
                MeasureLow = (ushort)(c + 0x31),
                MeasureHighLoop = (ushort)(c - 0x15),
                MeasureLowLoop = (ushort)(c - 0x05),
                BranchAfterMeasureLow = false,
                Call1 = (ushort)(c + 0x08),
                Call2 = (ushort)(c + 0x0C),
                Call3 = (ushort)(c + 0x1B),
                Call4 = (ushort)(c + 0x1F),
                FirstEndCountsUp = false,
                FirstEndCompare = 0xA0,
                SecondEndAdds = false,
                SecondEndValue = 0x60,
                BranchAfterFirstEnd = false,
                LongBranchToDelay = false,
            };
        }

        /// <summary>
        /// Compares the bytes one step-over relies on with what the CPU would read there now.
        /// </summary>
        /// <remarks>
        /// For a machine whose BASIC may run from RAM, where the bytes can be changed. The reads are debugger reads:
        /// they change nothing in a chip.
        /// </remarks>
        /// <param name="bus">
        /// The machine's bus.
        /// </param>
        /// <param name="step">
        /// The step-over: exactly one of <see cref="CasRomSteps"/>.
        /// </param>
        /// <returns>
        /// True when every byte is the byte of the listing.
        /// </returns>
        public bool IsInMemory(ISystemBus bus, CasRomSteps step)
        {
            Piece[] pieces = step switch
            {
                CasRomSteps.Bit => _bitPieces,
                CasRomSteps.Byte => _bytePieces,
                CasRomSteps.MotorDelay => _delayPieces,
                _ => _leaderPieces,
            };
            for (int p = 0; p < pieces.Length; p++)
            {
                byte[] bytes = pieces[p].Bytes;
                uint address = pieces[p].Address;
                for (int i = 0; i < bytes.Length; i++)
                {
                    if (bus.ReadMemory(address + (uint)i, ReadFlags.Debugger) != bytes[i])
                    {
                        return false;
                    }
                }
            }

            return true;
        }

        // True when the ROM holds these bytes at this CPU address.
        private static bool Holds(byte[] rom, int romBase, int address, byte[] bytes)
        {
            int start = address - romBase;
            if (start < 0 || start + bytes.Length > rom.Length)
            {
                return false;
            }

            for (int i = 0; i < bytes.Length; i++)
            {
                if (rom[start + i] != bytes[i])
                {
                    return false;
                }
            }

            return true;
        }

        // The two waits that time one cycle of the tape signal. Each wait is the pair "BSR read the input ; branch
        // back" at the address given. Nested: the first wait is called with a BSR whose return address is the second
        // wait (Dragon); otherwise the first wait runs on into the second (Color BASIC).
        internal readonly struct WaitPair
        {
            public readonly bool Nested;
            public readonly ushort First;
            public readonly ushort Second;
            public readonly bool FirstForHigh;

            public WaitPair(bool nested, ushort first, ushort second, bool firstForHigh)
            {
                Nested = nested;
                First = first;
                Second = second;
                FirstForHigh = firstForHigh;
            }
        }

        // Bytes of a routine and the CPU address they are at.
        private readonly struct Piece
        {
            public readonly uint Address;
            public readonly byte[] Bytes;

            public Piece(int address, byte[] bytes)
            {
                Address = (uint)address;
                Bytes = bytes;
            }
        }
    }
}
