//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

namespace RetroCore.Machines.AppleII
{
    /// <summary>The cards a user can put in a slot, as the machine's settings name them.</summary>
    internal static class AppleIICards
    {
        /// <summary>The setting of a slot, with its number behind it.</summary>
        public const string Option = "slot";

        public const string Empty = "empty";
        public const string Mockingboard = "mockingboard";

        public const string SuperSerial = "ssc";

        public const string Videoterm = "videoterm";

        public const string Mouse = "mouse";

        public const string Clock = "clock";

        public const string SoftCard = "softcard";

        public const string Values = Empty + "|" + Mockingboard + "|" + Mouse + "|" + Clock + "|" + SoftCard;
        public const string Labels = Empty + "=Empty|" + Mockingboard + "=Mockingboard A (sound)|" + Mouse + "=AppleMouse II (mouse)|"
            + Clock + "=TimeMaster II H.O. (clock)|" + SoftCard + "=SoftCard (Z80 for CP/M)";

        // The Super Serial Card goes in slot 1 for a printer and slot 2 for a modem: its manual, page 6.
        public const string SerialValues = Values + "|" + SuperSerial;
        public const string SerialLabels = Labels + "|" + SuperSerial + "=Super Serial Card (printer, modem, terminal)";

        // The //e has 80 columns of its own, and its ROM at $C300.
        public const string VideotermSlot = "3";
        public const string Slot3Values = Values + "|" + Videoterm;
        public const string Slot3Labels = Labels + "|" + Videoterm + "=Videoterm (80 columns)";

        // The card starts the computer from its slot, so it goes where the start looks first: slot 7.
        public const string Scsi = "scsi";
        public const string Slot7Values = Values + "|" + Scsi;
        public const string Slot7Labels = Labels + "|" + Scsi + "=Apple II SCSI Card (hard disks)";

        public const string Description = "The card in this slot. Slot 6 holds the floppy drives. Most programs look for a "
            + "Mockingboard or a mouse in slot 4. In an .ini script: machine.start appleiiplus --args \"--slot4=mockingboard\".";
    }
}
