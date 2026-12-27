//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Chips.Commodore.Bus;

namespace RetroCore.Chips.Commodore.Paula
{
    // The disk part of Paula: bits from and to the head on one side, words from and to Agnus on the
    // other. Paula knows nothing of sectors. Amiga Hardware Reference Manual, chapter 8. Where a comment
    // says "not in the Commodore manuals", the fact was read in a second source.
    public sealed partial class Paula8364 : IPaulaDma
    {
        private const int DiskBlockDone = 1 << 1;
        private const int DiskSyncFound = 1 << 12;

        // DMACON bits 9 and 4: both must be on.
        private const int DmaDisk = 0x210;

        // ADKCON bits (chapter 8, table 8-8).
        private const int WaitForSync = 0x400;
        private const int LineUpOnTopBit = 0x200;
        private const int TwoMicrosecondBits = 0x100;

        // Words Paula holds between the head and memory (not in the Commodore manuals).
        private const int DiskBufferWords = 3;

        // One cell on the disk: 2 microseconds in the manual, made by dividing the colour clock.
        private const int ClocksInCell = 7;

        // "The last three bits of data sent to the disk are lost" (chapter 8, DSKLEN).
        private const int LostBits = 3;

        // The oldest word is first.
        private readonly ushort[] _diskWords = new ushort[DiskBufferWords];

        // The word that goes to the disk now. It is out of the buffer, so all three places can be filled
        // while it is sent; without that the buffer runs empty, as a line is a little longer than two words.
        private ushort _diskOutgoing;
        private bool _diskSending;

        // A 4 microsecond bit is written in two cells; true between them.
        private bool _diskSecondCell;

        private int _diskWordCount;
        private int _diskSlotsLeft;
        private DiskTransfer _diskTransfer;
        private int _diskControl;
        private int _diskLastControl;
        private int _diskLength;
        private bool _diskGateOpen;
        private ushort _diskShifter;
        private int _diskBitCount;
        private ushort _diskSync;
        private bool _diskSyncMatched;
        private int _diskByte;
        private bool _diskHalfCell;
        private bool _diskFirstHalf;
        private bool _diskSkipCell;
        private int _diskClocksWithoutCell;

        private bool DiskDmaOn => (_dmaControl & DmaDisk) == DmaDisk;

        /// <summary>
        /// The read data pin of the drive: one bit cell went by under the head. A drive that is selected
        /// and turning calls this every 7 colour clocks.
        /// </summary>
        /// <param name="one">
        /// True for a one.
        /// </param>
        public void DiskBit(bool one)
        {
            CellArrives();
            ReadCell(one);
        }

        /// <summary>
        /// The write pins of the drive. A drive that is selected and turning asks this for each bit
        /// cell, before it reads the cell.
        /// </summary>
        /// <param name="one">
        /// True when the cell must hold a one.
        /// </param>
        /// <returns>
        /// True when Paula writes this cell; false when the drive must read it and call
        /// <see cref="DiskBit"/>.
        /// </returns>
        public bool DiskWriteBit(out bool one)
        {
            CellArrives();
            return WriteCell(out one);
        }

        private void CellArrives()
        {
            // Only a running transfer counts the clocks between two cells.
            if (_diskTransfer != DiskTransfer.Off) _wake?.Invoke();
            _diskClocksWithoutCell = 0;
        }

        /// <inheritdoc/>
        public int DiskWordsWanted(out bool toMemory)
        {
            toMemory = _diskTransfer != DiskTransfer.Write;
            if (_diskTransfer == DiskTransfer.Read) _diskSlotsLeft = _diskWordCount;
            else if (_diskTransfer == DiskTransfer.Write) _diskSlotsLeft = System.Math.Min(DiskBufferWords, _diskLength - (_diskSending ? 1 : 0)) - _diskWordCount;
            else _diskSlotsLeft = 0;
            return _diskSlotsLeft;
        }

        /// <inheritdoc/>
        public ushort DiskWordToMemory()
        {
            _diskSlotsLeft--;
            if (_diskWordCount == 0) return 0;
            ushort word = TakeDiskWord();
            // The end is looked for only here, after the last slot of the line. A word that came from
            // the disk since the slots were asked for is lost: "the last word may not arrive" (chapter 8,
            // DSKLEN; how it happens is not in the Commodore manuals).
            if (_diskTransfer == DiskTransfer.Read && _diskLength == 0 && _diskSlotsLeft <= 0) FinishDiskTransfer();
            return word;
        }

        /// <inheritdoc/>
        public void DiskWordFromMemory(ushort value)
        {
            if (_diskTransfer == DiskTransfer.Write && _diskWordCount < DiskBufferWords) _diskWords[_diskWordCount++] = value;
        }

        private void ResetDisk()
        {
            _diskTransfer = DiskTransfer.Off;
            _diskControl = 0;
            _diskLastControl = 0;
            _diskLength = 0;
            _diskGateOpen = false;
            _diskWordCount = 0;
            _diskSending = false;
            _diskSlotsLeft = 0;
            _diskShifter = 0;
            _diskBitCount = 0;
            _diskSync = 0;
            _diskSyncMatched = false;
            _diskByte = 0;
            _diskHalfCell = false;
            _diskSkipCell = false;
            _diskSecondCell = false;
            _diskClocksWithoutCell = 0;
        }

        // One colour clock. With no drive on the pins a running transfer still moves on, with empty
        // cells, so that it comes to its end (not in the Commodore manuals).
        private void TickDisk()
        {
            if (_diskTransfer == DiskTransfer.Off) return;
            // A turning drive never lets two cell times go by.
            if (++_diskClocksWithoutCell < 2 * ClocksInCell) return;
            _diskClocksWithoutCell = ClocksInCell;
            if (!WriteCell(out _)) ReadCell(false);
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
                case AmigaRegister.DSKSYNC: WriteDiskSync(value); return true;
                default: return false;
            }
        }

        private bool ReadDiskRegister(int offset, bool peek, out ushort value)
        {
            value = 0;
            if (offset != AmigaRegister.DSKBYTR) return false;
            value = (ushort)(_diskByte
                | (_diskTransfer != DiskTransfer.Off && DiskDmaOn ? 0x4000 : 0)
                | ((_diskControl & 0x4000) >> 1)
                | (_diskShifter == _diskSync ? 0x1000 : 0));
            // Reading takes the byte: bit 15 goes back to 0.
            if (!peek) _diskByte &= 0x7FFF;
            return true;
        }

        // DSKLEN: bit 15 starts the transfer when it is written as 1 twice in a row. A write also needs
        // bit 14 in both (not in the Commodore manuals).
        private void WriteDiskLength(ushort value)
        {
            int twice = value & _diskLastControl;
            _diskLastControl = value;
            _diskControl = value;
            _diskLength = value & 0x3FFF;
            if ((value & 0x8000) == 0)
            {
                // Stops at once, with no interrupt.
                _diskTransfer = DiskTransfer.Off;
                return;
            }
            if ((twice & 0x8000) != 0)
            {
                // A running read only gets a new length (not in the Commodore manuals).
                if (_diskTransfer == DiskTransfer.Read && (value & 0x4000) == 0) return;
                StartDiskTransfer(DiskTransfer.Read);
            }
            if (_diskTransfer == DiskTransfer.Off) return;
            if (_diskLength == 0)
            {
                // Nothing to move: over at once, or when the sync word comes (not in the Commodore
                // manuals).
                if (_diskGateOpen) FinishDiskTransfer();
                return;
            }
            if ((twice & 0x4000) == 0) return;
            // A write of one word ends at once and writes nothing (not in the Commodore manuals).
            if (_diskLength == 1) FinishDiskTransfer();
            else StartDiskTransfer(DiskTransfer.Write);
        }

        private void StartDiskTransfer(DiskTransfer transfer)
        {
            _diskTransfer = transfer;
            _diskWordCount = 0;
            _diskSending = false;
            _diskSlotsLeft = 0;
            _diskClocksWithoutCell = 0;
            _diskSecondCell = false;
            _diskGateOpen = (_diskAudioControl & WaitForSync) == 0;
            // The bit after the start is the first of a word. Seen in one read on an Amiga 500 (not in the
            // Commodore manuals); with word sync on, the sync word does this.
            if (_diskGateOpen) _diskBitCount = 0;
            if (transfer == DiskTransfer.Write)
            {
                _diskShifter = 0;
                _diskBitCount = 0;
                _diskByte &= 0x7FFF;
            }
            _diskSyncMatched &= _diskShifter == _diskSync;
        }

        private void FinishDiskTransfer()
        {
            _diskTransfer = DiskTransfer.Off;
            _diskControl = 0;
            _diskLength = 0;
            _diskWordCount = 0;
            _diskSending = false;
            Request(DiskBlockDone);
        }

        private void WriteDiskSync(ushort value)
        {
            if (value != _diskSync) _diskSyncMatched = false;
            _diskSync = value;
            if (_diskShifter != value || _diskSyncMatched) return;
            // The word is under the head already (not in the Commodore manuals).
            _diskSyncMatched = true;
            Request(DiskSyncFound);
        }

        private void ReadCell(bool one)
        {
            // The head writes: nothing is read.
            if (_diskTransfer == DiskTransfer.Write && _diskGateOpen) return;
            if ((_diskAudioControl & TwoMicrosecondBits) != 0)
            {
                _diskHalfCell = false;
                _diskSkipCell = false;
            }
            else if (!JoinCells(ref one)) return;

            _diskShifter = (ushort)((_diskShifter << 1) | (one ? 1 : 0));
            if (_diskBitCount == 15) StoreDiskWord();

            bool lineUp = (_diskAudioControl & LineUpOnTopBit) != 0;
            // GCR: a byte begins with a one, so zeros before it do not count.
            bool counts = !lineUp || one || (_diskBitCount & 7) != 0;
            if (!counts) _diskShifter = _diskBitCount == 0 ? (ushort)0 : (ushort)(_diskShifter >> 1);
            else if ((_diskBitCount & 7) == 7 && (_diskControl & 0xC000) != 0x4000) _diskByte = 0x8000 | (_diskShifter & 0xFF);

            if (_diskShifter != _diskSync) _diskSyncMatched = false;
            else if (!lineUp && SyncWordSeen()) return;
            if (counts) _diskBitCount = (_diskBitCount + 1) & 15;
        }

        // 4 microsecond bits are two cells long. A one in the second cell came late, so the next bit
        // begins one cell later (not in the Commodore manuals). False while there is no whole bit.
        private bool JoinCells(ref bool one)
        {
            if (_diskSkipCell)
            {
                _diskSkipCell = false;
                return false;
            }
            _diskHalfCell = !_diskHalfCell;
            if (_diskHalfCell)
            {
                _diskFirstHalf = one;
                return false;
            }
            _diskSkipCell = one;
            one |= _diskFirstHalf;
            return true;
        }

        // The last 16 bits are the sync word. True when the next bit is the first of a word.
        private bool SyncWordSeen()
        {
            if (!_diskSyncMatched)
            {
                // Once for each match, and not for a write (not in the Commodore manuals).
                _diskSyncMatched = true;
                if (_diskTransfer != DiskTransfer.Write) Request(DiskSyncFound);
            }
            bool waits = _diskTransfer != DiskTransfer.Off && !_diskGateOpen;
            if (waits)
            {
                // The sync word itself is not stored; the word after it is.
                _diskGateOpen = true;
                if (_diskLength == 0) FinishDiskTransfer();
            }
            if ((_diskAudioControl & WaitForSync) == 0) return false;
            _diskBitCount = 0;
            return true;
        }

        private void StoreDiskWord()
        {
            if (_diskTransfer != DiskTransfer.Read || !_diskGateOpen || _diskLength == 0 || !DiskDmaOn) return;
            // ASSUMPTION: a word that finds the buffer full is lost. No source tells; two words come in
            // each line and three can leave, so it cannot happen while the slots are given.
            if (_diskWordCount == DiskBufferWords) return;
            _diskLength--;
            // The last word of a read is lost when the buffer is empty, because the end is looked for
            // before the word is in it (chapter 8 tells that it may not arrive; why is not in the
            // Commodore manuals).
            if (_diskLength == 0 && _diskWordCount == 0) FinishDiskTransfer();
            else _diskWords[_diskWordCount++] = _diskShifter;
        }

        private bool WriteCell(out bool one)
        {
            one = false;
            if (_diskTransfer != DiskTransfer.Write || !_diskGateOpen || !DiskDmaOn) return false;
            if (!_diskSending)
            {
                if (_diskWordCount == 0) return false;
                _diskOutgoing = TakeDiskWord();
                _diskSending = true;
            }
            if ((_diskAudioControl & TwoMicrosecondBits) != 0) _diskSecondCell = false;
            // The pulse of a 4 microsecond one is in its first cell.
            one = !_diskSecondCell && ((_diskOutgoing >> (15 - _diskBitCount)) & 1) != 0;
            bool written = _diskLength > 1 || _diskBitCount < 16 - LostBits;
            if ((_diskAudioControl & TwoMicrosecondBits) == 0)
            {
                _diskSecondCell = !_diskSecondCell;
                if (_diskSecondCell) return written;
            }
            _diskBitCount++;
            // The byte register follows the bit counter, but no data comes in.
            if ((_diskBitCount & 7) == 0) _diskByte = 0x8000;
            if (_diskBitCount < 16) return written;
            _diskBitCount = 0;
            _diskSending = false;
            _diskLength--;
            if (_diskLength == 0) FinishDiskTransfer();
            return written;
        }

        private ushort TakeDiskWord()
        {
            ushort word = _diskWords[0];
            _diskWords[0] = _diskWords[1];
            _diskWords[1] = _diskWords[2];
            _diskWordCount--;
            return word;
        }

        private enum DiskTransfer
        {
            Off,
            Read,
            Write,
        }
    }
}
