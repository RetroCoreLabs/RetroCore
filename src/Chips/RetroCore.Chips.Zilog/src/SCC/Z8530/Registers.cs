//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Chips.Zilog.SCC.Z8530
{
    internal class Registers
    {

        // The channels has the registers 1-8
        internal Channel ChannelA = new Channel("A");
        internal Channel ChannelB = new Channel("B");

        /// <summary>
        /// Pointer to the register to be accessed
        /// </summary>
        internal byte RegisterPtr { get; set; }



        /// <summary>
        /// Interrupt Vector, Register 2
        /// (Write through A or B, read from A. Reading regiuster 2 in channel B will return the modified value)
        /// </summary>
        internal Reg2Flags InterruptVector { get; set; }


        /// <summary>
        /// Interrupt Pending
        /// Read Register 3 from Channel A
        /// Always 0 in Channel B
        /// </summary>
        internal RR3Flags InterruptPending { get; set; }

        /// <summary>
        /// Mastert Interrupt Control
        /// Register 9 - Shared across Channel A and B
        /// </summary>
        internal WR9Flags MasterInterruptControl;


        // Set to true when we have an active interrupt
        internal bool CurrentIRQStatus { get; set; } = false;

        /// <summary>
        /// Serial Port SCC interrupt Pending
        /// </summary>
        public bool serialport_interrupt_pending { get; internal set; }

        /// <summary>
        /// Address pin for Channel decoding
        ///
        /// The address bus is used to select the register to be accessed, and to select the channel to be accessed.
        /// Default this is 0, but some systems might have a different value
        ///
        /// Example:
        /// * The Mac 128/512/Plus are not using pin A0 (but are connected to A1)
        /// * The SUN2 is using using A2 for the Channel pin
        /// </summary>
        public byte ChannelPin { get; internal set; } = 0;

        /// <summary>
        /// Address pin for the Data /Command pin
        ///
        /// The address bus is used to select the register to be accessed, and to select the Data or /Control register.
        /// Default this is 1, but some systems might have a different value
        ///
        /// Example:
        /// * The Mac 128/512/Plus are not using pin A1 (but are connected to A2)
        /// * The SUN2 is using using A1 for the Data/Control selection
        /// </summary>
        internal byte DataCommandPin { get; set; } = 1;

        internal void Clear()
        {
            // Force-hardware-reset (WR9 cmd 3) and chip-level reset clear
            // every globally-shared state plus both channels. Per Z8530
            // datasheet the post-reset state has:
            //   - register pointer at 0
            //   - interrupt vector (WR2) at 0
            //   - master interrupt control (WR9) cleared except reset cmd bits
            //   - all pending IRQ bits in RR3 cleared, IRQ pin de-asserted
            //   - both channels at their documented reset state (RR0 = 0x54 plus the CTS and
            //     DCD pin levels, WR15 = 0xF8; Figure 3-8, page 3-9, see Channel.Clear)
            //
            // The legacy implementation in Emulated.HW omitted the global
            // resets — only channels were reset on chip-level Reset(). That
            // left WR2/WR9/RR3/RegisterPtr stale across resets, which is a
            // real bug; this method now matches the datasheet.
            RegisterPtr = 0;
            InterruptVector = 0;
            MasterInterruptControl = 0;
            InterruptPending = RR3Flags.NONE;
            CurrentIRQStatus = false;
            serialport_interrupt_pending = false;
            ChannelA.Clear();
            ChannelB.Clear();
        }
    }
}
