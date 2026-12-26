//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Devices.S370.Display3270
{
    /// <summary>
    /// The channel command codes of a locally attached 3274 B or D unit (IBM GA23-0061-2,
    /// "3274 Control Unit Description and Programmer's Guide", Figure 1-8 "Command Codes",
    /// page 1-14, read from the page image). These are NOT the codes a TN3270 client sees: a
    /// channel-attached controller takes X'01' for Write where the SNA and TN3270 stream uses
    /// X'F1' (GA23-0059-4 page 3-2, Table 3-1).
    /// </summary>
    public static class Ibm3274Command
    {
        /// <summary>Write, X'01'.</summary>
        public const byte Write = 0x01;

        /// <summary>Read Buffer, X'02'.</summary>
        public const byte ReadBuffer = 0x02;

        /// <summary>No Operation, X'03' (an immediate command, GA23-0061-2 page 1-73).</summary>
        public const byte NoOperation = 0x03;

        /// <summary>Sense, X'04': one sense byte (page 1-73).</summary>
        public const byte Sense = 0x04;

        /// <summary>Erase/Write, X'05'.</summary>
        public const byte EraseWrite = 0x05;

        /// <summary>Read Modified, X'06'.</summary>
        public const byte ReadModified = 0x06;

        /// <summary>
        /// Select, X'0B'. The 3274 D units take it as Select RM, prepare-to-read-modified
        /// (pages 1-70, 1-71); an immediate command.
        /// </summary>
        public const byte SelectReadModified = 0x0B;

        /// <summary>Erase/Write Alternate, X'0D'.</summary>
        public const byte EraseWriteAlternate = 0x0D;

        /// <summary>Erase All Unprotected, X'0F' (an immediate command, page 1-73).</summary>
        public const byte EraseAllUnprotected = 0x0F;

        /// <summary>Write Structured Field, X'11' (3274 D units only).</summary>
        public const byte WriteStructuredField = 0x11;

        /// <summary>Select RB, X'1B' (3274 D units, page 1-71).</summary>
        public const byte SelectReadBuffer = 0x1B;

        /// <summary>Select RMP, read modified from position, X'2B' (3274 D units, page 1-71).</summary>
        public const byte SelectReadModifiedFromPosition = 0x2B;

        /// <summary>Select RBP, read buffer from position, X'3B' (3274 D units, page 1-72).</summary>
        public const byte SelectReadBufferFromPosition = 0x3B;

        /// <summary>Select WRT, X'4B' (3274 D units, page 1-72).</summary>
        public const byte SelectWrite = 0x4B;

        /// <summary>Sense ID, X'E4': four bytes, FF 32 74 then 1B (B unit) or 1D (D unit), page 1-73.</summary>
        public const byte SenseId = 0xE4;
    }

    /// <summary>
    /// The one sense byte of a 3274 B or D unit (GA23-0061-2 page 1-73 and Figure 1-19
    /// "Sense Bit Description", page 1-74). Bit 0 is the high bit.
    /// </summary>
    public static class Ibm3274Sense
    {
        /// <summary>Bit 0, Command Reject: a command not in Figure 1-8.</summary>
        public const byte CommandReject = 0x80;

        /// <summary>Bit 1, Intervention Required: the device is unavailable or not ready.</summary>
        public const byte InterventionRequired = 0x40;

        /// <summary>Bit 2, Bus Out Check: bad parity on a command or data byte from the channel.</summary>
        public const byte BusOutCheck = 0x20;

        /// <summary>Bit 3, Equipment Check.</summary>
        public const byte EquipmentCheck = 0x10;

        /// <summary>Bit 4, Data Check.</summary>
        public const byte DataCheck = 0x08;

        /// <summary>Bit 5, Unit Specify: the sense came from a device-detected error.</summary>
        public const byte UnitSpecify = 0x04;

        /// <summary>Bit 6, Control Check: a timeout.</summary>
        public const byte ControlCheck = 0x02;

        /// <summary>
        /// Bit 7, Operation Check: a valid command or order that cannot be executed, for example
        /// an SBA, RA or EUA with an invalid buffer address, or a write stream that ends inside an
        /// order.
        /// </summary>
        public const byte OperationCheck = 0x01;
    }
}
