//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using RetroCore.Abstractions.Bus;
using RetroCore.Abstractions.Chips;
using RetroCore.Abstractions.Diagnostics;
using RetroCore.Abstractions.Memory;

namespace RetroCore.SystemBus.Tests
{
    // One side writes its events here; both sides must write the same.
    internal sealed class RuleNotes : IMemoryStreamer
    {
        public readonly List<string> Lines = new List<string>();

        public bool IsEnabled => true;

        public void RecordMemoryAccess(uint address, uint value, MemoryAccessType accessType) => Lines.Add($"streamer {address:X} {value:X} {accessType}");

        public void RecordMemoryAccess(uint address, uint value, MemoryAccessType accessType, int space) => Lines.Add($"streamer {address:X} {value:X} {accessType} {space}");

        public void OnAccessed(uint address, int space, byte value, bool isWrite, string deviceName, MemoryAccessType accessType) =>
            Lines.Add($"accessed {address:X} {space} {value:X} {isWrite} {deviceName} {accessType}");

        public void OnMapper(uint address, byte value, bool isWrite) => Lines.Add($"mapper {address:X} {value:X} {isWrite}");

        public void OnUnmappedSized(uint address, int space, int widthBytes, bool isRead)
        {
            Lines.Add($"unmapped {address:X} {widthBytes} {isRead}");
            if ((address & 0x700) == 0x700) throw new NobodyAnswersException();
        }

        public void OnWrongWidth(uint address, int space, int widthBytes, bool isRead) => Lines.Add($"wrong width {address:X} {widthBytes} {isRead}");

        // A decoder in front of the devices that refuses some accesses.
        public bool Admits(uint address, int space, int widthBytes, bool isRead)
        {
            Lines.Add($"asked {address:X} {widthBytes} {isRead}");
            return (address & 0x30) != 0x30 || widthBytes == 2;
        }

        public void OnUnmapped(uint address, int space, bool isRead)
        {
            Lines.Add($"unmapped {address:X} {isRead}");
            // A bus error: it leaves the access in the middle.
            if ((address & 0x700) == 0x700) throw new NobodyAnswersException();
        }
    }

    internal sealed class NobodyAnswersException : Exception
    {
    }

    internal enum RuleShape
    {
        Whole,
        OddAddresses,
        LowNibble,
    }

    // A chip whose value depends on how often it was read, so an access too many or too few is seen.
    internal class RuleChip : IMemoryDevice
    {
        private readonly RuleNotes _notes;
        private readonly RuleShape _shape;
        private byte _count;

        public RuleChip(RuleNotes notes, string name, uint start, uint end, RuleShape shape)
        {
            _notes = notes;
            _shape = shape;
            Name = name;
            StartAddress = start;
            EndAddress = end;
        }

        public string Name { get; }

        public string ChipType => "test";

        public bool IsEnabled { get; set; } = true;

        public uint StartAddress { get; private set; }

        public uint EndAddress { get; private set; }

        public uint Size => EndAddress - StartAddress + 1;

        public ushort MemoryType { get; set; }

        public void Reset()
        {
        }

        public virtual void MoveTo(uint start)
        {
            EndAddress = start + (EndAddress - StartAddress);
            StartAddress = start;
        }

        public bool IsMappedAddress(uint address) => _shape switch
        {
            RuleShape.OddAddresses => (address & 1) != 0 && address >= StartAddress && address <= EndAddress,
            RuleShape.LowNibble => (address & 0xF) == (StartAddress >> 8 & 0xF),
            _ => address >= StartAddress && address <= EndAddress,
        };

        public byte ReadByte(uint address)
        {
            _notes.Lines.Add($"{Name} R8 {address:X}");
            return (byte)(address * 7 + _count++);
        }

        public byte PeekByte(uint address) => (byte)(address * 7 + _count);

        public void WriteByte(uint address, byte value)
        {
            _notes.Lines.Add($"{Name} W8 {address:X} {value:X}");
            _count += value;
        }

        // The width the register at an address refuses, by the declarations of PickyRuleChip.
        public bool Refuses(uint address, int width) => this is PickyRuleChip && (address - StartAddress) switch
        {
            < 8 => width != 1,
            < 16 => width == 1,
            _ => false,
        };

        protected void Note(string what) => _notes.Lines.Add($"{Name} {what}");

        protected ushort NextWord(uint address) => (ushort)(address * 5 + _count++);
    }

    // Tells the bus when it gets another address.
    internal class TellingRuleChip : RuleChip, IMovableDevice
    {
        public TellingRuleChip(RuleNotes notes, string name, uint start, uint end, RuleShape shape)
            : base(notes, name, start, end, shape)
        {
        }

        public event AddressesChangedHandler? AddressesChanged;

        public override void MoveTo(uint start)
        {
            base.MoveTo(start);
            AddressesChanged?.Invoke();
        }
    }

    internal sealed class WordRuleChip : RuleChip, IWordBusDevice
    {
        public WordRuleChip(RuleNotes notes, string name, uint start, uint end, RuleShape shape)
            : base(notes, name, start, end, shape)
        {
        }

        public ushort Read16(uint address, bool bigEndian)
        {
            Note($"R16 {address:X}");
            return NextWord(address);
        }

        public void Write16(uint address, ushort value, bool bigEndian) => Note($"W16 {address:X} {value:X}");
    }

    internal sealed class LongRuleChip : RuleChip, IWordBusDevice
    {
        public LongRuleChip(RuleNotes notes, string name, uint start, uint end, RuleShape shape)
            : base(notes, name, start, end, shape)
        {
        }

        public bool TakesLongs => true;

        public ushort Read16(uint address, bool bigEndian)
        {
            Note($"R16 {address:X}");
            return NextWord(address);
        }

        public void Write16(uint address, ushort value, bool bigEndian) => Note($"W16 {address:X} {value:X}");

        public uint Read32(uint address, bool bigEndian)
        {
            Note($"R32 {address:X}");
            return (uint)NextWord(address) << 16 | NextWord(address + 2);
        }

        public void Write32(uint address, uint value, bool bigEndian) => Note($"W32 {address:X} {value:X}");
    }

    // Takes only some widths at two of its registers, and hears of the refusals.
    [ChipRegisterMap(typeof(Registers))]
    internal sealed class PickyRuleChip : RuleChip, IWrongWidthAccessDevice
    {
        public PickyRuleChip(RuleNotes notes, string name, uint start, uint end, RuleShape shape)
            : base(notes, name, start, end, shape)
        {
        }

        public enum Registers
        {
            [ChipRegisterAccessWidth(8, AccessWidths.Bits8)]
            OnlyBytes = 0,

            [ChipRegisterAccessWidth(8, AccessWidths.Bits16 | AccessWidths.Bits32)]
            NoBytes = 8,
        }

        public void OnWrongWidthAccess(uint address, int widthBytes, bool isWrite) => Note($"refuses {address:X} {widthBytes} {isWrite}");
    }
}
