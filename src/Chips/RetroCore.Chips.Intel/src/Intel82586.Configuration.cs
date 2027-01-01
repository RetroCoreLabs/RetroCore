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

using R = RetroCore.Chips.Intel.Intel82586Regs;

namespace RetroCore.Chips.Intel
{
    // The values of CONFIGURE, IA-SETUP and MC-SETUP.
    public sealed partial class Intel82586
    {
        private const int MaxAddressLength = 6;

        // MC-CNT (DS page 1-18).
        private const ushort MulticastCountMask = 0x3FFF;

        // The destination address in a frame descriptor (DS figure 22).
        private const uint FrameFieldsOffset = 8;

        // Places in the twelve bytes of CONFIGURE, counted from its byte count (RM 4.3, DS figure 13).
        private const int ConfigBytes = 12;
        private const int ConfigLeastBytes = 4;
        private const int ConfigFifo = 1;
        private const int ConfigReady = 2;
        private const int ConfigFormat = 3;
        private const int ConfigPriority = 4;
        private const int ConfigSpacing = 5;
        private const int ConfigSlotLow = 6;
        private const int ConfigSlotHigh = 7;
        private const int ConfigFilter = 8;
        private const int ConfigCarrier = 9;
        private const int ConfigMinFrameLength = 10;

        // ConfigReady
        private const byte ConfigSynchronousReady = 0x40;
        private const byte ConfigSaveBadFrames = 0x80;

        // ConfigFormat
        private const byte ConfigAddressLengthMask = 0x07;
        private const byte ConfigFieldsInBuffers = 0x08;
        private const byte ConfigInternalLoopback = 0x40;
        private const byte ConfigExternalLoopback = 0x80;

        // ConfigFilter
        private const byte ConfigPromiscuous = 0x01;
        private const byte ConfigBroadcastDisable = 0x02;
        private const byte ConfigNoCrcInsertion = 0x10;
        private const byte ConfigCrc16 = 0x20;

        // DS table 2: FIFO threshold 8; preamble 8 bytes, addresses 6 bytes; interframe spacing 96; slot time 512
        // and 15 retries; shortest frame 64; the rest 0.
        private static ReadOnlySpan<byte> DefaultConfiguration => [0, 8, 0, 0x26, 0, 96, 0x00, 0xF2, 0, 0, 64, 0];

        private readonly byte[] _configuration = new byte[ConfigBytes];
        private readonly byte[] _individualAddress = new byte[MaxAddressLength];
        private ulong _multicastFilter;

        // 7 is read as 0 (DS page 1-16).
        private int AddressLength
        {
            get
            {
                int length = _configuration[ConfigFormat] & ConfigAddressLengthMask;
                return length > MaxAddressLength ? 0 : length;
            }
        }

        // AL-LOC: the addresses and the length field are in the data buffers.
        private bool FieldsInBuffers => (_configuration[ConfigFormat] & ConfigFieldsInBuffers) != 0;

        private bool SaveBadFrames => (_configuration[ConfigReady] & ConfigSaveBadFrames) != 0;

        private bool NoCrcInsertion => (_configuration[ConfigFilter] & ConfigNoCrcInsertion) != 0;

        private bool ShortCrc => (_configuration[ConfigFilter] & ConfigCrc16) != 0;

        private int CheckSequenceLength => ShortCrc ? 2 : 4;

        // Until IA-SETUP the chip takes the broadcast address as its own (RM 4.2); no multicast address is let
        // through (DS page 1-18).
        private void ResetConfiguration()
        {
            DefaultConfiguration.CopyTo(_configuration);
            _individualAddress.AsSpan().Fill(0xFF);
            _multicastFilter = 0;
        }

        // BYTE CNT counts itself, under 4 is 4 and over 12 is 12, and on a 16-bit bus an odd last byte is left
        // out; what it leaves out keeps its value (RM 4.3).
        private void Configure(uint parameters)
        {
            int count = Math.Clamp(ReadWord(parameters) & 0x0F, ConfigLeastBytes, ConfigBytes);
            if (!_byteBus) count &= ~1;
            ReadBytes(parameters, _configuration.AsSpan(0, count));
        }

        // Bits 2 to 7 of the CRC register (DS page 1-18).
        private static int HashBit(uint crc) => (int)(crc >> 2) & 0x3F;
    }
}
