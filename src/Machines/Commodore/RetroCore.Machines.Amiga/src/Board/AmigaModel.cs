//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.CPU.MC68K;
using RetroCore.Machines.Amiga.Keyboard;

namespace RetroCore.Machines.Amiga.Board
{
    // What one Amiga model has that another has not.
    internal sealed class AmigaModel
    {
        private const int Kilobyte = 1024;

        // The 68EC020 is a 68020 with 24 address lines.
        private const uint Lines24 = 0x00FFFFFF;

        // The original chip set around a 68000. The first word of the ROM is at 0 for as long as CIA-A says so.
        public static readonly AmigaModel A500 = new AmigaModel
        {
            Processor = CpuLevel.M68000,
            ClocksPerColorClock = 2,
            ChipRamBytes = 512 * Kilobyte,
            HasTodRollOverFault = true,
            Keyboard = AmigaKeyboardModel.A500,
        };

        // The advanced chip set around a 68EC020, with Gayle as board chip.
        public static readonly AmigaModel A1200 = new AmigaModel
        {
            Processor = CpuLevel.M68020,
            AddressMask = Lines24,
            ClocksPerColorClock = 4,
            ChipRamBytes = 2048 * Kilobyte,
            Chips = AmigaChipGeneration.Advanced,
            Has32DataLines = true,
            BoardChip = AmigaBoardChip.Gayle,
            InsideDriveHasIdentity = true,
            Keyboard = AmigaKeyboardModel.A1200,
        };

        // The enhanced chip set around a 68030 with a crystal of its own and all 32 address lines, and a SCSI port.
        // ASSUMPTION: chip memory has 32 data lines for the processor and its timing is that of the Amiga 4000.
        public static readonly AmigaModel A3000 = new AmigaModel
        {
            Processor = CpuLevel.M68030,
            ProcessorHz = FatGaryClock.ProcessorHz,
            ClocksPerColorClock = 4,
            ChipRamBytes = 2048 * Kilobyte,
            Chips = AmigaChipGeneration.Enhanced,
            Has32DataLines = true,
            HasScsiPort = true,
            HasMmuAndFloatingPoint = true,
            CountsMainsPeriods = true,
            BoardChip = AmigaBoardChip.FatGary,
            InsideDriveHasIdentity = true,
            Keyboard = AmigaKeyboardModel.A3000,
        };

        // The advanced chip set around a 68030 with a crystal of its own and all 32 address lines.
        public static readonly AmigaModel A4000 = new AmigaModel
        {
            Processor = CpuLevel.M68030,
            ProcessorHz = FatGaryClock.ProcessorHz,
            ClocksPerColorClock = 4,
            ChipRamBytes = 2048 * Kilobyte,
            Chips = AmigaChipGeneration.Advanced,
            Has32DataLines = true,
            BoardChip = AmigaBoardChip.FatGary,
            InsideDriveHasIdentity = true,
            Keyboard = AmigaKeyboardModel.A4000,
        };

        public CpuLevel Processor { get; private init; }

        // 0 when the processor runs on the clock of the board.
        public int ProcessorHz { get; private init; }

        // 0 for the address lines that the processor always has.
        public uint AddressMask { get; private init; }

        // Clocks of the board in a colour clock, which are the processor's too when it has no crystal of its own. A colour clock is the crystal of 28.37516 MHz divided by 8.
        public int ClocksPerColorClock { get; private init; }

        public int ChipRamBytes { get; private init; }

        // True when the drive in the case answers the question which kind it is, as the outside drives do. Kickstart
        // 3.0 and 3.1 for the A1200 ask (not in the Commodore documents).
        public bool InsideDriveHasIdentity { get; private init; }

        // The older 8520s have a fault in the event counter when its low digits roll over; those of the A1200
        // have not (not in the Commodore documents).
        public bool HasTodRollOverFault { get; private init; }

        public required AmigaKeyboardModel Keyboard { get; init; }

        public AmigaChipGeneration Chips { get; private init; }

        // The processor reaches chip memory and ROM over 32 data lines.
        public bool Has32DataLines { get; private init; }

        // The SDMAC and its SCSI chip in place of an IDE port.
        public bool HasScsiPort { get; private init; }

        // A 68030 with its MMU and a floating point chip are on the board, not a choice.
        public bool HasMmuAndFloatingPoint { get; private init; }

        // CIA-A counts periods of the mains, not pictures.
        public bool CountsMainsPeriods { get; private init; }

        public AmigaBoardChip BoardChip { get; private init; }
    }
}
