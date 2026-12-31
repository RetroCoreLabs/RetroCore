//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Chips;
using RetroCore.CPU.MC68K;

namespace RetroCore.Machines.Amiga.Expansion
{
    // The two registers that the ROM of the Blizzard 1230 IV writes to. The 1230 III has the one for Kickstart in memory too. Both writes are done with MOVES and the function
    // code of a supervisor program, so that no ordinary write can do them by accident.
    [Chip(0,
        Name = "Blizzard 1230",
        Description = "The two write registers of the processor card",
        Manufacturer = "phase5",
        PartNumber = "Blizzard 1230")]
    [ChipRegisterMap(typeof(Blizzard1230Register), ByteOrder = RegisterByteOrder.BigEndian)]
    internal sealed class Blizzard1230Registers : IWordBusDevice
    {
        private const uint CardOff = 0x80F00000;
        private const ushort CardOffValue = 0xCAFE;
        private const uint KickstartInMemory = 0x80FFFF00;
        private const byte KickstartInMemoryValue = 0x42;
        private const int SupervisorProgram = 6;

        private readonly MC68KCpu _cpu;

        public Blizzard1230Registers(MC68KCpu cpu) => _cpu = cpu;

        public delegate void RegisterWritten();

        public event RegisterWritten? OnCardOff;

        public event RegisterWritten? OnKickstartInMemory;

        public string Name => "Blizzard 1230 registers";

        public string ChipType => nameof(Blizzard1230Registers);

        // False while the card is not in the slot.
        public bool IsEnabled { get; set; }

        public uint StartAddress => CardOff;

        public uint EndAddress => KickstartInMemory;

        public uint Size => EndAddress - StartAddress + 1;

        public ushort MemoryType { get; set; }

        // The bus asks this once and IsEnabled at every access, so the card in or out is not part of the answer.
        public bool IsMappedAddress(uint address) => address - CardOff < 2 || address == KickstartInMemory;

        public void Reset()
        {
        }

        // What a read gives is not known; the ROM never reads them.
        public ushort Read16(uint address, bool bigEndian) => 0xFFFF;

        public byte ReadByte(uint address) => 0xFF;

        public byte PeekByte(uint address) => 0xFF;

        public void Write16(uint address, ushort value, bool bigEndian)
        {
            if (address == CardOff && value == CardOffValue && _cpu.State.FunctionCode == SupervisorProgram) OnCardOff?.Invoke();
        }

        public void WriteByte(uint address, byte value)
        {
            if (address == KickstartInMemory && value == KickstartInMemoryValue && _cpu.State.FunctionCode == SupervisorProgram) OnKickstartInMemory?.Invoke();
        }
    }
}
