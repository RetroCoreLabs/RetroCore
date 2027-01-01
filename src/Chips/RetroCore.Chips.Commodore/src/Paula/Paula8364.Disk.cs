//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Chips.Commodore.Bus;

namespace RetroCore.Chips.Commodore.Paula
{
    // The disk. Read: cells from the drive, a 16-bit shift register with a comparator and a bit counter,
    // a buffer of three words, memory. Write: the same buffer, an output shift register, the drive.
    //
    // Sources, by the short names used below:
    //   HRM     Amiga Hardware Reference Manual, 3rd edition, Commodore: chapter 8, pages 246-250, and
    //           appendix A, pages 278-279.
    //   ASPG    Amiga System Programmer's Guide, Abacus, section 1.5, pages 200-202.
    //   Keller  US patent 4,780,844, Commodore-Amiga: the circuit that makes bits of the pulses of a drive.
    //   IPFC    K. Monahan, "Inside Paula's Floppy Controller, Part I", 2026: what the transistors of an
    //           8364R7 do, as drawn from photographs of the chip, with measurements on real machines.
    // "Choice" marks what none of them tells.
    //
    // Not built: write precompensation (ADKCON bits 14-12). It moves a pulse by at most 560 ns, and a cell
    // here is a whole 2 microseconds.
    public sealed partial class Paula8364 : IPaulaDma
    {
        // A cell of 2 microseconds is 14 clocks of 7 MHz (Keller, 11-bit mode), which is 7 colour clocks.
        private const int ClocksInCell = 7;

        // One word for each of the three disk slots of a line (IPFC 4.11).
        private const int DiskBufferWords = 3;

        // "The last three bits of data sent to the disk [are] lost" (HRM page 247).
        private const int BitsLostAtTheEnd = 3;

        private const int DiskBlockDone = 1 << 1;
        private const int DiskSyncFound = 1 << 12;

        // DSKLEN.
        private const int DiskEnable = 1 << 15;
        private const int DiskWrite = 1 << 14;
        private const int DiskLengthMask = 0x3FFF;

        // DSKBYTR.
        private const int ByteIsNew = 1 << 15;
        private const int DiskDmaIsOn = 1 << 14;
        private const int WordIsEqual = 1 << 12;

        // ADKCON.
        private const int FastCells = 1 << 8;
        private const int SyncOnTopBit = 1 << 9;
        private const int SyncOnWord = 1 << 10;

        // DMACON: the main switch and the one of the disk.
        private const int DiskDmaSwitches = 0x0210;

        // Where a transfer is. The chip has the same four steps: idle, armed, running and draining
        // (IPFC 5.11).
        private enum DiskTransfer
        {
            // Nothing to do.
            Off,

            // Started, and WORDSYNC holds it until the sync word comes.
            WaitsForSync,

            // Words move and are counted.
            Moves,

            // The length is at zero; the words still in the chip go out.
            Empties,
        }

        private DiskTransfer _diskTransfer;

        // DSKLEN: the two top bits as written, and the words left.
        private int _diskControl;
        private int _diskLength;

        // The input: the last 16 bits, what they are compared with, the output of the comparator, and the
        // bits of the word that have come.
        private ushort _diskInput;
        private ushort _diskSync;
        private bool _diskEqual = true;
        private int _diskBitCount;

        // The bit of 4 microseconds that is coming in: the cells of it that have gone, and its pulse.
        private int _diskCellsOfBit;
        private bool _diskPulse;

        // DSKBYTR: the last whole byte, and whether the processor has taken it.
        private byte _diskByte;
        private bool _diskByteNew;

        // The buffer, used in both directions. The first word in is the first one out.
        private readonly ushort[] _diskWords = new ushort[DiskBufferWords];
        private int _diskFirstWord;
        private int _diskWordCount;

        // The output: the bits still to send, top bit first. In the second half of a 4 microsecond bit no
        // pulse is sent.
        private ushort _diskOutput;
        private int _diskOutputBits;
        private bool _diskSecondHalf;

        // The colour clocks since the drive last gave or took a cell, counted while a transfer is on.
        private int _diskClocksWithoutCell;

        private bool DiskWrites => (_diskControl & DiskWrite) != 0;

        private bool DiskWriteIsOn => _diskTransfer != DiskTransfer.Off && DiskWrites;

        // Words move only while a transfer is on and both switches in DMACON are.
        private bool DiskDmaOn => _diskTransfer != DiskTransfer.Off && (_dmaControl & DiskDmaSwitches) == DiskDmaSwitches;

        // DMAON: the enable bit of DSKLEN, and the two switches in DMACON (HRM pages 248 and 278). It is on from the
        // first write of DSKLEN, and still after the end, until a program clears the bit.
        private bool DiskDmaShown => (_diskControl & DiskEnable) != 0 && (_dmaControl & DiskDmaSwitches) == DiskDmaSwitches;

        /// <summary>
        /// Takes the next cell of 2 microseconds from the drive. Call it for each cell in which
        /// <see cref="DiskWriteBit"/> gave nothing to write.
        /// </summary>
        /// <param name="one">
        /// True when the drive gave a pulse in this cell.
        /// </param>
        public void DiskBit(bool one)
        {
            NoteDriveCell();
            TakeCell(one);
        }

        /// <summary>
        /// Gives the next cell of 2 microseconds to the drive. Call it once for each cell.
        /// </summary>
        /// <param name="one">
        /// True when a pulse must be written.
        /// </param>
        /// <returns>
        /// True while the write gate is open; false when the drive must read.
        /// </returns>
        public bool DiskWriteBit(out bool one)
        {
            NoteDriveCell();
            return SendCell(out one);
        }

        /// <inheritdoc/>
        /// <remarks>
        /// A full place asks for a slot on a read, an empty one on a write (IPFC 5.4 and 5.5). A write asks for no
        /// more words than its length has left.
        /// </remarks>
        public int DiskWordsWanted(out bool toMemory)
        {
            toMemory = !DiskWrites;
            if (!DiskDmaOn) return 0;
            return toMemory ? _diskWordCount : Math.Min(DiskBufferWords - _diskWordCount, _diskLength);
        }

        /// <inheritdoc/>
        /// <remarks>
        /// Choice: a slot that was asked for just before the transfer was stopped still gets its word.
        /// </remarks>
        public ushort DiskWordToMemory()
        {
            if (_diskWordCount == 0 || DiskWriteIsOn) return _diskWords[_diskFirstWord];
            ushort word = TakeDiskWord();
            // "When the DMA data is finished (length=0) it causes a disk block interrupt" (HRM page 279). The
            // words that wait are let out first (IPFC 6.3).
            if (_diskTransfer == DiskTransfer.Empties && _diskWordCount == 0) EndTransfer();
            return word;
        }

        /// <inheritdoc/>
        /// <remarks>
        /// "As each data word is transferred, the length value is decremented" (HRM page 247). On a write that is
        /// the word from memory. Choice: a word that was not asked for is dropped.
        /// </remarks>
        public void DiskWordFromMemory(ushort value)
        {
            if (!DiskWriteIsOn || _diskLength == 0 || _diskWordCount == DiskBufferWords) return;
            KeepDiskWord(value);
            _diskLength--;
            if (_diskLength == 0 && _diskTransfer == DiskTransfer.Moves) _diskTransfer = DiskTransfer.Empties;
        }

        private void ResetDisk()
        {
            _diskTransfer = DiskTransfer.Off;
            _diskControl = 0;
            _diskLength = 0;
            _diskInput = 0;
            _diskSync = 0;
            // Both are zero now, so this asks for no interrupt.
            _diskEqual = true;
            _diskBitCount = 0;
            _diskCellsOfBit = 0;
            _diskPulse = false;
            _diskByte = 0;
            _diskByteNew = false;
            _diskFirstWord = 0;
            _diskWordCount = 0;
            _diskOutput = 0;
            _diskOutputBits = 0;
            _diskSecondHalf = false;
            _diskClocksWithoutCell = 0;
        }

        // True when the register belongs to the disk.
        private bool WriteDiskRegister(int offset, ushort value)
        {
            switch (offset)
            {
                case AmigaRegister.DSKLEN:
                    _wake?.Invoke();
                    WriteDiskLength(value);
                    return true;
                case AmigaRegister.DSKSYNC:
                    _diskSync = value;
                    CompareWithSync();
                    return true;
                case AmigaRegister.DSKDAT:
                    // The same buffer the DMA fills (HRM page 279).
                    DiskWordFromMemory(value);
                    return true;
                default:
                    return false;
            }
        }

        // True when the register belongs to the disk.
        private bool ReadDiskRegister(int offset, bool peek, out ushort value)
        {
            value = 0;
            if (offset != AmigaRegister.DSKBYTR) return false;
            int status = _diskByte;
            if (_diskByteNew) status |= ByteIsNew;
            if (DiskDmaShown) status |= DiskDmaIsOn;
            // Bit 13 is the WRITE bit of DSKLEN, one place lower (HRM page 278).
            status |= (_diskControl & DiskWrite) >> 1;
            if (_diskEqual) status |= WordIsEqual;
            // "Reset by reading this register" (HRM page 248).
            if (!peek) _diskByteNew = false;
            value = (ushort)status;
            return true;
        }

        // "The DMAEN bit in the DSKLEN register must be turned on twice in order to actually enable the disk DMA
        // hardware" (HRM page 247). A write of DSKLEN starts a transfer when the bit was on before it (IPFC 6.1),
        // so after a transfer that was not followed by $4000 one write is enough.
        private void WriteDiskLength(ushort value)
        {
            int before = _diskControl;
            _diskControl = value & (DiskEnable | DiskWrite);
            _diskLength = value & DiskLengthMask;

            // Choice: the two writes must agree on the direction, as the manual says to "write this value again".
            // In the other case nothing runs, which is the safe side for the disk.
            if ((_diskControl & DiskEnable) == 0 || before != _diskControl)
            {
                _diskTransfer = DiskTransfer.Off;
                return;
            }

            if (_diskTransfer == DiskTransfer.Off)
            {
                _diskWordCount = 0;
                _diskOutputBits = 0;
                _diskSecondHalf = false;
                _diskClocksWithoutCell = 0;
                if ((_diskAudioControl & SyncOnWord) != 0) _diskTransfer = DiskTransfer.WaitsForSync;
                else BeginToMove();
                return;
            }

            // Choice: a transfer that is on goes on with the new length. Only an idle one can be started.
            if (_diskTransfer != DiskTransfer.WaitsForSync) FollowLength();
        }

        // The next bit from the disk is the first of a word.
        private void BeginToMove()
        {
            _diskBitCount = 0;
            FollowLength();
        }

        // The detector for a length of zero (IPFC 6.3). Choice: a length of zero from the start is over at once,
        // as the detector and an empty buffer are all the chip waits for.
        private void FollowLength()
        {
            if (_diskLength != 0) _diskTransfer = DiskTransfer.Moves;
            else if (_diskWordCount != 0 || _diskOutputBits != 0) _diskTransfer = DiskTransfer.Empties;
            else EndTransfer();
        }

        private void EndTransfer()
        {
            _diskTransfer = DiskTransfer.Off;
            Request(DiskBlockDone);
        }

        // Every recovered cell gives a bit, and it is a zero when no pulse came (Keller). The circuit that
        // times the cells runs on with no drive there, so a transfer then gets empty cells. Choice: the
        // first one comes after two cell times, so that a drive is never overtaken. Without a transfer the
        // empty cells are left out; only a stream of zeros in DSKBYTR would show them.
        private void TickDisk()
        {
            if (_diskTransfer == DiskTransfer.Off) return;
            _diskClocksWithoutCell++;
            if (_diskClocksWithoutCell < 2 * ClocksInCell) return;
            _diskClocksWithoutCell = ClocksInCell;
            if (!SendCell(out _)) TakeCell(false);
        }

        private void NoteDriveCell()
        {
            if (_diskTransfer == DiskTransfer.Off) return;
            // The clocks the chip slept through belong to the time before this cell.
            _wake?.Invoke();
            _diskClocksWithoutCell = 0;
        }

        // Makes bits of cells. With FAST on a bit is one cell of 2 microseconds, with FAST off it is 4 (HRM page 249).
        private void TakeCell(bool one)
        {
            // WORDSYNC turned off ends the wait.
            if (_diskTransfer == DiskTransfer.WaitsForSync && (_diskAudioControl & SyncOnWord) == 0) BeginToMove();

            // In write mode "data bits cannot be input from the disk port" (Keller). Choice: a write that waits for
            // the sync word still reads, as it could never find the word otherwise.
            if (DiskWriteIsOn && _diskTransfer != DiskTransfer.WaitsForSync) return;

            if ((_diskAudioControl & FastCells) != 0)
            {
                _diskCellsOfBit = 0;
                _diskPulse = false;
                TakeBit(one);
                return;
            }

            // The time in which a bit is looked for moves so that the pulses come in its middle (Keller). With
            // two cells for a bit: one cell follows the cell of a pulse, and then the next bit begins.
            if (one && !_diskPulse)
            {
                _diskPulse = true;
                _diskCellsOfBit = 1;
            }
            else
            {
                _diskCellsOfBit++;
            }
            if (_diskCellsOfBit < 2) return;
            bool bit = _diskPulse;
            _diskCellsOfBit = 0;
            _diskPulse = false;
            TakeBit(bit);
        }

        private void TakeBit(bool one)
        {
            _diskInput = (ushort)((_diskInput << 1) | (one ? 1 : 0));

            // MSBSYNC: "look for this sync bit on every disk byte" (HRM page 250). Zeros before the top bit of a
            // byte are not counted.
            bool beforeByte = (_diskBitCount & 7) == 0 && !one && (_diskAudioControl & SyncOnTopBit) != 0;
            if (!beforeByte) CountBit();

            // After the count, so that the sync word itself is not stored: "DMA will start with the following word"
            // (HRM page 250).
            CompareWithSync();
        }

        private void CountBit()
        {
            _diskBitCount++;
            if ((_diskBitCount & 7) != 0) return;
            byte firstByte = _diskByte;
            _diskByte = (byte)_diskInput;
            _diskByteNew = true;
            if (_diskBitCount < 16) return;
            _diskBitCount = 0;
            // A word is the last two bytes. With MSBSYNC there may have been zeros between them.
            TakeWord((ushort)((firstByte << 8) | _diskByte));
        }

        private void TakeWord(ushort word)
        {
            // Choice: words that go by while a DMA switch is off are neither stored nor counted.
            if (_diskTransfer != DiskTransfer.Moves || !DiskDmaOn) return;
            _diskLength--;
            if (_diskLength == 0)
            {
                // "The last word in a disk-read DMA operation may not come in" (HRM page 247): the length is at zero,
                // and with an empty buffer the transfer is over before this word gets there (IPFC 6.3).
                if (_diskWordCount == 0)
                {
                    EndTransfer();
                    return;
                }
                _diskTransfer = DiskTransfer.Empties;
            }
            // No register tells of a lost word (IPFC 4.12). Choice: the new word is the one that is lost.
            if (_diskWordCount < DiskBufferWords) KeepDiskWord(word);
        }

        // The comparator looks at every bit (IPFC 4.9), and WORDEQUAL is "true only while the input stream matches"
        // (HRM page 248). "An interrupt is also generated at the same time WORDEQUAL goes to 1" (ASPG page 202).
        private void CompareWithSync()
        {
            bool equal = _diskInput == _diskSync;
            bool found = equal && !_diskEqual;
            _diskEqual = equal;
            if (!found) return;

            // "Independent of the WORDSYNC enable" (HRM page 250), and with no exception for a write that waits.
            Request(DiskSyncFound);

            if ((_diskAudioControl & SyncOnWord) == 0) return;
            // "The controller will resync every time the word match is found" (HRM page 250).
            _diskBitCount = 0;
            if (_diskTransfer == DiskTransfer.WaitsForSync) BeginToMove();
        }

        // One cell to the disk. False when the write gate is shut.
        private bool SendCell(out bool one)
        {
            one = false;
            if (!DiskWriteIsOn || _diskTransfer == DiskTransfer.WaitsForSync) return false;
            if (_diskOutputBits == 0)
            {
                // Choice: with no word to send the gate is shut, before the first word and also when memory was
                // too late with a later one.
                if (_diskWordCount == 0) return false;
                _diskOutput = TakeDiskWord();
                _diskOutputBits = 16;
                _diskSecondHalf = false;
            }

            // The gate shuts while the last bits are still on their way to the pin (IPFC 6.2).
            bool lastWord = _diskTransfer == DiskTransfer.Empties && _diskWordCount == 0;
            bool gate = !lastWord || _diskOutputBits > BitsLostAtTheEnd;
            one = gate && !_diskSecondHalf && (_diskOutput & 0x8000) != 0;

            if ((_diskAudioControl & FastCells) == 0 && !_diskSecondHalf)
            {
                _diskSecondHalf = true;
                return gate;
            }
            _diskSecondHalf = false;
            _diskOutput <<= 1;
            _diskOutputBits--;
            if (lastWord && _diskOutputBits == 0) EndTransfer();
            return gate;
        }

        private void KeepDiskWord(ushort word)
        {
            int place = _diskFirstWord + _diskWordCount;
            if (place >= DiskBufferWords) place -= DiskBufferWords;
            _diskWords[place] = word;
            _diskWordCount++;
        }

        private ushort TakeDiskWord()
        {
            ushort word = _diskWords[_diskFirstWord];
            _diskFirstWord++;
            if (_diskFirstWord == DiskBufferWords) _diskFirstWord = 0;
            _diskWordCount--;
            return word;
        }
    }
}
