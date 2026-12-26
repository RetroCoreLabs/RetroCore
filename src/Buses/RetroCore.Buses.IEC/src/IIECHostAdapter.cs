//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Buses.IEC
{
    /// <summary>
    /// What a machine wires to drive the controller side of the IEC bus. The C64
    /// maps these onto CIA2 port A (ATN/CLK/DATA out) and the CLK/DATA inputs;
    /// the VIC-20 maps them onto its two VIAs.
    /// </summary>
    /// <remarks>
    /// All booleans are logical: <c>true</c> = asserted = the line pulled low.
    /// The machine is responsible for the bit-level inversion its CIA/VIA applies.
    /// Templated on <c>ISCSIHostAdapter</c>.
    /// </remarks>
    public interface IIECHostAdapter
    {
        /// <summary>Drive the ATN (attention) output.</summary>
        /// <param name="asserted">True to pull ATN low.</param>
        void SetAtn(bool asserted);

        /// <summary>Drive the CLK output.</summary>
        /// <param name="asserted">True to pull CLK low.</param>
        void SetClockOut(bool asserted);

        /// <summary>Drive the DATA output.</summary>
        /// <param name="asserted">True to pull DATA low.</param>
        void SetDataOut(bool asserted);

        /// <summary>Drive the bus RESET line.</summary>
        /// <param name="asserted">True to pull RESET low.</param>
        void SetReset(bool asserted);

        /// <summary>
        /// Drive the SRQ output (the C128/1571 fast-serial "burst" clock).
        /// </summary>
        /// <remarks>
        /// On the standard 1541 bus SRQ is unused and stays released. The C128 maps
        /// SRQ to its CIA shift-register clock (CNT) so a whole byte can be shifted at
        /// hardware speed instead of bit-banged on CLK/DATA; the 1571 does the same on
        /// the drive side. Driving it here lets a C128 host clock a burst transfer over
        /// the same wired-OR bus the standard protocol uses.
        /// </remarks>
        /// <param name="asserted">True to pull SRQ low.</param>
        void SetSrq(bool asserted);

        /// <summary>The CLK line as read from the wired-OR bus (true = pulled low).</summary>
        bool ClockIn { get; }

        /// <summary>The DATA line as read from the wired-OR bus (true = pulled low).</summary>
        bool DataIn { get; }

        /// <summary>The SRQ line as read from the bus (C128 fast serial; true = pulled low).</summary>
        bool SrqIn { get; }

        /// <summary>The ATN line as read back from the bus (true = pulled low).</summary>
        bool AtnIn { get; }

        /// <summary>Release every controller-driven line.</summary>
        void Reset();
    }
}
