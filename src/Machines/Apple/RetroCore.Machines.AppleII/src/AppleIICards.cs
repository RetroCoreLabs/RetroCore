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

        public const string Values = Empty + "|" + Mockingboard;
        public const string Labels = Empty + "=Empty|" + Mockingboard + "=Mockingboard A (sound)";

        // The Super Serial Card goes in slot 1 for a printer and slot 2 for a modem: its manual, page 6.
        public const string SerialValues = Values + "|" + SuperSerial;
        public const string SerialLabels = Labels + "|" + SuperSerial + "=Super Serial Card (printer, modem, terminal)";

        public const string Description = "The card in this slot. Slot 6 holds the floppy drives. Most programs look for a "
            + "Mockingboard in slot 4. In an .ini script: machine.start appleiiplus --args \"--slot4=mockingboard\".";
    }
}
