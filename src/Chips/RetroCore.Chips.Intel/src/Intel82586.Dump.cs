//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// References:
//   DS = Intel 82586 IEEE 802.3 Ethernet LAN Coprocessor, data sheet, order number 231246-007
//   RM = Intel 82586 Reference Manual, Advance Information, order number 210891-002
//

using System.Buffers.Binary;
using R = RetroCore.Chips.Intel.Intel82586Regs;

namespace RetroCore.Chips.Intel
{
    // The DUMP command: the inner registers in 170 bytes (DS pages 1-21 to 1-24, figure 19).
    public sealed partial class Intel82586
    {
        private const int DumpLength = 170;

        private uint _transmitCrc;
        private uint _receiveCrc;
        private ushort _receiveStatus;
        private ushort _lastTransmitStatus;
        private ushort _tdrResult;
        private ushort _currentCommandBlock;
        private ushort _transmitDescriptor;
        private ushort _transmitCount;
        private ushort _transmitNext;
        private uint _transmitBuffer;
        private ushort _usedBufferDescriptor;
        private ushort _usedBufferSize;
        private ushort _usedBufferCount;

        private void ResetDumpRegisters()
        {
            // All ones after a reset (DS pages 1-22 and 1-23).
            _transmitCrc = ShortCrc ? ushort.MaxValue : uint.MaxValue;
            _receiveCrc = _transmitCrc;
            _receiveStatus = ushort.MaxValue;
            _lastTransmitStatus = 0;
            _tdrResult = 0;
            _currentCommandBlock = 0;
            _nextCommandBlock = 0;
            _transmitDescriptor = 0;
            _transmitCount = 0;
            _transmitNext = 0;
            _transmitBuffer = 0;
            _usedBufferDescriptor = 0;
            _usedBufferSize = 0;
            _usedBufferCount = 0;
            _currentFrameDescriptor = 0;
            _nextBufferDescriptor = 0;
            _buffersUsedUp = false;
        }

        // Bits the figure marks with a cross may be 0 or 1 in the chip, and the temporary registers at 1CH to
        // 21H and 54H have no meaning: all of these are 0 here.
        private void Dump(ushort command, uint block)
        {
            ushort bufferOffset = ReadWord(block + R.CB_PARAMETERS);
            Span<byte> area = stackalloc byte[DumpLength];
            area.Clear();
            DumpSetup(area);
            DumpFrameRegisters(area);
            DumpReceiveLists(area);
            DumpCommandList(area, command, block, bufferOffset);
            WriteBytes(Address(bufferOffset), area);
        }

        // 00H to 11H and the copies of it further on. The ones are the figure's.
        private void DumpSetup(Span<byte> area)
        {
            ReadOnlySpan<byte> c = _configuration;
            byte fifo = (byte)(c[ConfigFifo] & 0x0F);
            area[0x01] = fifo;
            area[0x02] = (byte)((c[ConfigReady] & 0xC0) | 0x3F);
            area[0x03] = c[ConfigFormat];
            area[0x04] = (byte)(c[ConfigPriority] | 0x08);
            area[0x05] = c[ConfigSpacing];
            area[0x06] = c[ConfigSlotLow];
            area[0x07] = (byte)(c[ConfigSlotHigh] | 0x08);
            area[0x08] = c[ConfigFilter];
            area[0x09] = c[ConfigCarrier];
            area[0x0A] = c[ConfigMinFrameLength];
            area[0x0B] = 0xFF;
            _individualAddress.CopyTo(area[0x0C..]);
            BinaryPrimitives.WriteUInt64LittleEndian(area[0x24..], _multicastFilter);
            area[0x3E] = (byte)AddressLength;
            area[0x77] = fifo;
            Put(area, 0xA4, 0xC000 | ((c[ConfigReady] & ConfigSynchronousReady) != 0 ? 1 : 0));
        }

        // 12H to 23H and 2CH to 2FH: the last frame sent, the last frame that came in and the last cable test.
        private void DumpFrameRegisters(Span<byte> area)
        {
            Put(area, 0x12, _lastTransmitStatus & 0x27EF);
            BinaryPrimitives.WriteUInt32LittleEndian(area[0x14..], _transmitCrc);
            BinaryPrimitives.WriteUInt32LittleEndian(area[0x18..], _receiveCrc);
            // RCV OK is bit 13; the error bits stand as in a frame descriptor. No frame yet: no bit.
            int received = _receiveStatus == ushort.MaxValue ? 0 : _receiveStatus == 0 ? R.FD_OK : _receiveStatus;
            Put(area, 0x22, 0x903F | received);
            Put(area, 0x2C, _tdrResult & 0xF000);
            Put(area, 0x2E, 0xFC00);
        }

        // 40H to 53H, 7EH, 83H and 94H to 9BH: N is the last buffer and the last frame descriptor used.
        private void DumpReceiveLists(Span<byte> area)
        {
            uint nextBuffer = 0;
            int nextSize = 0;
            if (_receiveUnit != R.RUS_IDLE && _nextBufferDescriptor != R.OFFSET_NONE)
            {
                uint descriptor = Address(_nextBufferDescriptor);
                nextSize = ReadWord(descriptor + R.RBD_EL_SIZE);
                nextBuffer = ReadAddress(descriptor + R.RBD_BUFFER_ADDRESS);
                Put(area, 0x48, ReadWord(descriptor + R.RBD_NEXT_BD_OFFSET));
            }

            Put(area, 0x40, nextSize & (R.RBD_EL | R.RBD_SIZE_MASK));
            Put(area, 0x42, (int)(nextBuffer >> 16));
            Put(area, 0x44, (int)nextBuffer);
            Put(area, 0x46, _usedBufferSize & (R.RBD_EL | R.RBD_SIZE_MASK));
            Put(area, 0x4A, _nextBufferDescriptor);
            Put(area, 0x4C, _usedBufferDescriptor);
            Put(area, 0x4E, (_usedBufferSize & R.RBD_SIZE_MASK) - _usedBufferCount);

            uint frame = Address(_currentFrameDescriptor);
            int frameCommand = 0;
            if (_receiveUnit == R.RUS_READY || _receiveUnit == R.RUS_SUSPENDED)
            {
                frameCommand = ReadWord(frame + R.FD_COMMAND);
                Put(area, 0x50, ReadWord(frame + R.FD_LINK_OFFSET));
            }

            Put(area, 0x52, _currentFrameDescriptor);
            Put(area, 0x7E, (SaveBadFrames ? 0x0400 : 0) | ((frameCommand & R.FD_EL) != 0 ? 0x0200 : 0)
                | (FieldsInBuffers ? 0x0100 : 0));

            // The next DMA of the receiver goes to the fields of the descriptor or to the buffer (DS page 1-24).
            uint target = FieldsInBuffers ? nextBuffer : frame + FrameFieldsOffset;
            Put(area, 0x94, FieldsInBuffers ? nextSize & R.RBD_SIZE_MASK : (2 * AddressLength) + 2);
            Put(area, 0x98, (int)(target >> 16) & 0xFF);
            Put(area, 0x9A, (int)target);

            int states = _receiveUnit switch
            {
                R.RUS_READY => 0x0040,
                R.RUS_NO_RESOURCES => 0x0020,
                R.RUS_SUSPENDED => 0x0010,
                _ => 0x0080,
            };
            Put(area, 0x80, (frameCommand & R.FD_S) != 0 ? 0x1000 : 0);
            Put(area, 0x82, _events | 0x0200 | states);
        }

        // 56H to 69H, 80H and 90H to 97H: the transmit buffers and the command list.
        private void DumpCommandList(Span<byte> area, ushort command, uint block, ushort bufferOffset)
        {
            Put(area, 0x56, _transmitCount & (R.TBD_EOF | R.TBD_ACT_COUNT_MASK));
            Put(area, 0x58, bufferOffset);
            Put(area, 0x5A, (int)_transmitBuffer);
            Put(area, 0x5C, _transmitDescriptor);
            Put(area, 0x5E, _transmitNext);
            Put(area, 0x60, command);
            Put(area, 0x62, ReadWord(block + R.CB_LINK_OFFSET));
            Put(area, 0x64, _currentCommandBlock);
            Put(area, 0x68, _scbOffset);
            // END OF CBL.
            if ((command & R.CB_EL) != 0) area[0x80] |= 0x20;

            // The byte after the DUMP command block, which is four words long (DS figure 18).
            uint after = (block + 8) & AddressMask;
            Put(area, 0x90, (int)(after >> 16));
            Put(area, 0x92, (int)after);
            Put(area, 0x96, (int)(_base + bufferOffset + 0x96));
        }

        private static void Put(Span<byte> area, int offset, int value) =>
            BinaryPrimitives.WriteUInt16LittleEndian(area[offset..], (ushort)value);
    }
}
