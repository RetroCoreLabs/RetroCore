//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Runtime.CompilerServices;

namespace RetroCore.CPU.Microcode.ND500UC
{
    /// <summary>
    /// One named bit field of the classic ND-500 144-bit microword.
    /// </summary>
    /// <remarks>
    /// Bit numbering: bit 143 is the MSB of control-store part CS8; the word is stored
    /// as nine 16-bit parts CS8 (bits 143-128) down to CS0 (bits 15-0), big-endian per
    /// part (the PACKED18 on-disk format).
    /// </remarks>
    public readonly struct MicroField
    {
        /// <summary>
        /// The field name as printed in the NORD-500 MICROPROGRAM FORMAT chart /
        /// microcode-500-def.json.
        /// </summary>
        public readonly string Name;

        /// <summary>
        /// The highest (most significant) bit of the field, 0..143.
        /// </summary>
        public readonly int HighBit;

        /// <summary>
        /// The lowest (least significant) bit of the field, 0..143.
        /// </summary>
        public readonly int LowBit;

        /// <summary>
        /// The field width in bits.
        /// </summary>
        public int Width => HighBit - LowBit + 1;

        /// <summary>
        /// Creates a field descriptor.
        /// </summary>
        /// <param name="name">
        /// The field name.
        /// </param>
        /// <param name="highBit">
        /// The highest bit of the field.
        /// </param>
        /// <param name="lowBit">
        /// The lowest bit of the field.
        /// </param>
        public MicroField(string name, int highBit, int lowBit)
        {
            Name = name;
            HighBit = highBit;
            LowBit = lowBit;
        }
    }

    /// <summary>
    /// 144-bit extraction/insertion helpers over the three-part raw word storage
    /// (bits 143-80 / 79-16 / 15-0, matching the 18-byte PACKED18 record).
    /// </summary>
    public static class Bits144
    {
        /// <summary>
        /// Extracts a field, right-aligned.
        /// </summary>
        /// <param name="hi">
        /// Raw bits 143-80 (image bytes 0-7, big-endian).
        /// </param>
        /// <param name="mid">
        /// Raw bits 79-16 (image bytes 8-15).
        /// </param>
        /// <param name="arg">
        /// Raw bits 15-0 (image bytes 16-17, control-store part CS0).
        /// </param>
        /// <param name="field">
        /// The field to extract.
        /// </param>
        /// <returns>
        /// The field value, right-aligned.
        /// </returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static ulong Extract(ulong hi, ulong mid, ushort arg, in MicroField field)
        {
            // 144 bits do NOT fit a UInt128 (and C# UInt128 shifts wrap at 128), so
            // the word is sliced part-wise: arg = bits 15-0, mid = bits 79-16,
            // hi = bits 143-80. Decode-time only - the execution loop reads the
            // pre-decoded Microword, never this.
            ulong value = 0;
            value |= SlicePart(arg, 16, 0, field.LowBit, field.HighBit);
            value |= SlicePart(mid, 64, 16, field.LowBit, field.HighBit);
            value |= SlicePart(hi, 64, 80, field.LowBit, field.HighBit);
            return value;
        }

        /// <summary>
        /// Extracts the overlap of a field [low..high] with one storage part, already
        /// shifted into the field's right-aligned position.
        /// </summary>
        /// <param name="part">
        /// The raw part value (right-aligned).
        /// </param>
        /// <param name="partBits">
        /// The number of significant bits in the part (16 or 64).
        /// </param>
        /// <param name="partBase">
        /// The absolute bit number of the part's bit 0.
        /// </param>
        /// <param name="low">
        /// The field's lowest absolute bit.
        /// </param>
        /// <param name="high">
        /// The field's highest absolute bit.
        /// </param>
        /// <returns>
        /// The part's contribution to the right-aligned field value.
        /// </returns>
        private static ulong SlicePart(ulong part, int partBits, int partBase, int low, int high)
        {
            int overlapLow = low > partBase ? low : partBase;
            int overlapHigh = high < partBase + partBits - 1 ? high : partBase + partBits - 1;
            if (overlapLow > overlapHigh)
            {
                return 0;
            }
            int width = overlapHigh - overlapLow + 1;
            ulong mask = width >= 64 ? ulong.MaxValue : (1UL << width) - 1;
            ulong bits = (part >> (overlapLow - partBase)) & mask;
            return bits << (overlapLow - low);
        }

        /// <summary>
        /// Inserts a right-aligned value into a field (test helper - the CPU never
        /// writes microwords field-wise).
        /// </summary>
        /// <param name="hi">
        /// Raw bits 143-80, updated in place.
        /// </param>
        /// <param name="mid">
        /// Raw bits 79-16, updated in place.
        /// </param>
        /// <param name="arg">
        /// Raw bits 15-0, updated in place.
        /// </param>
        /// <param name="highBit">
        /// The highest bit of the target field.
        /// </param>
        /// <param name="lowBit">
        /// The lowest bit of the target field.
        /// </param>
        /// <param name="value">
        /// The value to insert, right-aligned.
        /// </param>
        public static void Insert(ref ulong hi, ref ulong mid, ref ushort arg, int highBit, int lowBit, ulong value)
        {
            // Part-wise insertion, mirroring Extract (144 bits do not fit a UInt128).
            ulong argWide = arg;
            InsertPart(ref argWide, 16, 0, lowBit, highBit, value);
            InsertPart(ref mid, 64, 16, lowBit, highBit, value);
            InsertPart(ref hi, 64, 80, lowBit, highBit, value);
            arg = (ushort)argWide;
        }

        private static void InsertPart(ref ulong part, int partBits, int partBase, int low, int high, ulong value)
        {
            int overlapLow = low > partBase ? low : partBase;
            int overlapHigh = high < partBase + partBits - 1 ? high : partBase + partBits - 1;
            if (overlapLow > overlapHigh)
            {
                return;
            }
            int width = overlapHigh - overlapLow + 1;
            ulong mask = width >= 64 ? ulong.MaxValue : (1UL << width) - 1;
            ulong bits = (value >> (overlapLow - low)) & mask;
            part = (part & ~(mask << (overlapLow - partBase))) | (bits << (overlapLow - partBase));
        }
    }

    /// <summary>
    /// The canonical, non-overlapping field partition of the ND-500 144-bit microword,
    /// bits 143 down to 32, copied from the round-trip-PROVEN
    /// <c>ND500Fields.cs</c> in the ND110Compile assembler (which in turn comes from the
    /// NORD-500 MICROPROGRAM FORMAT chart, the ND-05.012.01 Micro Program Guide ch. 3
    /// and Appendix A of ND-30.013.02).
    /// </summary>
    /// <remarks>
    /// <para>
    /// Bits 31-0 are NOT part of the partition: they are the argument area (long
    /// argument bits 31-0 / CSA jump address bits 29-16 / short argument bits 15-0),
    /// exposed here as the overlay fields <see cref="Larg"/>, <see cref="CsaAddress"/>,
    /// <see cref="ShortArgument"/>, <see cref="Ea1Inh"/> and <see cref="Ea2Inh"/>.
    /// </para>
    /// <para>
    /// Bit 143 is ODD PARITY over the whole 144-bit word - empirically verified for all
    /// 8192 words of CONT-STORE-10611 (FIELD-EXTRACTION-NOTES.md, 2026-08-10).
    /// </para>
    /// </remarks>
    public static class MicroFields
    {
        /// <summary>Bit 143: control-store parity, ODD over the full 144-bit word.</summary>
        public static readonly MicroField Parity = new MicroField("PARITY", 143, 143);

        /// <summary>Bit 142: spare bit (genuinely used by 12 words in CONT-STORE-10611).</summary>
        public static readonly MicroField SpareBit = new MicroField("SPAREBIT", 142, 142);

        /// <summary>Bits 141-137: ALU function, true path (74181-style code; Appendix A ALU,* rows).</summary>
        public static readonly MicroField AluTrue = new MicroField("ALU_TRUE", 141, 137);

        /// <summary>Bits 136-135: carry select (CRY,ZRO=0 CRY,ONE=1 CRY,STAT=2 CRY,MISTAT=3).</summary>
        public static readonly MicroField Carry = new MicroField("CARRY", 136, 135);

        /// <summary>Bits 134-125: A operand select (3-bit mux + 7-bit sub select; Appendix A A,* rows).</summary>
        public static readonly MicroField ASel = new MicroField("ASEL", 134, 125);

        /// <summary>Bits 124-116: B operand select (3-bit mux + 6-bit sub select; Appendix A B,* rows).</summary>
        public static readonly MicroField BSel = new MicroField("BSEL", 124, 116);

        /// <summary>Bits 115-106: destination select (3-bit group + 7-bit sub select; Appendix A D,* rows).</summary>
        public static readonly MicroField DSel = new MicroField("DSEL", 115, 106);

        /// <summary>Bit 105: OR logic enable, A operand (prefetch-driven substitution).</summary>
        public static readonly MicroField OrA = new MicroField("ORA", 105, 105);

        /// <summary>Bit 104: OR logic enable, B operand.</summary>
        public static readonly MicroField OrB = new MicroField("ORB", 104, 104);

        /// <summary>Bit 103: OR logic enable, destination.</summary>
        public static readonly MicroField OrD = new MicroField("ORD", 103, 103);

        /// <summary>Bit 102: OR logic enable, memory.</summary>
        public static readonly MicroField OrMem = new MicroField("ORMEM", 102, 102);

        /// <summary>Bit 101: OR logic enable, data type (test).</summary>
        public static readonly MicroField OrT = new MicroField("ORT", 101, 101);

        /// <summary>Bits 100-99: data type (TYP,W=0 TYP,F=1 TYP,HW=2 TYP,BY=3).</summary>
        public static readonly MicroField Typ = new MicroField("TYP", 100, 99);

        /// <summary>Bit 98: memory request (MEM,RD1 and friends).</summary>
        public static readonly MicroField MemRq = new MicroField("MEMRQ", 98, 98);

        /// <summary>Bit 97: alternative page table mode (bit 1 in memory modus).</summary>
        public static readonly MicroField AltMod = new MicroField("ALTMOD", 97, 97);

        /// <summary>Bit 96: memory move.</summary>
        public static readonly MicroField MemMv = new MicroField("MEMMV", 96, 96);

        /// <summary>Bit 95: memory write.</summary>
        public static readonly MicroField MemWr = new MicroField("MEMWR", 95, 95);

        /// <summary>Bits 94-93: memory number of bytes.</summary>
        public static readonly MicroField MemNby = new MicroField("MEMNBY", 94, 93);

        /// <summary>Bit 92: condition save (CSAVE pushes the tested condition to the saved slots).</summary>
        public static readonly MicroField CSave = new MicroField("CSAVE", 92, 92);

        /// <summary>Bit 91: conditional sequence enable (C,SEQ).</summary>
        public static readonly MicroField CSeq = new MicroField("CSEQ", 91, 91);

        /// <summary>Bit 90: conditional ALU enable (C,ALU).</summary>
        public static readonly MicroField CAlu = new MicroField("CALU", 90, 90);

        /// <summary>Bit 89: conditional memory enable (C,MEM; Appendix A alias NADL).</summary>
        public static readonly MicroField CMem = new MicroField("CMEM", 89, 89);

        /// <summary>Bits 88-84: test condition select (COND,* rows; MZRO=14B TRAP=21B LCZ=37B ...).</summary>
        public static readonly MicroField Cond = new MicroField("COND", 88, 84);

        /// <summary>Bits 83-76: sequence instruction, true path (NEXT=357B JMP=307B JMPNS=301B POPRET=365B ...).</summary>
        public static readonly MicroField SeqTrue = new MicroField("SEQ_TRUE", 83, 76);

        /// <summary>Bit 75: SET - latch the COND field as the selected test condition.</summary>
        public static readonly MicroField Set = new MicroField("SET", 75, 75);

        /// <summary>Bit 74: delayed conditional sequence (C,SEQD composite also sets bit 91 + SLOW1).</summary>
        public static readonly MicroField CSeqD = new MicroField("CSEQD", 74, 74);

        /// <summary>Bits 73-66: sequence instruction, false path (same encodings as SEQ_TRUE; F,* rows).</summary>
        public static readonly MicroField SeqFalse = new MicroField("SEQ_FALSE", 73, 66);

        /// <summary>Bits 65-64: status control (K,ONE=1 K,ZRO=2 K,1IFZ=3; ST,SAVAC/SAVF/SAVB composites add bit 54).</summary>
        public static readonly MicroField StCtl = new MicroField("STCTL", 65, 64);

        /// <summary>Bits 63-60: prefetch control (PRF,EOP=1 PRF,PCONT=7 PRF,CLEAR=11B ...).</summary>
        public static readonly MicroField Prf = new MicroField("PRF", 63, 60);

        /// <summary>Bits 59-58: timing control (SLOW1=2, SLOW2=3).</summary>
        public static readonly MicroField Tim = new MicroField("TIM", 59, 58);

        /// <summary>Bits 57-55: wait-for select (W,XD=1 W,IO=2 W,EXT=3 W,PMEM=4 W,IOEPM=5 W,MEM=6 W,IOEM=7).</summary>
        public static readonly MicroField Wait = new MicroField("WAIT", 57, 55);

        /// <summary>Bit 54: status save (ST,SAVA - save ALU status to main status).</summary>
        public static readonly MicroField StSava = new MicroField("STSAVA", 54, 54);

        /// <summary>Bit 53: loop counter decrement (LCDECR).</summary>
        public static readonly MicroField LcDecr = new MicroField("LCDECR", 53, 53);

        /// <summary>Bit 52: index counter adjust (IADJ).</summary>
        public static readonly MicroField IAdj = new MicroField("IADJ", 52, 52);

        /// <summary>Bits 51-49: address arithmetic control (AA+AB=6 PASSAA=4 PASSAB=7).</summary>
        public static readonly MicroField AaCtl = new MicroField("AACTL", 51, 49);

        /// <summary>Bits 48-45: address arithmetic B operand (AB,DPARG=10B AB,PC=16B ...).</summary>
        public static readonly MicroField Ab = new MicroField("AB", 48, 45);

        /// <summary>Bits 44-43: address arithmetic A operand (AA,DP1=0 AA,EA1=1 AA,DP2=2 AA,EA2=3).</summary>
        public static readonly MicroField Aa = new MicroField("AA", 44, 43);

        /// <summary>Bit 42: external unit activate (every EX,* row sets it).</summary>
        public static readonly MicroField ExAct = new MicroField("EXACT", 42, 42);

        /// <summary>Bits 41-40: external unit select (overlay: CARRY_FALSE for C,ALU words).</summary>
        public static readonly MicroField ExUnit = new MicroField("EXUNIT", 41, 40);

        /// <summary>Bits 39-38: move bus control (MV,DTOXBM=0 MV,DTOXBL=1 MV,DTODP=2 MV,DINTOD=3).</summary>
        public static readonly MicroField MvBus = new MicroField("MVBUS", 39, 38);

        /// <summary>Bit 37: external unit result enable (XRES - external result onto the result bus).</summary>
        public static readonly MicroField XRes = new MicroField("XRES", 37, 37);

        /// <summary>Bits 36-32: external unit function (EX,SHL=12B EX,SHR=13B ...; overlay: ALU_FALSE for C,ALU words).</summary>
        public static readonly MicroField ExFunc = new MicroField("EXFUNC", 36, 32);

        // ----- Argument-area overlays (bits 31-0, NOT part of the partition) -----

        /// <summary>Bits 31-0: long argument overlay (32-bit constant, A,XD,LARG source).</summary>
        public static readonly MicroField Larg = new MicroField("LARG", 31, 0);

        /// <summary>Bit 31: EA2 clock inhibit (argument-area overlay; appendix-corrected position).</summary>
        public static readonly MicroField Ea2Inh = new MicroField("EA2INH", 31, 31);

        /// <summary>Bit 30: EA1 clock inhibit (argument-area overlay; appendix-corrected position).</summary>
        public static readonly MicroField Ea1Inh = new MicroField("EA1INH", 30, 30);

        /// <summary>Bits 29-16: CSA_ADDRESS - the absolute microprogram jump target.</summary>
        public static readonly MicroField CsaAddress = new MicroField("CSA_ADDRESS", 29, 16);

        /// <summary>Bits 15-0: short argument (A,XD,SARG source; word 0 carries the 24563B identifier here).</summary>
        public static readonly MicroField ShortArgument = new MicroField("SHORT_ARGUMENT", 15, 0);

        /// <summary>
        /// The canonical partition of bits 143-32, highest field first: every bit named
        /// exactly once (the property the partition test asserts). Matches ND500Fields.cs
        /// / microcode-500-def.json exactly.
        /// </summary>
        public static readonly MicroField[] Partition =
        {
            Parity, SpareBit, AluTrue, Carry, ASel, BSel, DSel,
            OrA, OrB, OrD, OrMem, OrT,
            Typ, MemRq, AltMod, MemMv, MemWr, MemNby,
            CSave, CSeq, CAlu, CMem, Cond, SeqTrue, Set, CSeqD, SeqFalse,
            StCtl, Prf, Tim, Wait, StSava, LcDecr, IAdj,
            AaCtl, Ab, Aa, ExAct, ExUnit, MvBus, XRes, ExFunc,
        };
    }
}
