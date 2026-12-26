//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Devices.S370.Tape
{
    /// <summary>
    /// 3803-2/3420 channel command codes (IBM GA32-0021-1 Figure 6, page 22).
    /// </summary>
    public static class S370TapeCommand
    {
        /// <summary>Write one block (burst).</summary>
        public const byte Write = 0x01;

        /// <summary>Read Forward one block (burst).</summary>
        public const byte Read = 0x02;

        /// <summary>No-Operation (non-motion; does not reset sense).</summary>
        public const byte NoOperation = 0x03;

        /// <summary>Sense, 24 bytes (burst).</summary>
        public const byte Sense = 0x04;

        /// <summary>Rewind (motion).</summary>
        public const byte Rewind = 0x07;

        /// <summary>Diagnostic Mode Set (maintenance aid).</summary>
        public const byte DiagnosticModeSet = 0x0B;

        /// <summary>Read Backward one block (burst).</summary>
        public const byte ReadBackward = 0x0C;

        /// <summary>Rewind Unload (motion).</summary>
        public const byte RewindUnload = 0x0F;

        /// <summary>Erase Gap (motion).</summary>
        public const byte EraseGap = 0x17;

        /// <summary>Request Track-In-Error (burst).</summary>
        public const byte RequestTrackInError = 0x1B;

        /// <summary>Write Tape Mark (motion).</summary>
        public const byte WriteTapeMark = 0x1F;

        /// <summary>Backspace Block (motion).</summary>
        public const byte BackspaceBlock = 0x27;

        /// <summary>Backspace File (motion).</summary>
        public const byte BackspaceFile = 0x2F;

        /// <summary>Forward Space Block (motion).</summary>
        public const byte ForwardSpaceBlock = 0x37;

        /// <summary>Forward Space File (motion).</summary>
        public const byte ForwardSpaceFile = 0x3F;

        /// <summary>Set Diagnose (maintenance aid).</summary>
        public const byte SetDiagnose = 0x4B;

        /// <summary>Loop Write-To-Read (maintenance aid).</summary>
        public const byte LoopWriteToRead = 0x8B;

        /// <summary>Data Security Erase (motion).</summary>
        public const byte DataSecurityErase = 0x97;

        /// <summary>Mode Set 2, 1600 BPI phase encoded.</summary>
        public const byte ModeSet1600 = 0xC3;

        /// <summary>Mode Set 2, 800 BPI nine-track NRZI.</summary>
        public const byte ModeSet800 = 0xCB;

        /// <summary>Sense Release (two-channel switch only).</summary>
        public const byte SenseRelease = 0xD4;

        /// <summary>Mode Set 2, 6250 BPI.</summary>
        public const byte ModeSet6250 = 0xD3;

        /// <summary>Sense Reserve (two-channel switch only).</summary>
        public const byte SenseReserve = 0xF4;
    }
}
