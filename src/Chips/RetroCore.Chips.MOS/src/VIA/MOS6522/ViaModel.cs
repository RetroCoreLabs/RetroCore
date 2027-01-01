//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Chips.MOS.VIA.MOS6522
{
    /// <summary>
    /// The makes of the 6522 that behave differently at their pins or registers.
    /// </summary>
    public enum Mos6522Model
    {
        /// <summary>
        /// The NMOS chip: MOS 6522 and 6522A, Rockwell R6522, and the others made after them.
        /// </summary>
        Nmos,

        /// <summary>
        /// Synertek SY6522 after its correction: shift mode 2 gives eight clock pulses, not nine.
        /// </summary>
        Synertek,

        /// <summary>
        /// The CMOS chip: WDC W65C22 and Rockwell R65C22.
        /// </summary>
        Cmos,
    }

    /// <summary>
    /// Everything in which the makes differ, in one place. The rest of the chip asks here and never
    /// looks at the make itself.
    /// </summary>
    /// <remarks>
    /// Two more differences are not seen by a program. The W65C22S drives its interrupt line both
    /// ways and holds the last level of a pin nobody drives; the other chips only pull the interrupt
    /// line low and have pull-ups. The board joins the interrupt lines and gives the level of every
    /// pin, so it decides both.
    /// </remarks>
    internal static class ViaDifferences
    {
        /// <summary>
        /// True when the shift register still takes in CB2 on CB1 edges in mode 0.
        /// </summary>
        /// <remarks>
        /// Rockwell R6522 data sheet, SR Mode 0, and measured on an NMOS chip in a PET. The WDC
        /// W65C22 data sheet, 2.12.1, says that shifting is off.
        /// </remarks>
        /// <param name="model">
        /// The make.
        /// </param>
        /// <returns>
        /// True for the chips that shift.
        /// </returns>
        public static bool ShiftsInModeZero(Mos6522Model model)
        {
            return model != Mos6522Model.Cmos;
        }

        /// <summary>
        /// True when shift mode 2 puts a ninth clock pulse on CB1.
        /// </summary>
        /// <remarks>
        /// Synertek application note AN5, 5.1: all makers' chips gave nine, and Synertek changed its
        /// own. No document says what the W65C22 does. Eight is used here, because the keyboard of
        /// the Commodore LCD, which has a CMOS chip, sends two bytes in a row and would lose a bit.
        /// </remarks>
        /// <param name="model">
        /// The make.
        /// </param>
        /// <returns>
        /// True for the chips with nine pulses.
        /// </returns>
        public static bool GivesNinthPulse(Mos6522Model model)
        {
            return model == Mos6522Model.Nmos;
        }
    }
}
