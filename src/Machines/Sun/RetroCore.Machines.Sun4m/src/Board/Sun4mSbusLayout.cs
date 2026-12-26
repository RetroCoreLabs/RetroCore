//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Machines.Sun4m
{
    /// <summary>
    /// Where a Sun-4m board puts its SBus slots: how many slot numbers there are, where slot 0
    /// starts, and which slot (if any) holds the board's own I/O chips and takes no card.
    /// </summary>
    /// <remarks>
    /// <para><b>microSPARC boards (SS4, SS5, LX, Classic)</b></para>
    /// Five slots in physical space 0 from 0x30000000, 256 MB each, slot 4 the board's own 89C100
    /// and 89C105 (microSPARC-II User's Manual Table 15; <see cref="Sun4mSbus"/>).
    /// <para><b>SuperSPARC boards (SS10, SS20)</b></para>
    /// Slot n at n * 256 MB of physical space 0xE: the "ranges" property of the real machines'
    /// sbus node maps child space n to PA 0xE_n0000000, size 0x10000000, for slots 0 to 3, 0xE
    /// and 0xF, and "slot-address-bits" is 28 (kernel.org davem/prtconfs.git, files ss10 and ss20).
    /// Slot 15 holds the DMA2 part (<see cref="Sun4mDma2"/>) and, on the SS10, the DBRI at offset
    /// 0x08010000; on the SS20 the DBRI is in slot 14. The slot numbers between 4 and 13 are not in
    /// "ranges": nothing is built there, and an access there is unmapped. No slot is closed to
    /// <see cref="Sun4mSbusSlot.Plug"/>: the machine plugs its on-board DBRI into its slot itself.
    /// </remarks>
    public readonly struct Sun4mSbusLayout
    {
        /// <summary>
        /// The microSPARC boards' SBus: slots 0 to 4 at 0x30000000 in space 0, slot 4 on the board.
        /// </summary>
        public static readonly Sun4mSbusLayout MicroSparc = new Sun4mSbusLayout(Sun4mSbus.SlotCount, Sun4mSbus.Slot0Base, Sun4mSbus.OnBoardSlot);

        /// <summary>
        /// The SuperSPARC boards' SBus: slot numbers 0 to 15 at 0 in space 0xE, no slot closed.
        /// </summary>
        public static readonly Sun4mSbusLayout SuperSparc = new Sun4mSbusLayout(16, 0x0000_0000u, -1);

        /// <summary>
        /// Builds a layout.
        /// </summary>
        /// <param name="slotCount">
        /// The number of slot numbers, slot 0 upwards.
        /// </param>
        /// <param name="slot0Base">
        /// The physical address of slot 0 within its space.
        /// </param>
        /// <param name="onBoardSlot">
        /// The slot that takes no card, or -1.
        /// </param>
        public Sun4mSbusLayout(int slotCount, uint slot0Base, int onBoardSlot)
        {
            SlotCount = slotCount;
            Slot0Base = slot0Base;
            OnBoardSlot = onBoardSlot;
        }

        /// <summary>
        /// Gets the number of slot numbers.
        /// </summary>
        public int SlotCount { get; }

        /// <summary>
        /// Gets the physical address of slot 0 within its space.
        /// </summary>
        public uint Slot0Base { get; }

        /// <summary>
        /// Gets the slot that holds the board's own I/O chips and takes no card, or -1.
        /// </summary>
        public int OnBoardSlot { get; }

        /// <summary>
        /// The physical address of a slot's window within its space.
        /// </summary>
        /// <param name="slot">
        /// The slot number.
        /// </param>
        /// <returns>
        /// The first address of the slot.
        /// </returns>
        public uint SlotBase(int slot) => Slot0Base + (uint)slot * Sun4mSbus.SlotWindow;
    }
}
