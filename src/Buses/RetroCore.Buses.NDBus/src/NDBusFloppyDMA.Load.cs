//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Common;

namespace RetroCore.Buses.NDBus
{
    // The LOAD button's byte load (load code 1560), step by step as the card's own Z80 program
    // does it: ROM 34300G, 1AE8H to 1C04H. The CPU writes control word 4005 octal, waits for ready,
    // reads one byte, and writes 4005 again.
    //
    // What brings the FIRST byte, with only one control word written: the interrupt chip's input
    // for "control word" (CLK0 of 13E) is the ready flip-flop OR "the Z80 reads the interrupt
    // chip" (gates 9D and 15E, drawing 3112 print B, sheet 3), and it counts falling edges. The
    // program reads port 10H just before it waits (1BE3H), so a control word that is still
    // waiting interrupts once more. The same happens after every 2048 bytes, when the CPU's next
    // control word came while the program was reading the floppy with that interrupt off.
    public partial class NDBusFloppyDMA
    {
        private enum LoadStep
        {
            /// <summary>No byte load.</summary>
            None,

            /// <summary>The program reads 2048 bytes from the floppy.</summary>
            ReadingFloppy,

            /// <summary>The program stands at HALT (1BEEH) until the CPU's next control word.</summary>
            WaitingForControlWord,

            /// <summary>The interrupt routine puts the next byte in the data register.</summary>
            SendingByte,

            /// <summary>The last byte is sent; the program goes back to its ordinary work.</summary>
            Ending,
        }

        /// <summary>
        /// ND-100 instruction times from a control word to ready: interrupt answer 19, OUT 11 and
        /// OUTI 16 or OUTI twice, RETI 14, OUT (57H) 11 = 71 Z80 clocks at 4 MHz (Z80 CPU manual;
        /// 4 MHz: drawing sheet 3) = 17.75 microseconds, at 507,500 instructions a second.
        /// </summary>
        private const ushort LoadByteTicks = 9;

        /// <summary>
        /// ND-100 instruction times from "ready" for the last byte (1BEFH) until the program reads
        /// the control word register again (031CH): the instructions on that way add up to 647 Z80
        /// clocks, 162 microseconds. The CPU's microcode writes 4005 once more after the last
        /// byte, and the loaded program's own first control word often comes within this time. The
        /// card then sees only the later one, because the register holds one word.
        /// </summary>
        private const ushort LoadEndTicks = 82;

        /// <summary>The program at 1A81H, sent when a load fails: "6000", CR, LF, "0!", load
        /// address 6000 octal, one word 0, checksum 0, end. It starts at 6000 octal and runs into
        /// the error text program, which DMA has put at 6001 octal.</summary>
        private static readonly byte[] LoadErrorStarter =
        {
            0x36, 0x30, 0x30, 0x30, 0x0D, 0x0A, 0x30, 0x21, 0x0C, 0x00, 0x00, 0x01, 0x00, 0x00, 0x00, 0x00,
            0x00, 0x00,
        };

        /// <summary>Where the error text program goes: BC = 0C01H at 1F68H.</summary>
        private const uint LoadErrorImageAddress = 0x0C01;

        private LoadStep _loadStep;
        private int _loadNumber;               // tells a late delay of an earlier load from this one's
        private byte _loadUnit;
        private long _loadPosition;            // where on the floppy the next 2048 bytes are
        private int _loadBytesLeft;            // after the part that is being sent (20ABH, 20ACH)
        private int _loadPartLeft;             // of the part that is being sent (D, E, B)
        private int _loadPointer;              // Z80 address of the next byte (HL)
        private bool _loadTwoBytes;            // interrupt routine 1BF7H (two bytes) or 1BFFH (one)
        private bool _loadControlWordWaiting;  // the ready flip-flop is off: a control word waits
        private int _controlWordNumber;        // tells the delay of an earlier control word from the last one's

        /// <summary>
        /// ND-100 instruction times from a control word until the program has looked at the
        /// pointer (0332H, 350 Z80 clocks), and from there to "ready" (038EH, 34 clocks).
        /// </summary>
        private const ushort PointerLookTicks = 44;
        private const ushort PointerToReadyTicks = 5;

        /// <summary>Low pointer 2000 octal: the word count the CPU's disk load writes to N+7.</summary>
        private const ushort BlockLoadPointer = 0x0400;

        /// <summary>
        /// True: control word bit 2 sends the bootstrap to the CPU byte by byte, as the real card
        /// does. False: the older model, where the host puts the whole program in memory
        /// (<see cref="OnAutoloadRequest"/>).
        /// </summary>
        public bool SendsLoadBytes { get; set; }

        /// <summary>
        /// Every control word takes "ready" away (flip-flop 13C, drawing sheet 2) and is looked at
        /// by the program (030CH). One that asks for nothing gives "ready" back (038DH), unless
        /// the low pointer is 2000 octal: then the CPU's disk load (load code 21560) wrote it, and
        /// the card copies the first 2048 bytes of the floppy to address 0 (1C05H, 034DH).
        /// </summary>
        private void LookAtControlWord(ControlWordBits control)
        {
            _controlWordNumber++;
            const ControlWordBits Asking = ControlWordBits.ActivateAutoload | ControlWordBits.TestMode
                | ControlWordBits.DeviceClear | ControlWordBits.ExecuteCommand;
            if ((control & Asking) != 0 || (rsr1 & StatusRegister1Bits.DeviceActive) != 0) return;

            rsr1 &= ~StatusRegister1Bits.ReadyForTransfer;
            rsr1 |= StatusRegister1Bits.DeviceActive;
            QueueIODelay(PointerLookTicks, IdleControlWordPointer, _controlWordNumber, InterruptLevel);
        }

        private bool IdleControlWordPointer(int controlWordNumber)
        {
            if (controlWordNumber != _controlWordNumber) return false;

            // 0329H: the streamer bit goes straight to "ready" (it is one of the bits that are not 0).
            bool plain = (lastControlWord & (ushort)ControlWordBits.EnableStreamer) == 0;
            if (plain && (ushort)pointerLO == BlockLoadPointer)
            {
                rsr1 &= ~(StatusRegister1Bits.InclusiveOrReg2 | StatusRegister1Bits.HardError);
                errorCode = ErrorCode.TRANSFER_OK;
                QueueIODelay(IODELAY_FLOPPY, BlockLoadRead, controlWordNumber, InterruptLevel);
                return false;
            }

            QueueIODelay(PointerToReadyTicks, IdleControlWordReady, controlWordNumber, InterruptLevel);
            return false;
        }

        private bool IdleControlWordReady(int controlWordNumber)
        {
            if (controlWordNumber != _controlWordNumber) return false;

            rsr1 &= ~StatusRegister1Bits.DeviceActive;
            rsr1 |= StatusRegister1Bits.ReadyForTransfer;
            SetInterruptBit((rsr1 & StatusRegister1Bits.InterruptEnabled) != 0);
            return false;
        }

        private bool BlockLoadRead(int controlWordNumber)
        {
            if (controlWordNumber != _controlWordNumber) return false;

            byte unit = CurrentUnit;
            z80BootBlockStaged = false;
            if (!IsDeviceAttached(unit) || !StageBootBlock(unit))
            {
                errorCode = ErrorCode.DRIVE_NOT_READY;
            }
            else
            {
                for (int i = 0; i < BootBlockBytes; i += 2)
                {
                    DMAWrite((uint)(i >> 1), (ushort)((Z80ReadByte(Z80StagingBuffer + i) << 8) | Z80ReadByte(Z80StagingBuffer + i + 1)));
                }
            }

            return AutoLoadEnd(unit); // the same end as every command: 06B3H
        }

        /// <summary>Control word bit 2 with no load running: ROM 1AE8H.</summary>
        private void StartByteLoad()
        {
            _loadNumber++;
            _loadUnit = CurrentUnit;
            _loadPosition = 0;
            _loadBytesLeft = 0;
            _loadPartLeft = 0;
            _loadControlWordWaiting = true;
            _loadStep = LoadStep.ReadingFloppy;
            errorCode = ErrorCode.TRANSFER_OK;
            QueueIODelay(IODELAY_FLOPPY, ByteLoadFirstPartRead, _loadNumber, InterruptLevel);
        }

        /// <summary>Device clear restarts the Z80: whatever load was running is gone.</summary>
        private void StopByteLoad()
        {
            _loadNumber++;
            _loadStep = LoadStep.None;
        }

        /// <summary>
        /// A control word while a load is running. Its bits do not matter: the interrupt routine
        /// is the one that sends the next byte.
        /// </summary>
        /// <returns>False when no load is running.</returns>
        private bool ByteLoadTakesControlWord()
        {
            if (_loadStep == LoadStep.None) return false;

            rsr1 &= ~StatusRegister1Bits.ReadyForTransfer;
            rsr1 |= StatusRegister1Bits.DeviceActive;
            SetInterruptBit(false);

            if (_loadStep == LoadStep.WaitingForControlWord) QueueNextLoadByte();
            else _loadControlWordWaiting = true;
            return true;
        }

        private bool ByteLoadFirstPartRead(int loadNumber)
        {
            if (loadNumber != _loadNumber) return false;

            selectedDrive = _loadUnit;
            ErrorCode problem = IsDeviceAttached(_loadUnit) ? FindBootstrap() : ErrorCode.DRIVE_NOT_READY;
            if (problem != ErrorCode.TRANSFER_OK)
            {
                Log($"Load from unit {_loadUnit} failed, error {Numeric.Num2Str((ushort)problem, 2)}");
                SendLoadError(problem);
                return false;
            }

            StartLoadPart();
            return false;
        }

        /// <summary>
        /// ROM 1AECH to 1B82H: finds the "!", checks the number in front of it, and works out how
        /// many bytes the CPU will ask for.
        /// </summary>
        private ErrorCode FindBootstrap()
        {
            z80BootBlockStaged = false;
            if (!StageBootBlock(_loadUnit)) return ErrorCode.NO_BOOTSTRAP_FOUND_ON_DISKETTE;

            // 1AEC-1AF6: CPIR for "!". PO is also taken when it is the last byte.
            int hl = Z80StagingBuffer;
            int count = BootBlockBytes;
            bool found = false;
            while (count > 0 && !found)
            {
                found = Z80ReadByte(hl) == (byte)'!';
                hl++;
                count--;
            }

            if (!found || count == 0) return ErrorCode.NO_BOOTSTRAP_FOUND_ON_DISKETTE;
            int afterMark = hl;

            // 1AFA-1B06: back to the CR in front of it, 256 bytes at most.
            found = false;
            for (int i = 0; i < 256 && !found; i++)
            {
                found = (Z80ReadByte(hl) & 0x7F) == 0x0D;
                hl--;
            }

            if (!found) return ErrorCode.NO_BOOTSTRAP_FOUND_ON_DISKETTE;

            // 1B09-1B14: an octal digit in front of the CR.
            hl--;
            int digit = (Z80ReadByte(hl) & 0x7F) - '0';
            if (digit < 0 || digit > 7) return ErrorCode.NO_BOOTSTRAP_FOUND_ON_DISKETTE;

            // 1B17-1B22: every other byte of the first 256 zero means one character in each word.
            int highBytes = 0;
            for (int i = 0; i < 256; i += 2) highBytes |= Z80ReadByte(Z80StagingBuffer + i);
            _loadTwoBytes = highBytes == 0;

            int total;
            if (_loadTwoBytes)
            {
                // 1B24-1B41: the floppy monitors that are too old for this card.
                hl = afterMark - 3;
                if (Z80ReadByte(hl) == 0x32 && Z80ReadByte(hl + 10) == 0x40)
                {
                    int sum = 0x40;
                    for (int i = 0; i < 10; i++) sum ^= Z80ReadByte(hl + 20 + (i * 2));
                    if (sum == 0x52) return ErrorCode.WRONG_BOOTSTRAP;
                }

                // 1B44-1B5F: the word count is two characters, each word four bytes here.
                hl = afterMark + 5;
                int words = (Z80ReadByte(hl) << 8) | Z80ReadByte(hl + 2);
                total = ((words * 4) + (hl + 2 - (Z80StagingBuffer - 1)) + 6) & 0xFFFF;
            }
            else
            {
                // 1B64-1B82
                hl = afterMark + 2;
                int words = (Z80ReadByte(hl) << 8) | Z80ReadByte(hl + 1);
                total = (words * 2) + (hl + 1 - (Z80StagingBuffer - 1)) + 4;
            }

            _loadBytesLeft = total;
            return ErrorCode.TRANSFER_OK;
        }

        /// <summary>ROM 1B8AH to 1BE5H: the next 2048 bytes, or what is left, are ready to be sent.</summary>
        private void StartLoadPart()
        {
            _loadPartLeft = Math.Min(_loadBytesLeft, BootBlockBytes);
            _loadBytesLeft -= _loadPartLeft;
            _loadPointer = Z80StagingBuffer;
            _loadStep = LoadStep.WaitingForControlWord;
            if (_loadControlWordWaiting) QueueNextLoadByte();
        }

        private void QueueNextLoadByte()
        {
            _loadControlWordWaiting = false;
            _loadStep = LoadStep.SendingByte;
            QueueIODelay(LoadByteTicks, ByteLoadSendByte, _loadNumber, InterruptLevel);
        }

        /// <summary>ROM 1BF7H or 1BFFH, and OUT (57H) at 1BEFH.</summary>
        private bool ByteLoadSendByte(int loadNumber)
        {
            if (loadNumber != _loadNumber) return false;

            if (_loadTwoBytes)
            {
                dataOut = (ushort)((Z80ReadByte(_loadPointer) << 8) | Z80ReadByte(_loadPointer + 1));
                _loadPointer += 2;
                _loadPartLeft -= 2;
            }
            else
            {
                dataOut = Z80ReadByte(_loadPointer++);
                _loadPartLeft--;
            }

            rsr1 &= ~StatusRegister1Bits.DeviceActive;
            rsr1 |= StatusRegister1Bits.ReadyForTransfer;
            SetInterruptBit((rsr1 & StatusRegister1Bits.InterruptEnabled) != 0);

            if (_loadPartLeft > 0)
            {
                _loadStep = LoadStep.WaitingForControlWord;
            }
            else if (_loadBytesLeft > 0)
            {
                // 1BB1-1BD0: the next 2048 bytes are read at once, before the CPU asks.
                _loadPosition += BootBlockBytes;
                _loadStep = LoadStep.ReadingFloppy;
                QueueIODelay(IODELAY_FLOPPY, ByteLoadNextPartRead, _loadNumber, InterruptLevel);
            }
            else
            {
                // 1BD2-1BDE: the next control word is an ordinary one again.
                _loadStep = LoadStep.Ending;
                QueueIODelay(LoadEndTicks, ByteLoadEnd, _loadNumber, InterruptLevel);
            }

            return false;
        }

        private bool ByteLoadEnd(int loadNumber)
        {
            if (loadNumber != _loadNumber) return false;

            _loadStep = LoadStep.None;
            if (_loadControlWordWaiting)
            {
                _loadControlWordWaiting = false;
                Write((int)Register.LoadControlWord, lastControlWord);
            }

            return false;
        }

        private bool ByteLoadNextPartRead(int loadNumber)
        {
            if (loadNumber != _loadNumber) return false;

            byte[] block = ReadBlockFromStorage(_loadUnit, _loadPosition, BootBlockBytes);
            if (block == null || block.Length < BootBlockBytes)
            {
                Log($"Load from unit {_loadUnit}: could not read at byte {_loadPosition}");
                SendLoadError(ErrorCode.DRIVE_NOT_READY);
                return false;
            }

            Array.Copy(block, 0, z80Ram, Z80RamIndex(Z80StagingBuffer), BootBlockBytes);
            ReturnBlockBuffer(block);
            z80BootBlockStaged = false;
            StartLoadPart();
            return false;
        }

        /// <summary>
        /// ROM 1F2AH to 1F7FH: the error text program goes to memory by DMA, then the CPU gets a
        /// small program that starts it. The status register shows no error (06DDH jumps past it).
        /// </summary>
        private void SendLoadError(ErrorCode problem)
        {
            errorCode = ErrorCode.TRANSFER_OK;
            DmaAutoloadErrorImage(problem, LoadErrorImageAddress);

            Array.Copy(LoadErrorStarter, 0, z80Ram, Z80RamIndex(Z80StagingBuffer), LoadErrorStarter.Length);
            z80BootBlockStaged = false;
            _loadTwoBytes = false;
            _loadBytesLeft = LoadErrorStarter.Length;
            StartLoadPart();
        }
    }
}
