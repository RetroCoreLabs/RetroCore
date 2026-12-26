//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

namespace RetroCore.Devices.S370.Display3270
{
    /// <summary>
    /// Settings of one IBM 3287 printer on a locally attached 3274 D unit (<see cref="Ibm3287Printer"/>).
    /// </summary>
    public sealed class Ibm3287Settings
    {
        /// <summary>
        /// The print line length of an unformatted printout with no NL order, 132 positions on the
        /// 3287 (GA23-0061-2 page 2-20, "Print Line Formatting").
        /// </summary>
        public const int Ibm3287MaxPrintPosition = 132;

        /// <summary>
        /// Gets or sets the host text file each printout is added to, or null for none. The file is
        /// opened for each printout, added to and closed again.
        /// </summary>
        public string? OutputFile { get; set; }

        /// <summary>
        /// Gets or sets a value indicating whether the printer is offered to TN3270 printer clients
        /// (terminal type <c>IBM-3287-1</c>) through the machine's shared server. Default true.
        /// </summary>
        public bool UseSharedServer { get; set; } = true;

        /// <summary>Gets or sets the shared-server group, empty for none (1 to 8 letters and digits).</summary>
        public string Group { get; set; } = string.Empty;

        /// <summary>
        /// Gets or sets a value indicating whether TN3270E (RFC 2355) is offered to the printer
        /// client; one that refuses it goes on in plain TN3270. Default false.
        /// </summary>
        public bool Tn3270E { get; set; }

        /// <summary>
        /// Gets or sets the device address of the display station this printer is the partner of
        /// (three hex digits, such as <c>0C0</c>), or empty for none: a TN3270E printer client asking
        /// <c>ASSOCIATE</c> with that name is given this printer (RFC 2355 section 7.1.3). The pairing
        /// is a server setting; a local 3274 itself has no such pairing (its printer authorization
        /// matrix governs local copy, GA23-0061-2 chapter 2). Default empty.
        /// </summary>
        public string PartnerDisplay { get; set; } = string.Empty;

        /// <summary>
        /// Gets or sets the maximum print position an operator has set, 1 to 132. GA23-0061-2 page
        /// 2-20: "Print line length (maximum presentation line - MPL) can be set to values less than
        /// 132 character positions by the operator on the ... 3287". Default 132.
        /// </summary>
        public int MaxPrintPosition { get; set; } = Ibm3287MaxPrintPosition;

        /// <summary>
        /// Gets or sets the rows of the alternate buffer size (Erase/Write Alternate). The default
        /// size is 1920 (24 x 80); the alternate size of a 3287 on a 3274 D unit is 1920, 2560, 3440
        /// or 3564 as the printer is set up (GA23-0061-2 page 1-20). Default 24 (alternate = 1920),
        /// a chosen value.
        /// </summary>
        public int AlternateRows { get; set; } = 24;

        /// <summary>Gets or sets the columns of the alternate buffer size. Default 80, a chosen value.</summary>
        public int AlternateColumns { get; set; } = 80;

        /// <summary>
        /// Gets or sets the machine time from the end of a write until its control-unit-to-printer
        /// buffer transfer ends with device end, in nanoseconds. Default 0, a chosen value (the
        /// manuals give no time).
        /// </summary>
        public long TransferNanoseconds { get; set; }

        /// <summary>
        /// Gets or sets the machine time a printout takes, in nanoseconds; the printer is busy that
        /// long and then presents device end. Default 0, a chosen value.
        /// </summary>
        public long PrintNanoseconds { get; set; }

        /// <summary>Gets the default rows: 24 (1920 characters, GA23-0061-2 page 1-20).</summary>
        public int DefaultRows => 24;

        /// <summary>Gets the default columns: 80.</summary>
        public int DefaultColumns => 80;

        /// <summary>Check the settings.</summary>
        /// <exception cref="ArgumentOutOfRangeException">A value is out of range.</exception>
        /// <exception cref="FormatException">The group name is not 1 to 8 letters and digits.</exception>
        public void Validate()
        {
            if (MaxPrintPosition < 1 || MaxPrintPosition > Ibm3287MaxPrintPosition)
            {
                throw new ArgumentOutOfRangeException(nameof(MaxPrintPosition), MaxPrintPosition, "The 3287 maximum print position is 1 to 132.");
            }

            int alternate = AlternateRows * AlternateColumns;
            if (AlternateRows < 1 || AlternateColumns < 1 || (alternate != 1920 && alternate != 2560 && alternate != 3440 && alternate != 3564))
            {
                throw new ArgumentOutOfRangeException(nameof(AlternateRows), alternate, "The 3287 alternate buffer size is 1920, 2560, 3440 or 3564 characters (GA23-0061-2 page 1-20).");
            }

            if (TransferNanoseconds < 0 || PrintNanoseconds < 0)
            {
                throw new ArgumentOutOfRangeException(nameof(PrintNanoseconds), "Times must not be negative.");
            }

            if (!Ibm3270Settings.IsGroupName(Group))
            {
                throw new FormatException("The 3287 group '" + Group + "' must be empty or 1 to 8 letters and digits.");
            }

            if (!Ibm3270Settings.IsGroupName(PartnerDisplay))
            {
                throw new FormatException("The 3287 partner display '" + PartnerDisplay + "' must be empty or 1 to 8 letters and digits.");
            }
        }
    }
}
