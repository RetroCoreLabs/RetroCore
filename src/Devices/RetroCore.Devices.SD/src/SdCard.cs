//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using RetroCore.Abstractions.Chips;
using RetroCore.Abstractions.Storage;
using RetroCore.Buses.SPI;
using RetroCore.Chips.Base;
using RetroCore.Common;

namespace RetroCore.Devices.SD
{
    /// <summary>
    /// Raised for every command frame the card accepts, for logging and tests.
    /// </summary>
    /// <param name="index">
    /// The command index, 0 to 63.
    /// </param>
    /// <param name="isAppCommand">
    /// True when the command followed CMD55, so it is ACMD index.
    /// </param>
    /// <param name="argument">
    /// The 32-bit argument.
    /// </param>
    /// <param name="r1">
    /// The R1 status byte the card answered with, or -1 when the card gave no answer.
    /// </param>
    public delegate void SdCommandHandler(int index, bool isAppCommand, uint argument, int r1);

    /// <summary>
    /// An SDHC memory card driven in SPI mode, its 512-byte blocks read and written through the StorageManager.
    /// </summary>
    /// <remarks>
    /// Written from the SD Physical Layer Simplified Specification (SD Association), chapter 7 "SPI Mode". Every rule
    /// below names the part of the specification it comes from; where a value is a choice of this model rather than
    /// a rule of the specification, the comment says so.
    ///
    /// Power-up and mode: a card powers up in SD mode. It switches to SPI mode when it receives CMD0 while its chip
    /// select is low ("Mode Selection and Initialization"). In SD mode the card answers on its CMD pin, which in the
    /// SPI wiring is the master's MOSI line, so nothing appears on MISO; this model therefore stays silent until that
    /// first CMD0. CMD0 must carry a valid CRC7 because the card is still in SD mode when it checks it.
    ///
    /// Command frame: six bytes, the first with its top two bits 01 (start bit 0, transmission bit 1), then a 32-bit
    /// argument, then CRC7 and the end bit ("Command Format"). This model looks for the start of a frame on byte
    /// boundaries; the real card looks bit by bit, but every host driver read for this model sends byte-aligned
    /// frames.
    ///
    /// Response timing: the response follows the command after NCR bytes, NCR being 1 to 8 byte times ("Timing
    /// Values" table: NCR min 1, max 8). <see cref="ResponseDelayBytes"/> is that NCR; it defaults to 1.
    ///
    /// CRC checking: off in SPI mode unless CMD59 turns it on, except that CMD8 is always checked ("Bus
    /// Protection").
    ///
    /// Idle state: until ACMD41 finishes initialization the card is idle (R1 bit 0 set) and accepts only CMD0, CMD1,
    /// CMD8, CMD55, ACMD41, CMD58 and CMD59; anything else is an illegal command ("Card Initialization"). This card
    /// is a High Capacity card (CCS = 1): ACMD41 with HCS = 0 never finishes initialization, and block commands take
    /// a block number, not a byte address ("Read/Write Operations: Block length").
    ///
    /// Data tokens ("Data Response and Data Tokens"): a read block is a start token $FE, 512 data bytes, and a CRC16
    /// sent high byte first, after NAC filler bytes of $FF (<see cref="AccessDelayBytes"/>, at least one). A write
    /// block is announced by $FE (CMD24) or $FC (CMD25) from the host; $FD ends a CMD25. Each written block is
    /// answered with a data response token of the form xxx0sss1; the card then holds MISO low while it programs.
    /// The x bits are not defined by the specification. This card sends them as 1, so an accepted block answers $E5:
    /// the NitrOS-9 MOOH driver llsd65spi compares the token with $E5 exactly (level2mooh modules/llsd65spi.asm,
    /// "cmpa #$E5"), which says the cards it was tested with drive those bits high.
    ///
    /// Programming time: the busy time after a write is real time on a real card. This model counts it in byte
    /// clocks while the card is selected (<see cref="WriteBusyBytes"/>, default 8). The NitrOS-9 MOOH driver waits to
    /// see at least one busy $00 byte before it waits for $FF, so the count must not be zero.
    ///
    /// Commands not modelled answer R1 with the illegal-command bit and are listed in
    /// <see cref="UnsupportedCommands"/>, and logged, so a program that needs one shows up instead of being fed a
    /// made-up answer.
    ///
    /// Only SPI clock modes 0 and 3 are modelled. The card samples data on the rising clock edge, which only those
    /// two modes provide ("SPI Bus Protocol"); a master shifting in mode 1 or 2 throws, rather than the model
    /// pretending to know what bits the card would see.
    /// </remarks>
    [Chip(25_000_000,
        Name = "SD Card (SPI)",
        Description = "SDHC memory card in SPI mode - CMD0/8/9/10/12/13/16/17/18/24/25/55/58/59, ACMD41, 512-byte blocks through the StorageManager",
        Manufacturer = "SD Association (specification)",
        PartNumber = "SDHC",
        Year = 2006)]
    [ChipIndirectRegisterMap(typeof(SdCardRegister), RegisterWidthBytes = 4)]
    public sealed class SdCard : ChipBase, ISpiDevice, IStorageCallbackReceiver, IIndirectRegisterFile
    {
        /// <summary>
        /// Bytes in one block.
        /// </summary>
        public const int BlockSize = 512;

        // R1 bits, SD spec "Format R1".
        private const byte R1Idle = 0x01;
        private const byte R1IllegalCommand = 0x04;
        private const byte R1CrcError = 0x08;
        private const byte R1ParameterError = 0x40;

        // Tokens, SD spec "Data Response and Data Tokens".
        private const byte TokenStartBlock = 0xFE;
        private const byte TokenStartMultiWrite = 0xFC;
        private const byte TokenStopTran = 0xFD;
        private const byte DataErrorOutOfRange = 0x08;

        // Data response tokens with the undefined top bits driven high (see the class remarks).
        private const byte DataAccepted = 0xE5;
        private const byte DataCrcError = 0xEB;
        private const byte DataWriteError = 0xED;

        // OCR, SD spec "OCR register": bit 31 = card power-up status (set when initialization is done), bit 30 = CCS,
        // bits 23-15 = the 2.7-3.6 V window.
        private const uint OcrVoltageWindow = 0x00FF8000;
        private const uint OcrPowerUpDone = 0x80000000;
        private const uint OcrCcs = 0x40000000;

        private enum Phase
        {
            // Waiting for the start of a command frame.
            Ready,

            // Collecting the six bytes of a command frame.
            Command,

            // CMD24 / CMD25: waiting for the start token from the host.
            WriteWaitToken,

            // Receiving 512 data bytes and the CRC16.
            WriteData,
        }

        private readonly int _unit;
        private readonly byte[] _frame = new byte[6];
        private readonly byte[] _block = new byte[BlockSize];
        private readonly byte[] _writeBlock = new byte[BlockSize + 2];
        private readonly byte[] _out = new byte[1024];
        private readonly List<string> _unsupported = new List<string>();

        private string _controllerId = string.Empty;
        private BlockReadDelegate? _readBlock;
        private BlockWriteDelegate? _writeBlockCallback;
        private IsMountedDelegate? _isMounted;
        private DeviceInfoDelegate? _deviceInfo;

        private bool _selected;
        private bool _spiMode;
        private bool _idle = true;
        private bool _crcOn;
        private bool _appCommand;
        private int _initCallsLeft;
        private Phase _phase = Phase.Ready;
        private int _frameCount;
        private int _outHead;
        private int _outCount;
        private int _busyBytes;
        private bool _streamRead;
        private uint _streamBlock;
        private bool _multiWrite;
        private uint _writeAddress;
        private int _writeCount;

        /// <summary>
        /// Creates an SD card.
        /// </summary>
        /// <param name="unit">
        /// The storage unit number passed to the block callbacks.
        /// </param>
        /// <param name="name">
        /// Diagnostic name.
        /// </param>
        public SdCard(int unit = 0, string name = "SD")
        {
            _unit = unit;
            Name = name;
            Reset();
        }

        /// <summary>
        /// Raised for every command frame the card accepted.
        /// </summary>
        public event SdCommandHandler? CommandReceived;

        /// <summary>
        /// NCR: filler bytes of $FF between the end of a command frame and its response. 1 to 8 on a real card.
        /// </summary>
        public int ResponseDelayBytes { get; set; } = 1;

        /// <summary>
        /// NAC: filler bytes of $FF between a read command's R1 and the start token of its data. At least 1.
        /// </summary>
        public int AccessDelayBytes { get; set; } = 1;

        /// <summary>
        /// Busy byte clocks after each written block. Must be 1 or more; see the class remarks.
        /// </summary>
        public int WriteBusyBytes { get; set; } = 8;

        /// <summary>
        /// How many ACMD41 commands the card answers as still idle before it reports ready. 0 = ready at the first.
        /// </summary>
        /// <remarks>
        /// A real card takes up to one second to initialize; the number of ACMD41 polls that takes depends on the host.
        /// This model counts polls instead of time. The value is used from the next CMD0.
        /// </remarks>
        public int InitBusyPolls { get; set; }

        /// <summary>
        /// True once CMD0 has put the card in SPI mode.
        /// </summary>
        public bool InSpiMode => _spiMode;

        /// <summary>
        /// True while the card is in the idle (initializing) state.
        /// </summary>
        public bool IsIdle => _idle;

        /// <summary>
        /// Commands that arrived but are not modelled, as text such as "ACMD51", in order of arrival.
        /// </summary>
        public IReadOnlyList<string> UnsupportedCommands => _unsupported;

        /// <summary>
        /// True when an image is mounted. Without one the card is absent: it never answers.
        /// </summary>
        public bool IsMounted => _isMounted != null && _isMounted(_controllerId, _unit);

        /// <summary>
        /// Card capacity in 512-byte blocks, from the mounted image size.
        /// </summary>
        public uint CapacityBlocks
        {
            get
            {
                DeviceInfo? info = _deviceInfo?.Invoke(_controllerId, _unit);
                if (info == null)
                {
                    return 0;
                }

                long blocks = info.Size / BlockSize;
                return blocks > uint.MaxValue ? uint.MaxValue : (uint)blocks;
            }
        }

        /// <inheritdoc/>
        public int StorageSlotCount => 1;

        /// <inheritdoc/>
        public void WireStorageCallbacks(
            string controllerId,
            BlockReadDelegate readBlock,
            BlockWriteDelegate writeBlock,
            IsMountedDelegate isMounted,
            DeviceInfoDelegate deviceInfo)
        {
            _controllerId = controllerId;
            _readBlock = readBlock;
            _writeBlockCallback = writeBlock;
            _isMounted = isMounted;
            _deviceInfo = deviceInfo;
        }

        /// <summary>
        /// Power-cycles the card: back to SD mode, idle, CRC checking off, nothing in progress.
        /// </summary>
        /// <remarks>
        /// An SD card has no reset pin. Only power-on (or CMD0) resets it, so a host machine calls this on power-on,
        /// not on its reset button.
        /// </remarks>
        public override void Reset()
        {
            _spiMode = false;
            _idle = true;
            _crcOn = false;
            _appCommand = false;
            _initCallsLeft = InitBusyPolls;
            AbortTransfer();
            _busyBytes = 0;
        }

        /// <inheritdoc/>
        public void SetSelected(bool selected)
        {
            if (_selected && !selected)
            {
                // Chip select going high ends whatever frame or data transfer was under way. A block being
                // programmed keeps programming (the busy count is kept), as a real card does.
                AbortTransfer();
            }

            _selected = selected;
        }

        /// <inheritdoc/>
        public byte Exchange(byte mosi, SpiMode mode)
        {
            if (mode == SpiMode.Mode1 || mode == SpiMode.Mode2)
            {
                throw new NotSupportedException(
                    "SD card: SPI mode " + ((int)mode).ToString(System.Globalization.CultureInfo.InvariantCulture)
                    + " shifts on the falling edge; the card samples on the rising edge and what it would see is not modelled.");
            }

            if (!IsMounted)
            {
                // No card in the slot: nothing drives MISO.
                return 0xFF;
            }

            // MISO for this byte time comes from what the card had already decided to send.
            byte miso;
            if (_outCount > 0)
            {
                miso = _out[_outHead];
                _outHead = (_outHead + 1) % _out.Length;
                _outCount--;
            }
            else if (_busyBytes > 0)
            {
                miso = 0x00;
                _busyBytes--;
            }
            else
            {
                miso = 0xFF;
            }

            ProcessMosi(mosi);

            // A CMD18 keeps sending blocks until CMD12 arrives.
            if (_streamRead && _outCount == 0 && _phase != Phase.Command)
            {
                QueueReadBlock(_streamBlock);
                _streamBlock++;
            }

            return miso;
        }

        private void ProcessMosi(byte mosi)
        {
            switch (_phase)
            {
                case Phase.Command:
                    _frame[_frameCount++] = mosi;
                    if (_frameCount == _frame.Length)
                    {
                        _phase = Phase.Ready;
                        ExecuteCommand();
                    }

                    return;

                case Phase.WriteWaitToken:
                    if (_busyBytes > 0 || _outCount > 0)
                    {
                        // The card is still answering the previous block; the host is only clocking.
                        return;
                    }

                    if (mosi == TokenStartBlock && !_multiWrite)
                    {
                        _writeCount = 0;
                        _phase = Phase.WriteData;
                    }
                    else if (mosi == TokenStartMultiWrite && _multiWrite)
                    {
                        _writeCount = 0;
                        _phase = Phase.WriteData;
                    }
                    else if (mosi == TokenStopTran && _multiWrite)
                    {
                        // Stop Tran token: one byte later the card goes busy (spec "Multiple Block Write").
                        _multiWrite = false;
                        _phase = Phase.Ready;
                        Enqueue(0xFF);
                        _busyBytes = WriteBusyBytes;
                    }

                    return;

                case Phase.WriteData:
                    _writeBlock[_writeCount++] = mosi;
                    if (_writeCount == _writeBlock.Length)
                    {
                        FinishWriteBlock();
                    }

                    return;

                default:
                    // Ready: a byte whose top two bits are 01 starts a command frame. While a CMD18 is streaming the
                    // card still listens, because CMD12 is sent in the middle of the data.
                    if ((_outCount == 0 || _streamRead) && _busyBytes == 0 && (mosi & 0xC0) == 0x40)
                    {
                        _frame[0] = mosi;
                        _frameCount = 1;
                        _phase = Phase.Command;
                    }

                    return;
            }
        }

        private void ExecuteCommand()
        {
            int index = _frame[0] & 0x3F;
            uint arg = (uint)((_frame[1] << 24) | (_frame[2] << 16) | (_frame[3] << 8) | _frame[4]);
            bool app = _appCommand;
            _appCommand = false;

            bool crcOk = (byte)((SdCrc.Crc7(_frame.AsSpan(0, 5)) << 1) | 1) == _frame[5];

            if (!_spiMode)
            {
                // SD mode: only CMD0 with a good CRC does anything visible on MISO (it selects SPI mode).
                if (index == 0 && crcOk && _selected)
                {
                    _spiMode = true;
                    GoIdle();
                    Respond(index, false, arg, R1Idle);
                }
                else
                {
                    CommandReceived?.Invoke(index, app, arg, -1);
                }

                return;
            }

            // CRC: CMD8 is always checked; the rest only after CMD59 turned checking on.
            if (!crcOk && (_crcOn || index == 8))
            {
                Respond(index, app, arg, (byte)(R1CrcError | IdleBit()));
                return;
            }

            if (index == 12 && _streamRead)
            {
                // STOP_TRANSMISSION: the data stops, then one stuff byte, then R1b (spec "Multiple Block Read").
                _streamRead = false;
                _outCount = 0;
                Enqueue(0xFF);
                Respond(index, app, arg, IdleBit());
                return;
            }

            if (_idle && !AllowedWhileIdle(index, app))
            {
                Respond(index, app, arg, (byte)(R1IllegalCommand | R1Idle));
                return;
            }

            if (app)
            {
                ExecuteAppCommand(index, arg);
                return;
            }

            switch (index)
            {
                case 0: // GO_IDLE_STATE
                    GoIdle();
                    Respond(index, false, arg, R1Idle);
                    return;

                case 8: // SEND_IF_COND, R7: voltage accepted and check pattern echoed (spec "Format R7")
                {
                    int vhs = (int)((arg >> 8) & 0x0F);
                    // 0001b = 2.7-3.6 V, the only range this card supports. Any other request is answered with the
                    // voltage-accepted field 0.
                    int accepted = vhs == 0x1 ? 0x1 : 0x0;
                    Respond(index, false, arg, IdleBit());
                    Enqueue(0x00); // command version 0
                    Enqueue(0x00);
                    Enqueue((byte)accepted);
                    Enqueue((byte)(arg & 0xFF));
                    return;
                }

                case 9: // SEND_CSD
                    Respond(index, false, arg, IdleBit());
                    QueueRegister(BuildCsd());
                    return;

                case 10: // SEND_CID
                    Respond(index, false, arg, IdleBit());
                    QueueRegister(BuildCid());
                    return;

                case 12: // STOP_TRANSMISSION with nothing to stop
                    Enqueue(0xFF);
                    Respond(index, false, arg, IdleBit());
                    return;

                case 13: // SEND_STATUS, R2: R1 then the second status byte (all clear here)
                    Respond(index, false, arg, IdleBit());
                    Enqueue(0x00);
                    return;

                case 16: // SET_BLOCKLEN: a High Capacity card always uses 512-byte blocks and accepts the command
                    Respond(index, false, arg, IdleBit());
                    return;

                case 17: // READ_SINGLE_BLOCK
                    Respond(index, false, arg, IdleBit());
                    QueueReadBlock(arg);
                    return;

                case 18: // READ_MULTIPLE_BLOCK
                    Respond(index, false, arg, IdleBit());
                    QueueReadBlock(arg);
                    _streamBlock = arg + 1;
                    _streamRead = true;
                    return;

                case 24: // WRITE_BLOCK
                case 25: // WRITE_MULTIPLE_BLOCK
                    if (arg >= CapacityBlocks)
                    {
                        Respond(index, false, arg, (byte)(R1ParameterError | IdleBit()));
                        return;
                    }

                    Respond(index, false, arg, IdleBit());
                    _writeAddress = arg;
                    _multiWrite = index == 25;
                    _phase = Phase.WriteWaitToken;
                    return;

                case 55: // APP_CMD
                    _appCommand = true;
                    Respond(index, false, arg, IdleBit());
                    return;

                case 58: // READ_OCR, R3
                {
                    uint ocr = OperatingConditions();
                    Respond(index, false, arg, IdleBit());
                    Enqueue((byte)(ocr >> 24));
                    Enqueue((byte)(ocr >> 16));
                    Enqueue((byte)(ocr >> 8));
                    Enqueue((byte)ocr);
                    return;
                }

                case 59: // CRC_ON_OFF
                    _crcOn = (arg & 1) != 0;
                    Respond(index, false, arg, IdleBit());
                    return;

                default:
                    Unsupported("CMD", index, arg);
                    Respond(index, false, arg, (byte)(R1IllegalCommand | IdleBit()));
                    return;
            }
        }

        private void ExecuteAppCommand(int index, uint arg)
        {
            if (index == 41)
            {
                // SD_SEND_OP_COND. A High Capacity card only finishes initialization when the host says it
                // supports high capacity (HCS, bit 30).
                bool hcs = (arg & 0x40000000) != 0;
                if (_idle && hcs)
                {
                    if (_initCallsLeft > 0)
                    {
                        _initCallsLeft--;
                    }
                    else
                    {
                        _idle = false;
                    }
                }

                Respond(index, true, arg, IdleBit());
                return;
            }

            Unsupported("ACMD", index, arg);
            Respond(index, true, arg, (byte)(R1IllegalCommand | IdleBit()));
        }

        private static bool AllowedWhileIdle(int index, bool app)
        {
            if (app)
            {
                return index == 41;
            }

            return index == 0 || index == 1 || index == 8 || index == 55 || index == 58 || index == 59;
        }

        private void GoIdle()
        {
            _idle = true;
            _initCallsLeft = InitBusyPolls;
            AbortTransfer();
        }

        /// <inheritdoc/>
        public byte PeekIndirectRegister(int channel, int registerIndex) => (byte)PeekIndirectRegister32(channel, registerIndex);

        /// <inheritdoc/>
        public ushort PeekIndirectRegister16(int channel, int registerIndex) => (ushort)PeekIndirectRegister32(channel, registerIndex);

        /// <inheritdoc/>
        public uint PeekIndirectRegister32(int channel, int registerIndex)
        {
            return channel == 0 && registerIndex == (int)SdCardRegister.OperatingConditions ? OperatingConditions() : 0;
        }

        private uint OperatingConditions()
        {
            // CCS is only valid once the power-up status bit is set (spec "OCR register").
            return _idle ? OcrVoltageWindow : OcrVoltageWindow | OcrPowerUpDone | OcrCcs;
        }

        private byte IdleBit() => _idle ? R1Idle : (byte)0;

        private void Respond(int index, bool app, uint arg, byte r1)
        {
            for (int i = 0; i < ResponseDelayBytes; i++)
            {
                Enqueue(0xFF);
            }

            Enqueue(r1);
            CommandReceived?.Invoke(index, app, arg, r1);
        }

        private void Unsupported(string kind, int index, uint arg)
        {
            string text = kind + index.ToString(System.Globalization.CultureInfo.InvariantCulture);
            _unsupported.Add(text);
            Logger.Log("[SD] " + text + " (argument $" + arg.ToString("X8", System.Globalization.CultureInfo.InvariantCulture)
                + ") is not modelled; answered as an illegal command.", Logger.LogLevel.Warning);
        }

        private void QueueReadBlock(uint block)
        {
            for (int i = 0; i < AccessDelayBytes; i++)
            {
                Enqueue(0xFF);
            }

            if (block >= CapacityBlocks || _readBlock == null)
            {
                // Data error token with the out-of-range bit (spec "Data Error Token").
                Enqueue(DataErrorOutOfRange);
                _streamRead = false;
                return;
            }

            byte[] data = _readBlock(_controllerId, _unit, (long)block * BlockSize, BlockSize);
            int n = data.Length < BlockSize ? data.Length : BlockSize;
            Array.Copy(data, 0, _block, 0, n);
            if (n < BlockSize)
            {
                Array.Clear(_block, n, BlockSize - n);
            }

            Enqueue(TokenStartBlock);
            for (int i = 0; i < BlockSize; i++)
            {
                Enqueue(_block[i]);
            }

            ushort crc = SdCrc.Crc16(_block);
            Enqueue((byte)(crc >> 8));
            Enqueue((byte)crc);
        }

        private void QueueRegister(byte[] register)
        {
            for (int i = 0; i < AccessDelayBytes; i++)
            {
                Enqueue(0xFF);
            }

            Enqueue(TokenStartBlock);
            for (int i = 0; i < register.Length; i++)
            {
                Enqueue(register[i]);
            }

            ushort crc = SdCrc.Crc16(register);
            Enqueue((byte)(crc >> 8));
            Enqueue((byte)crc);
        }

        private void FinishWriteBlock()
        {
            byte response;
            ushort sent = (ushort)((_writeBlock[BlockSize] << 8) | _writeBlock[BlockSize + 1]);
            if (_crcOn && sent != SdCrc.Crc16(_writeBlock.AsSpan(0, BlockSize)))
            {
                response = DataCrcError;
            }
            else if (_writeBlockCallback == null || IsReadOnly() || _writeAddress >= CapacityBlocks)
            {
                response = DataWriteError;
            }
            else
            {
                byte[] data = new byte[BlockSize];
                Array.Copy(_writeBlock, 0, data, 0, BlockSize);
                _writeBlockCallback(_controllerId, _unit, (long)_writeAddress * BlockSize, data);
                response = DataAccepted;
            }

            Enqueue(response);
            _busyBytes = WriteBusyBytes;
            if (_multiWrite && response == DataAccepted)
            {
                _writeAddress++;
                _phase = Phase.WriteWaitToken;
            }
            else
            {
                _multiWrite = false;
                _phase = Phase.Ready;
            }
        }

        private bool IsReadOnly()
        {
            DeviceInfo? info = _deviceInfo?.Invoke(_controllerId, _unit);
            return info != null && info.IsReadOnly;
        }

        private void Enqueue(byte value)
        {
            if (_outCount == _out.Length)
            {
                throw new InvalidOperationException("SD card output queue overflow.");
            }

            _out[(_outHead + _outCount) % _out.Length] = value;
            _outCount++;
        }

        private void AbortTransfer()
        {
            _phase = Phase.Ready;
            _frameCount = 0;
            _outHead = 0;
            _outCount = 0;
            _streamRead = false;
            _multiWrite = false;
            _writeCount = 0;
        }

        /// <summary>
        /// Builds the version 2.0 CSD (SD spec "CSD Register (CSD Version 2.0)").
        /// </summary>
        /// <returns>
        /// The 16 register bytes with the CRC7 in the last byte.
        /// </returns>
        public byte[] BuildCsd()
        {
            // Capacity = (C_SIZE + 1) * 512 KiB, so C_SIZE counts 1024-block units minus one.
            uint blocks = CapacityBlocks;
            uint cSize = blocks >= 1024 ? (blocks / 1024) - 1 : 0;
            byte[] csd = new byte[16];
            csd[0] = 0x40;               // CSD_STRUCTURE = 01b (version 2.0)
            csd[1] = 0x0E;               // TAAC, fixed 1 ms in version 2.0
            csd[2] = 0x00;               // NSAC, fixed 0
            csd[3] = 0x32;               // TRAN_SPEED 25 MHz
            csd[4] = 0x5B;               // CCC 010110110101b, high 8 bits
            csd[5] = 0x59;               // CCC low 4 bits, READ_BL_LEN = 9 (512)
            csd[6] = 0x00;               // no partial / misaligned access, no DSR
            csd[7] = (byte)((cSize >> 16) & 0x3F);
            csd[8] = (byte)(cSize >> 8);
            csd[9] = (byte)cSize;
            csd[10] = 0x7F;              // ERASE_BLK_EN = 1, SECTOR_SIZE high 6 bits (0x7F)
            csd[11] = 0x80;              // SECTOR_SIZE low bit, WP_GRP_SIZE = 0
            csd[12] = 0x0A;              // R2W_FACTOR = 010b, WRITE_BL_LEN high 2 bits (1001b)
            csd[13] = 0x40;              // WRITE_BL_LEN low 2 bits, no partial write
            csd[14] = 0x00;              // file format, copy and write-protect bits all clear
            csd[15] = (byte)((SdCrc.Crc7(csd.AsSpan(0, 15)) << 1) | 1);
            return csd;
        }

        /// <summary>
        /// Builds the CID (SD spec "CID Register").
        /// </summary>
        /// <remarks>
        /// The identity is this model's own: manufacturer 0, OEM "RC", product "RCSD1", revision 1.0, serial 1,
        /// made January 2026. No real manufacturer's identity is used.
        /// </remarks>
        /// <returns>
        /// The 16 register bytes with the CRC7 in the last byte.
        /// </returns>
        public static byte[] BuildCid()
        {
            byte[] cid = new byte[16];
            cid[0] = 0x00;                         // MID
            cid[1] = (byte)'R';                    // OID
            cid[2] = (byte)'C';
            cid[3] = (byte)'R';                    // PNM "RCSD1"
            cid[4] = (byte)'C';
            cid[5] = (byte)'S';
            cid[6] = (byte)'D';
            cid[7] = (byte)'1';
            cid[8] = 0x10;                         // PRV 1.0
            cid[9] = 0x00;                         // PSN
            cid[10] = 0x00;
            cid[11] = 0x00;
            cid[12] = 0x01;
            cid[13] = 0x01;                        // reserved 0000b, MDT year high nibble (2026 = 2000 + 26 -> 0x1A)
            cid[14] = 0xA1;                        // MDT year low nibble, month 1
            cid[15] = (byte)((SdCrc.Crc7(cid.AsSpan(0, 15)) << 1) | 1);
            return cid;
        }
    }
}
