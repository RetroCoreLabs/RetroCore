//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Abstractions.Chips;
using RetroCore.Chips.Base;

namespace RetroCore.Chips.Atari.Blitter
{
    /// <summary>
    /// Reads one 16-bit word from the memory the BLiTTER works on.
    /// </summary>
    /// <param name="byteAddress">Even 24-bit byte address of the word.</param>
    /// <returns>The word, with the byte at the lower address in bits 15-8.</returns>
    public delegate ushort BlitterRamReadWord(uint byteAddress);

    /// <summary>
    /// Writes one 16-bit word to the memory the BLiTTER works on.
    /// </summary>
    /// <param name="byteAddress">Even 24-bit byte address of the word.</param>
    /// <param name="value">The word, with the byte at the lower address in bits 15-8.</param>
    public delegate void BlitterRamWriteWord(uint byteAddress, ushort value);

    /// <summary>
    /// Raised when a transfer is complete and BUSY has gone back to 0.
    /// </summary>
    public delegate void BlitterDone();

    /// <summary>
    /// Raised when a transfer starts, with the register contents it starts from.
    /// </summary>
    /// <param name="srcAddr">Source address.</param>
    /// <param name="dstAddr">Destination address.</param>
    /// <param name="xCount">Words in one line, 1 to 65536.</param>
    /// <param name="yCount">Lines, 1 to 65536.</param>
    /// <param name="srcXInc">Source X increment in bytes.</param>
    /// <param name="srcYInc">Source Y increment in bytes.</param>
    /// <param name="dstXInc">Destination X increment in bytes.</param>
    /// <param name="dstYInc">Destination Y increment in bytes.</param>
    /// <param name="hop">Halftone operation, 0 to 3.</param>
    /// <param name="lop">Logic operation, 0 to 15.</param>
    /// <param name="ctrl">The register at $FF8A3C: BUSY, HOG, SMUDGE and the line number.</param>
    /// <param name="skew">The register at $FF8A3D: FXSR, NFSR and the skew.</param>
    /// <param name="endMask1">Mask of the first word of each line.</param>
    /// <param name="endMask2">Mask of the words between the first and the last.</param>
    /// <param name="endMask3">Mask of the last word of each line.</param>
    public delegate void BlitterStarted(uint srcAddr, uint dstAddr, int xCount, int yCount,
        short srcXInc, short srcYInc, short dstXInc, short dstYInc,
        byte hop, byte lop, byte ctrl, byte skew,
        ushort endMask1, ushort endMask2, ushort endMask3);

    /// <summary>
    /// The Atari ST Bit-Block Transfer Processor (BLiTTER), registers $FF8A00-$FF8A3D.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Written from the "User Manual for the Atari ST Bit-Block Transfer Processor (BLiTTER)",
    /// The Atari Corporation, 15 June 1987. "Manual" in the comments below is that document, and
    /// the page numbers are its own.
    /// </para>
    /// <para>
    /// One destination word goes through these steps (Manual, diagram and text on pages 3-4):
    /// the source word enters a 32-bit source buffer, SKEW picks 16 bits out of it, HOP combines
    /// them with a halftone word, OP combines the result with the old destination word, and the
    /// ENDMASK decides which bits of the destination change.
    /// </para>
    /// <para>
    /// Bus timing is not modelled. The write that sets BUSY carries out the whole transfer before
    /// it returns, so HOG (Manual page 9, sharing the bus 64 cycles at a time) changes nothing
    /// here, and a program never reads BUSY as 1. <see cref="OnStarted"/> and <see cref="OnDone"/>
    /// mark the two edges of BUSY. The interrupt line of the chip "is a duplicate of this bit"
    /// (Manual page 9), so a machine makes its interrupt from those two events.
    /// </para>
    /// <para>
    /// Three points the manual leaves open are settled like this:
    /// </para>
    /// <list type="bullet">
    ///   <item><description>HOG reads back as 0 after a transfer. The manual says only that BUSY goes to 0.</description></item>
    ///   <item><description>The source is not read when the result does not depend on it. The manual says this for
    ///   the destination (page 4), and for OP 0 and F it says only the logic and endmask blocks are in use (page 3).</description></item>
    ///   <item><description>When NFSR stops the last source read, the half of the source buffer that would have
    ///   taken the new word keeps the word it had. The manual says the move between the halves
    ///   "still occurs" (page 4) and nothing about the other half.</description></item>
    /// </list>
    /// </remarks>
    [Chip(8_000_000,
        Name = "BLiTTER",
        Manufacturer = "Atari",
        Description = "Block-transfer coprocessor (BLT) — 16-pixel word copy with HOP/LOP, halftone, skew and endmasks",
        PartNumber = "BLT (C025914)",
        Year = 1987)]
    [ChipRegisterMap(typeof(AtariBlitterRegister), RegisterWidthBytes = 2, ByteOrder = RegisterByteOrder.BigEndian)]
    public sealed class AtariBlitter : ChipBase, IMemoryDevice
    {
        private const uint FirstRegister = 0xFF8A00;
        private const uint LastRegister = 0xFF8A3D;

        // Word index (byte offset / 2) of each register in the 16-bit register file. The manual's
        // register map (page 5) is a list of 16-bit words, so the file is kept the same way; the
        // two addresses and their upper halves are neighbours in it.
        private const int HalftoneWords = 16;
        private const int WordSrcXInc = 0x20 >> 1;
        private const int WordSrcYInc = 0x22 >> 1;
        private const int WordSrcAddrHigh = 0x24 >> 1;
        private const int WordEndMask1 = 0x28 >> 1;
        private const int WordEndMask2 = 0x2A >> 1;
        private const int WordEndMask3 = 0x2C >> 1;
        private const int WordDstXInc = 0x2E >> 1;
        private const int WordDstYInc = 0x30 >> 1;
        private const int WordDstAddrHigh = 0x32 >> 1;
        private const int WordXCount = 0x36 >> 1;
        private const int WordYCount = 0x38 >> 1;
        private const int WordOperations = 0x3A >> 1;   // HOP in the high byte, OP in the low byte
        private const int WordLineAndSkew = 0x3C >> 1;  // BUSY/HOG/SMUDGE/LINE high, FXSR/NFSR/SKEW low
        private const int RegisterWords = 0x3E >> 1;

        // The register at $FF8A3C as it sits in the high byte of WordLineAndSkew.
        private const ushort BusyBit = 0x8000;
        private const ushort HogBit = 0x4000;
        private const ushort SmudgeBit = 0x2000;
        private const ushort LineMask = 0x0F00;
        private const int LineShift = 8;

        // The register at $FF8A3D, the low byte of the same word.
        private const ushort FxsrBit = 0x0080;
        private const ushort NfsrBit = 0x0040;
        private const ushort SkewMask = 0x000F;

        // The BLiTTER puts 24 address bits on the bus and works on whole words (Manual page 6:
        // both address registers are 23 bits wide, "only word addresses may be specified").
        private const uint AddressMask = 0x00FFFFFE;

        // A count register that is loaded with zero stands for this many (Manual page 7).
        private const int CountOfZero = 0x10000;

        // Which bits of each register word exist. "All unused bits read back as zeros" (Manual
        // page 5), and the dashes in the register map on that page give the unused ones: bit 0 of
        // the increments and addresses, the top byte of the addresses, bits 7-2 of HOP, bits 7-4
        // of OP, bit 4 of the line register and bits 5-4 of the skew register.
        private static readonly ushort[] ImplementedBits =
        {
            0xFFFF, 0xFFFF, 0xFFFF, 0xFFFF, 0xFFFF, 0xFFFF, 0xFFFF, 0xFFFF,   // $00-$0E halftone
            0xFFFF, 0xFFFF, 0xFFFF, 0xFFFF, 0xFFFF, 0xFFFF, 0xFFFF, 0xFFFF,   // $10-$1E halftone
            0xFFFE, 0xFFFE,                                                   // $20-$22 source increments
            0x00FF, 0xFFFE,                                                   // $24-$26 source address
            0xFFFF, 0xFFFF, 0xFFFF,                                           // $28-$2C endmasks
            0xFFFE, 0xFFFE,                                                   // $2E-$30 destination increments
            0x00FF, 0xFFFE,                                                   // $32-$34 destination address
            0xFFFF, 0xFFFF,                                                   // $36-$38 counts
            0x030F,                                                           // $3A HOP, $3B OP
            0xEFCF,                                                           // $3C line register, $3D skew register
        };

        private readonly ushort[] _registers = new ushort[RegisterWords];

        // Lines still to do. Kept apart from the Y COUNT register because zero has two meanings:
        // written by a program it is 65536 lines (Manual page 7), left behind by a finished
        // transfer it is "nothing left", and setting BUSY then does nothing (Manual, Appendix A,
        // the comment above "restart" on page A.16).
        private int _linesLeft;

        // The 32-bit source buffer (Manual page 4). It is not cleared between lines or transfers.
        private uint _sourceBuffer;

        private BlitterRamReadWord? _readWord;
        private BlitterRamWriteWord? _writeWord;
        private ushort _memoryType;

        /// <summary>
        /// Raised once at the end of every transfer, after BUSY has gone back to 0.
        /// </summary>
        public event BlitterDone? OnDone;

        /// <summary>
        /// Raised at the start of every transfer, before the first memory access.
        /// </summary>
        public event BlitterStarted? OnStarted;

        /// <summary>
        /// Creates a BLiTTER with all registers zero and no memory attached.
        /// </summary>
        /// <param name="name">Name shown in logs and chip lists.</param>
        public AtariBlitter(string name = "BLiTTER")
        {
            Name = name;
        }

        /// <summary>
        /// Connects the BLiTTER to the memory it moves data in.
        /// </summary>
        /// <param name="readWord">Reads one word.</param>
        /// <param name="writeWord">Writes one word.</param>
        public void AttachRam(BlitterRamReadWord readWord, BlitterRamWriteWord writeWord)
        {
            _readWord = readWord;
            _writeWord = writeWord;
        }

        /// <summary>
        /// The BUSY bit. True only while a transfer runs, so only a memory callback or an
        /// <see cref="OnStarted"/> handler can see it true.
        /// </summary>
        public bool Busy => (_registers[WordLineAndSkew] & BusyBit) != 0;

        // ── IMemoryDevice ────────────────────────────────────────────────────

        /// <inheritdoc/>
        public uint StartAddress => FirstRegister;

        /// <inheritdoc/>
        public uint EndAddress => LastRegister;

        /// <inheritdoc/>
        public uint Size => LastRegister - FirstRegister + 1;

        /// <inheritdoc/>
        public bool IsMappedAddress(uint address) => address >= FirstRegister && address <= LastRegister;

        /// <inheritdoc/>
        public ushort MemoryType { get => _memoryType; set => _memoryType = value; }

        /// <summary>
        /// Clears every register and the source buffer.
        /// </summary>
        public override void Reset()
        {
            Array.Clear(_registers, 0, _registers.Length);
            _linesLeft = 0;
            _sourceBuffer = 0;
        }

        /// <summary>
        /// Reads one byte of a register. Reading changes nothing in the BLiTTER.
        /// </summary>
        /// <remarks>
        /// The manual forbids byte instructions on the 16-bit registers (pages 6-8) without saying
        /// what they do. The bus hands a word over as two bytes, so a byte is always answered.
        /// </remarks>
        /// <param name="address">Address in $FF8A00-$FF8A3D.</param>
        /// <returns>The byte; $FF outside the registers.</returns>
        public byte ReadByte(uint address)
        {
            if (!IsMappedAddress(address)) return 0xFF;

            uint offset = address - FirstRegister;
            ushort word = _registers[offset >> 1];
            return (offset & 1) == 0 ? (byte)(word >> 8) : (byte)word;
        }

        /// <inheritdoc/>
        /// <remarks>
        /// A read of this part changes nothing, so the debug read gives what the real read gives.
        /// </remarks>
        public override byte PeekByte(uint address) => ReadByte(address);

        /// <summary>
        /// Writes one byte of a register. Writing $FF8A3C with bit 7 set starts the transfer.
        /// </summary>
        /// <param name="address">Address in $FF8A00-$FF8A3D.</param>
        /// <param name="value">The byte.</param>
        public void WriteByte(uint address, byte value)
        {
            if (!IsMappedAddress(address)) return;

            uint offset = address - FirstRegister;
            if ((offset & 1) == 0) WriteRegister((int)(offset >> 1), (ushort)(value << 8), 0xFF00);
            else WriteRegister((int)(offset >> 1), value, 0x00FF);
        }

        /// <summary>
        /// Writes one word in a single bus cycle.
        /// </summary>
        /// <remarks>
        /// A word written to $FF8A3C holds the skew register in its low byte. Both halves have to
        /// be in place before BUSY starts the transfer, which two byte writes would get wrong.
        /// </remarks>
        /// <param name="address">Address of the first byte.</param>
        /// <param name="value">The word.</param>
        /// <param name="bigEndian">True when the first byte is the high byte.</param>
        public void Write16(uint address, ushort value, bool bigEndian)
        {
            byte first = bigEndian ? (byte)(value >> 8) : (byte)value;
            byte second = bigEndian ? (byte)value : (byte)(value >> 8);

            if ((address & 1) == 0 && IsMappedAddress(address))
            {
                WriteRegister((int)((address - FirstRegister) >> 1), (ushort)((first << 8) | second), 0xFFFF);
                return;
            }

            WriteByte(address, first);
            WriteByte(address + 1, second);
        }

        /// <summary>
        /// Writes one long as the two word cycles a 68000 makes of it, lower address first.
        /// </summary>
        /// <param name="address">Address of the first byte.</param>
        /// <param name="value">The long.</param>
        /// <param name="bigEndian">True when the first byte is the most significant byte.</param>
        public void Write32(uint address, uint value, bool bigEndian)
        {
            ushort high = (ushort)(value >> 16);
            ushort low = (ushort)value;
            Write16(address, bigEndian ? high : low, bigEndian);
            Write16(address + 2, bigEndian ? low : high, bigEndian);
        }

        /// <summary>
        /// Puts new bits into one register word and acts on the two registers that need it.
        /// </summary>
        private void WriteRegister(int index, ushort value, ushort byteLanes)
        {
            _registers[index] = (ushort)(((_registers[index] & ~byteLanes) | (value & byteLanes)) & ImplementedBits[index]);

            if (index == WordYCount)
            {
                _linesLeft = CountValue(_registers[index]);
            }
            else if (index == WordLineAndSkew && (byteLanes & BusyBit) != 0 && Busy)
            {
                Start();
            }
        }

        // ── The transfer ─────────────────────────────────────────────────────

        /// <summary>
        /// BUSY has been written as 1: carries out the transfer the registers describe.
        /// </summary>
        private void Start()
        {
            if (_linesLeft == 0)
            {
                // "If the BUSY flag is reset when the Y_Count is zero, the flag will remain clear
                // indicating BLiTTER completion and the BLiTTER won't be restarted" (Manual page
                // A.16; its example starts the chip again in a loop until it sees this).
                _registers[WordLineAndSkew] &= unchecked((ushort)~(BusyBit | HogBit));
                return;
            }

            if (_readWord == null || _writeWord == null)
                throw new InvalidOperationException("The BLiTTER was started before AttachRam connected it to memory.");

            OnStarted?.Invoke(
                Address(WordSrcAddrHigh), Address(WordDstAddrHigh),
                CountValue(_registers[WordXCount]), _linesLeft,
                (short)_registers[WordSrcXInc], (short)_registers[WordSrcYInc],
                (short)_registers[WordDstXInc], (short)_registers[WordDstYInc],
                (byte)(_registers[WordOperations] >> 8), (byte)_registers[WordOperations],
                (byte)(_registers[WordLineAndSkew] >> 8), (byte)_registers[WordLineAndSkew],
                _registers[WordEndMask1], _registers[WordEndMask2], _registers[WordEndMask3]);

            Transfer(_readWord, _writeWord);

            _registers[WordLineAndSkew] &= unchecked((ushort)~(BusyBit | HogBit));
            OnDone?.Invoke();
        }

        /// <summary>
        /// Moves the whole block, line by line and word by word.
        /// </summary>
        private void Transfer(BlitterRamReadWord readWord, BlitterRamWriteWord writeWord)
        {
            ushort lineAndSkew = _registers[WordLineAndSkew];
            bool smudge = (lineAndSkew & SmudgeBit) != 0;
            bool extraRead = (lineAndSkew & FxsrBit) != 0;
            bool noFinalRead = (lineAndSkew & NfsrBit) != 0;
            int skew = lineAndSkew & SkewMask;

            int hop = _registers[WordOperations] >> 8;
            int op = _registers[WordOperations] & 0x0F;
            bool sourceUsed = SourceReachesResult(hop, op, smudge);
            bool opUsesDestination = OpDependsOnDestination(op);

            int srcXInc = (short)_registers[WordSrcXInc];
            int srcYInc = (short)_registers[WordSrcYInc];
            int dstXInc = (short)_registers[WordDstXInc];
            int dstYInc = (short)_registers[WordDstYInc];
            bool rightToLeft = srcXInc < 0;

            uint srcAddress = Address(WordSrcAddrHigh);
            uint dstAddress = Address(WordDstAddrHigh);
            int wordsPerLine = CountValue(_registers[WordXCount]);
            int lineNumber = (lineAndSkew & LineMask) >> LineShift;

            // Source words fetched for one line: one per destination word, one more with FXSR, one
            // fewer with NFSR (Manual pages 7-8).
            int readsPerLine = sourceUsed
                ? wordsPerLine + (extraRead ? 1 : 0) - (noFinalRead ? 1 : 0)
                : 0;

            while (_linesLeft > 0)
            {
                int readsLeft = readsPerLine;

                if (sourceUsed && extraRead)
                {
                    // FXSR "primes" the source buffer before the first word of the line.
                    FetchSource(readWord, ref srcAddress, ref readsLeft, srcXInc, srcYInc, rightToLeft);
                }

                for (int wordsLeft = wordsPerLine; wordsLeft > 0; wordsLeft--)
                {
                    bool lastWord = wordsLeft == 1;

                    if (sourceUsed)
                    {
                        if (lastWord && noFinalRead) MoveSourceBufferOn(rightToLeft);
                        else FetchSource(readWord, ref srcAddress, ref readsLeft, srcXInc, srcYInc, rightToLeft);
                    }

                    // SKEW: "the amount the data in the source data latch is shifted right before
                    // being combined with the halftone mask and destination data" (page 7).
                    ushort source = (ushort)(_sourceBuffer >> skew);

                    // SMUDGE takes the halftone line from the low four bits of the skewed source
                    // instead of the line number (page 9).
                    ushort halftone = _registers[smudge ? source & (HalftoneWords - 1) : lineNumber];
                    ushort combined = HalftoneOperation(hop, source, halftone);

                    // The first word of a line uses ENDMASK 1, also when it is the only word; the
                    // last uses ENDMASK 3, the rest ENDMASK 2 (pages 4 and 7).
                    ushort endMask = _registers[wordsLeft == wordsPerLine ? WordEndMask1
                        : lastWord ? WordEndMask3 : WordEndMask2];

                    // The destination is read only when something needs the old word: the logic
                    // operation, a mask that keeps some bits, or NFSR, which always makes the last
                    // write of a line a read-modify-write (page 4).
                    bool readDestination = opUsesDestination || endMask != 0xFFFF || (lastWord && noFinalRead);
                    ushort oldDestination = readDestination ? readWord(dstAddress) : (ushort)0;

                    ushort result = LogicOperation(op, combined, oldDestination);
                    writeWord(dstAddress, (ushort)((result & endMask) | (oldDestination & ~endMask)));

                    // The X increment follows every word but the last of a line, which is followed
                    // by the Y increment alone (pages 6-7).
                    dstAddress = Step(dstAddress, lastWord ? dstYInc : dstXInc);
                }

                // The line number goes up when the destination Y increment is positive and down when
                // it is negative, and wraps within the 16 halftone words (pages 8-9).
                lineNumber = (lineNumber + (dstYInc < 0 ? -1 : 1)) & (HalftoneWords - 1);
                _linesLeft--;
            }

            // What a program reads back afterwards: the addresses of the next words (page 6), Y
            // COUNT at zero, X COUNT back at its first value (page 7), and the next line number.
            StoreAddress(WordSrcAddrHigh, srcAddress);
            StoreAddress(WordDstAddrHigh, dstAddress);
            _registers[WordYCount] = 0;
            _registers[WordLineAndSkew] = (ushort)((_registers[WordLineAndSkew] & ~LineMask) | (lineNumber << LineShift));
        }

        /// <summary>
        /// Reads the next source word into the source buffer and moves the source address on.
        /// </summary>
        /// <remarks>
        /// The last fetch of a line is followed by the source Y increment, every other by the X
        /// increment (Manual page 6). "Last" counts the fetches, not the destination words: the
        /// example in the manual (page A.14) works out one Y increment, from the last source word
        /// of a line to the first of the next, and uses it whatever FXSR and NFSR are.
        /// </remarks>
        private void FetchSource(BlitterRamReadWord readWord, ref uint srcAddress, ref int readsLeft,
            int srcXInc, int srcYInc, bool rightToLeft)
        {
            ushort word = readWord(srcAddress);
            MoveSourceBufferOn(rightToLeft);

            if (rightToLeft) _sourceBuffer = (_sourceBuffer & 0x0000FFFF) | ((uint)word << 16);
            else _sourceBuffer = (_sourceBuffer & 0xFFFF0000) | word;

            readsLeft--;
            srcAddress = Step(srcAddress, readsLeft == 0 ? srcYInc : srcXInc);
        }

        /// <summary>
        /// Copies the newer half of the source buffer over the older half.
        /// </summary>
        /// <remarks>
        /// Reading left to right, the lower 16 bits go to the upper 16; with a negative source X
        /// increment "this process is reversed" (Manual page 4). The newer half keeps its word
        /// until a fetch replaces it.
        /// </remarks>
        private void MoveSourceBufferOn(bool rightToLeft)
        {
            if (rightToLeft) _sourceBuffer = (_sourceBuffer & 0xFFFF0000) | (_sourceBuffer >> 16);
            else _sourceBuffer = (_sourceBuffer << 16) | (_sourceBuffer & 0x0000FFFF);
        }

        /// <summary>
        /// Combines source and halftone (Manual page 9, the HOP table).
        /// </summary>
        private static ushort HalftoneOperation(int hop, ushort source, ushort halftone)
        {
            switch (hop)
            {
                case 0: return 0xFFFF;                      // all ones
                case 1: return halftone;
                case 2: return source;
                default: return (ushort)(source & halftone);
            }
        }

        /// <summary>
        /// Combines the source side with the old destination word (Manual page 2, the logic table).
        /// </summary>
        /// <remarks>
        /// The heading of that table gives the meaning of the four bits of OP, from bit 3 down:
        /// (~s&amp;~d) | (~s&amp;d) | (s&amp;~d) | (s&amp;d). Each bit lets its term through.
        /// </remarks>
        private static ushort LogicOperation(int op, ushort source, ushort destination)
        {
            int result = 0;
            if ((op & 8) != 0) result |= ~source & ~destination;
            if ((op & 4) != 0) result |= ~source & destination;
            if ((op & 2) != 0) result |= source & ~destination;
            if ((op & 1) != 0) result |= source & destination;
            return (ushort)result;
        }

        /// <summary>
        /// True when the old destination word can change the result of an operation: the two terms
        /// with d and the two with ~d are then not switched on alike.
        /// </summary>
        private static bool OpDependsOnDestination(int op) => ((op >> 1) & 5) != (op & 5);

        /// <summary>
        /// True when a source word can change what is written, so that it has to be fetched.
        /// </summary>
        /// <remarks>
        /// The operation must depend on its source side (the terms with s and those with ~s are
        /// not switched on alike), and HOP must pass the source on, or SMUDGE must use it to
        /// choose the halftone word.
        /// </remarks>
        private static bool SourceReachesResult(int hop, int op, bool smudge)
        {
            bool opUsesSource = (op >> 2) != (op & 3);
            bool hopUsesSource = (hop & 2) != 0 || (hop == 1 && smudge);
            return opUsesSource && hopUsesSource;
        }

        // ── Register helpers ─────────────────────────────────────────────────

        private static int CountValue(ushort register) => register == 0 ? CountOfZero : register;

        private static uint Step(uint address, int increment) => (uint)(address + increment) & AddressMask;

        private uint Address(int highWord) => ((uint)_registers[highWord] << 16) | _registers[highWord + 1];

        private void StoreAddress(int highWord, uint address)
        {
            _registers[highWord] = (ushort)(address >> 16);
            _registers[highWord + 1] = (ushort)address;
        }
    }
}
