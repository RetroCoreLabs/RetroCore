//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Buffers.Binary;
using RetroCore.Abstractions.Chips;
using RetroCore.Abstractions.Scheduling;
using RetroCore.Chips.Amd;
using RetroCore.Machines.Base.Expansion;

namespace RetroCore.Machines.Amiga.Expansion
{
    // Commodore's A2065 Ethernet card: an Am7990 and 32 KB of memory that the chip and the processor share
    // (amiga-internals, expansion/cards/a2065.md).
    internal sealed class A2065Card : IAutoconfigCard
    {
        public const int MemoryBytes = 0x8000;

        private const byte Product = 0x70;
        private const uint Ports = 0x4000;
        private const uint PortBytes = 4;
        private const uint Memory = 0x8000;

        // Commodore's part of the Ethernet address. Byte 2 is also the first byte of the serial number that
        // the card shows; the drivers take bytes 3 to 5 from there.
        private const uint CommodoreSerial = 0x10000000;

        private readonly byte[] _memory = new byte[MemoryBytes];
        private bool _isAsserted;

        public A2065Card()
        {
            // The 68000's high byte is at the even address.
            Chip = new Am7990Lance(0, PortBytes, "A2065") { SwapByteLanes = true, DmaIn = ReadForChip, DmaOut = WriteForChip };
            Chip.OnLANCEIRQ += LineChanged;
            Identity = Array.Empty<byte>();
            SetAddress(0);
        }

        // The INT2 line; true is asserted.
        public event ExpansionInterruptRaiser? OnInterruptChanged;

        public Am7990Lance Chip { get; }

        public double ClockHz => ((IChip)Chip).GetChipMetadata()!.Frequency;

        public byte[] Identity { get; private set; }

        public bool HasRegisters => true;

        // The last three bytes of the card's Ethernet address, 00:80:10:nn:nn:nn.
        public void SetAddress(uint lastBytes)
        {
            byte type = (byte)(AutoconfigIdentity.ZorroII | AutoconfigIdentity.SizeCode(0x10000));
            Identity = AutoconfigIdentity.Build(type, Product, AutoconfigIdentity.Commodore, 0, CommodoreSerial | (lastBytes & 0xFFFFFF));
        }

        public void PowerOn() => Array.Clear(_memory);

        public void Place(uint address)
        {
        }

        public void Unplace() => Chip.Reset();

        public ushort Read16(uint offset)
        {
            if (offset >= Memory) return BinaryPrimitives.ReadUInt16BigEndian(_memory.AsSpan((int)(offset - Memory)));
            return (ushort)(ReadByte(offset) << 8 | ReadByte(offset + 1));
        }

        public byte ReadByte(uint offset)
        {
            if (offset >= Memory) return _memory[offset - Memory];
            if (IsPort(offset)) return Chip.ReadByte(offset - Ports);
            // The identity stays readable: Commodore's own Unix driver takes the serial number from here.
            return offset < (uint)Identity.Length ? Identity[offset] : (byte)0xFF;
        }

        public byte PeekByte(uint offset) => IsPort(offset) ? Chip.PeekByte(offset - Ports) : ReadByte(offset);

        public void Write16(uint offset, ushort value)
        {
            WriteByte(offset, (byte)(value >> 8));
            WriteByte(offset + 1, (byte)value);
        }

        public void WriteByte(uint offset, byte value)
        {
            if (offset >= Memory) _memory[offset - Memory] = value;
            else if (IsPort(offset)) Chip.WriteByte(offset - Ports, value);
        }

        private static bool IsPort(uint offset) => offset - Ports < PortBytes;

        // Only the low 15 address lines of the chip reach the memory.
        private ushort ReadForChip(uint address) => BinaryPrimitives.ReadUInt16BigEndian(_memory.AsSpan((int)(address & (MemoryBytes - 2))));

        private void WriteForChip(uint address, ushort value) =>
            BinaryPrimitives.WriteUInt16BigEndian(_memory.AsSpan((int)(address & (MemoryBytes - 2))), value);

        private void LineChanged()
        {
            if (Chip.IsInterruptActive == _isAsserted) return;
            _isAsserted = !_isAsserted;
            OnInterruptChanged?.Invoke(_isAsserted);
        }
    }
}
