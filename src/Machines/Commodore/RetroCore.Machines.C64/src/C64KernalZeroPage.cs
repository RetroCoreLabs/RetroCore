//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Machines.C64
{
    /// <summary>
    /// The places in low memory where BASIC and the KERNAL keep what the program loader and the LOAD and
    /// SAVE traps need. A pointer is two bytes, low byte first.
    /// </summary>
    internal static class C64KernalZeroPage
    {
        /// <summary>VARTAB: start of the BASIC variables, which is the end of the BASIC program.</summary>
        internal const uint VariablesStart = 0x002D;

        /// <summary>ARYTAB: start of the BASIC arrays.</summary>
        internal const uint ArraysStart = 0x002F;

        /// <summary>STREND: end of the BASIC arrays.</summary>
        internal const uint ArraysEnd = 0x0031;

        /// <summary>ST: the status of the last input or output.</summary>
        internal const uint Status = 0x0090;

        /// <summary>MSGFLG: BASIC sets it to $80 when it says READY. ($A47B) and to 0 at RUN ($A872).</summary>
        internal const uint MessageFlag = 0x009D;

        /// <summary>EAL: one past the last byte loaded.</summary>
        internal const uint LoadEnd = 0x00AE;

        /// <summary>FNLEN: length of the file name.</summary>
        internal const uint FileNameLength = 0x00B7;

        /// <summary>SA: the secondary address, the last number of <c>LOAD"NAME",8,1</c>.</summary>
        internal const uint SecondaryAddress = 0x00B9;

        /// <summary>FA: the device number.</summary>
        internal const uint DeviceNumber = 0x00BA;

        /// <summary>FNADR: where the file name is.</summary>
        internal const uint FileNamePointer = 0x00BB;

        /// <summary>NDX: how many keys wait in the keyboard buffer.</summary>
        internal const uint KeyboardCount = 0x00C6;

        /// <summary>BLNSW: 0 while the KERNAL waits for a key with the cursor blinking.</summary>
        internal const uint CursorOff = 0x00CC;

        /// <summary>KEYD: the keyboard buffer, 10 bytes.</summary>
        internal const uint KeyboardBuffer = 0x0277;
    }
}
