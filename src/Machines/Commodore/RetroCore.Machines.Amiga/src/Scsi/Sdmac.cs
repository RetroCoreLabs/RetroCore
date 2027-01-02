//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Chips;

namespace RetroCore.Machines.Amiga.Scsi
{
    /// <summary>
    /// The SCSI port of the Amiga 3000: Commodore's SDMAC and a WD33C93, on the board.
    /// </summary>
    /// <remarks>
    /// Registers: "DMAC and SDMAC: registers" of the Amiga hardware pages about the WD33C93, from the A3000+ System Specification
    /// and the published drivers. This is the older chip, SDMAC -02. The transfer count WTC is kept but stops nothing: the bit
    /// that would ask for that, TCEN, is not built.
    /// </remarks>
    [Chip(0,
        Name = "SDMAC",
        Description = "SCSI port of the Amiga 3000 with DMA to all memory",
        Manufacturer = "Commodore",
        PartNumber = "390537",
        Year = 1990)]
    [ChipRegisterMap(typeof(SdmacRegister), RegisterWidthBytes = 2, ByteOrder = RegisterByteOrder.BigEndian)]
    internal sealed class Sdmac : ScsiDataMover, IWordBusDevice
    {
        // ASSUMPTION: the crystal of 28.37516 MHz divided by 2. Real boards are measured at about 14.2 MHz.
        public const int ScsiClockHz = 14_187_580;

        private const uint First = 0xDD0000;
        private const uint Last = 0xDD3FFF;

        // The registers repeat every 128 bytes.
        private const uint RegisterBytes = 0x80;

        private const uint CountHighOffset = 0x04;
        private const uint CountLowOffset = 0x06;
        private const uint ControlOffset = 0x0A;
        private const uint AddressHighOffset = 0x0C;
        private const uint AddressLowOffset = 0x0E;
        private const uint StartOffset = 0x12;
        private const uint FlushOffset = 0x16;
        private const uint ClearOffset = 0x1A;
        private const uint IstrOffset = 0x1E;
        private const uint StopOffset = 0x3E;
        private const uint ScsiAddressOffset = 0x40;
        private const uint ScsiDataOffset = 0x42;
        private const uint ScsiDataAgainOffset = 0x46;
        private const uint ScsiAddressAgainOffset = 0x48;

        // All 32 address lines.
        private const uint MemoryLines = 0xFFFFFFFE;

        private uint _count;

        public Sdmac() : base(ScsiClockHz, MemoryLines, controlShift: 0)
        {
            Name = "SDMAC";
        }

        public override string ChipType => "SDMAC";

        public uint StartAddress => First;

        public uint EndAddress => Last;

        public uint Size => Last - First + 1;

        public ushort MemoryType { get; set; }

        // The chip tells of an interrupt also while INTEN keeps it from the processor, and its buffer is empty while nothing
        // moves (not in the Commodore documents).
        protected override int StatusWord =>
            base.StatusWord | ((Status & ScsiInterrupt) != 0 ? InterruptPending : 0) | (IsMoving ? 0 : BufferEmpty);

        public bool IsMappedAddress(uint address) => address >= First && address <= Last;

        public override void Reset()
        {
            _count = 0;
            base.Reset();
        }

        public ushort Read16(uint address, bool bigEndian)
        {
            Wake();
            uint offset = Register(address);
            switch (offset)
            {
                case ScsiAddressOffset:
                case ScsiAddressAgainOffset:
                    return Scsi.Read(false);
                case ScsiDataOffset:
                case ScsiDataAgainOffset:
                    return Scsi.Read(true);
            }
            ushort value = Peek16(offset);
            // FLUSH acts on a write only.
            if (offset != FlushOffset) Strobe(offset);
            return value;
        }

        // The two ports of the SCSI chip are on the low half of the bus; a byte read of the high half must not reach it.
        public byte ReadByte(uint address)
        {
            bool high = (address & 1) == 0;
            if (high && IsScsiPort(Register(address))) return 0;
            ushort word = Read16(address & ~1u, true);
            return (byte)(high ? word >> 8 : word);
        }

        public override byte PeekByte(uint address)
        {
            ushort word = Peek16(Register(address));
            return (byte)((address & 1) == 0 ? word >> 8 : word);
        }

        public void Write16(uint address, ushort value, bool bigEndian)
        {
            Wake();
            uint offset = Register(address);
            switch (offset)
            {
                case CountHighOffset:
                    _count = (_count & 0xFFFF) | (uint)value << 16;
                    break;
                case CountLowOffset:
                    _count = (_count & 0xFFFF0000) | value;
                    break;
                case ControlOffset:
                    WriteControl(value);
                    break;
                case AddressHighOffset:
                    Address = (Address & 0xFFFF) | (uint)value << 16;
                    break;
                // The older chip has no address lines below 4 (not in the Commodore documents).
                case AddressLowOffset:
                    Address = (Address & 0xFFFF0000) | (value & 0xFFFCu);
                    break;
                case ScsiAddressOffset:
                case ScsiAddressAgainOffset:
                    Scsi.Write(false, (byte)value);
                    break;
                case ScsiDataOffset:
                case ScsiDataAgainOffset:
                    Scsi.Write(true, (byte)value);
                    break;
                default:
                    Strobe(offset);
                    break;
            }
        }

        // A byte goes to the registers that are used in bytes: the SCSI ports, the strobes and the low half of the control
        // register, which holds all its bits.
        public void WriteByte(uint address, byte value)
        {
            uint offset = Register(address);
            bool low = (address & 1) != 0;
            if (IsStrobe(offset) || (low && (IsScsiPort(offset) || offset == ControlOffset))) Write16(address & ~1u, value, true);
        }

        // FLUSH ends the transfer (not in the Commodore documents).
        protected override void Flush()
        {
            if (!IsMoving) return;
            base.Flush();
            HoldMoving();
        }

        private static uint Register(uint address) => address & (RegisterBytes - 2);

        private static bool IsScsiPort(uint offset) =>
            offset is ScsiAddressOffset or ScsiDataOffset or ScsiAddressAgainOffset or ScsiDataAgainOffset;

        private static bool IsStrobe(uint offset) => offset is StartOffset or FlushOffset or ClearOffset or StopOffset;

        private ushort Peek16(uint offset)
        {
            switch (offset)
            {
                case CountHighOffset: return (ushort)(_count >> 16);
                case CountLowOffset: return (ushort)_count;
                case ControlOffset: return (ushort)Control;
                case AddressHighOffset: return (ushort)(Address >> 16);
                case AddressLowOffset: return (ushort)Address;
                case IstrOffset: return (ushort)StatusWord;
                case ScsiAddressOffset:
                case ScsiAddressAgainOffset:
                    return Scsi.Peek(false);
                case ScsiDataOffset:
                case ScsiDataAgainOffset:
                    return Scsi.Peek(true);
                default: return 0;
            }
        }

        private void Strobe(uint offset)
        {
            switch (offset)
            {
                case StartOffset:
                    StartMoving();
                    break;
                case FlushOffset:
                    Flush();
                    break;
                case ClearOffset:
                    ClearInterrupts();
                    break;
                case StopOffset:
                    StopMoving();
                    break;
            }
        }
    }
}
