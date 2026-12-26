//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.CPU.IBM3705
{
    /// <summary>
    /// Bits of the interrupt request, mask and check registers, as the Input and Output
    /// instructions show them (GC30-3004-6 pages B-39 to B-47). Byte 0 bit 0 is X'8000'.
    /// </summary>
    public static class Ibm3705Requests
    {
        /// <summary>Input X'7E' 1.0: address compare, level 1.</summary>
        public const ushort AddressCompareL1 = 0x0080;

        /// <summary>Input X'7E' 1.1: address exception, level 1.</summary>
        public const ushort AddressExceptionL1 = 0x0040;

        /// <summary>Input X'7E' 1.2: In/Out check, level 1.</summary>
        public const ushort InOutCheckL1 = 0x0020;

        /// <summary>Input X'7E' 1.3: protection check, level 1.</summary>
        public const ushort ProtectionCheckL1 = 0x0010;

        /// <summary>Input X'7E' 1.4: invalid operation code, level 1.</summary>
        public const ushort InvalidOpL1 = 0x0008;

        /// <summary>Input X'7E' 1.6: initial program load, level 1.</summary>
        public const ushort IplL1 = 0x0002;

        /// <summary>The four program checks of Input X'7E' (reset together by Output X'77' 1.5).</summary>
        public const ushort ProgramChecksL1 = AddressExceptionL1 | InOutCheckL1 | ProtectionCheckL1 | InvalidOpL1;

        /// <summary>Input X'7F' 0.0: diagnostic, level 2.</summary>
        public const ushort DiagnosticL2 = 0x8000;

        /// <summary>Input X'7F' 0.6: the INTERRUPT push button, level 3.</summary>
        public const ushort PanelL3 = 0x0200;

        /// <summary>Input X'7F' 0.7: program-controlled interrupt, level 4.</summary>
        public const ushort PciL4 = 0x0100;

        /// <summary>Input X'7F' 1.5: interval timer, level 3.</summary>
        public const ushort TimerL3 = 0x0004;

        /// <summary>Input X'7F' 1.6: program-controlled interrupt, level 3.</summary>
        public const ushort PciL3 = 0x0002;

        /// <summary>Input X'7F' 1.7: supervisor call, level 4.</summary>
        public const ushort SvcL4 = 0x0001;

        /// <summary>Input X'77' 0.1: a scanner, level 2.</summary>
        public const ushort ScannerL2 = 0x4000;

        /// <summary>The level 3 requests of Input X'77', byte 1 bits 0-4 (bits 5-6 say which adapter is selected).</summary>
        public const ushort AdapterL3 = 0x00F8;

        /// <summary>Mask register 1.1: adapter requests to level 1 (test mode only).</summary>
        public const ushort MaskAdapterL1 = 0x0040;

        /// <summary>Mask register 1.2: level 2.</summary>
        public const ushort MaskL2 = 0x0020;

        /// <summary>Mask register 1.3: level 3.</summary>
        public const ushort MaskL3 = 0x0010;

        /// <summary>Mask register 1.4: level 4.</summary>
        public const ushort MaskL4 = 0x0008;

        /// <summary>Mask register 1.5: level 5.</summary>
        public const ushort MaskL5 = 0x0004;

        /// <summary>All five mask bits.</summary>
        public const ushort MaskAll = 0x007C;

        /// <summary>Input X'7D' 0.3: program check in level 1.</summary>
        public const ushort CheckProgramCheckInL1 = 0x1000;

        /// <summary>Input X'7D' 1.5: summary, on when any CCU check bit is on.</summary>
        public const ushort CheckSummary = 0x0004;
    }
}
