//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen 
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

namespace RetroCore.Chips.Amd.LANCE.Am7990
{
    public class Enums
    {

        internal enum LANCERegisters
        {
            RegisterDataPort = 0,      // RDP - 0xEF00A0
            RegisterAddressPort = 2    // RAP - 0xEF00A2
        }

        // LANCE CSR (Control and Status Register) addresses
        internal enum CSRAddress
        {
            CSR0 = 0,  // Control and Status Register 0
            CSR1 = 1,  // Initialization Block Address (low)
            CSR2 = 2,  // Initialization Block Address (high)  
            CSR3 = 3   // Interrupt Masks and Deferral Control
        }

        /// <summary>
        /// CSR0 (Control and Status Register 0) bit definitions for AMD Am7990 LANCE.
        /// Main control register for chip operation and interrupt status.
        /// </summary>
        [Flags]
        internal enum CSR0Flags : ushort
        {
            /// <summary>
            /// Error (BABL | CERR | MISS | MERR)
            /// </summary>
            ERR = BABL | CERR | MISS | MERR,

            /// <summary>
            /// Babble (transmitter timeout)
            /// </summary>
            BABL = 1 << 14,

            /// <summary>
            /// Collision Error
            /// </summary>
            CERR = 1 << 13,

            /// <summary>
            /// Missed packet
            /// </summary>
            MISS = 1 << 12,

            /// <summary>
            /// Memory Error
            /// </summary>
            MERR = 1 << 11,

            /// <summary>
            /// Receive Interrupt
            /// </summary>
            RINT = 1 << 10,

            /// <summary>
            /// Transmit Interrupt
            /// </summary>
            TINT = 1 << 9,

            /// <summary>
            /// Initialization Done
            /// </summary>
            IDON = 1 << 8,

            /// <summary>
            /// Interrupt Flag
            /// </summary>
            INTR = 1 << 7,

            /// <summary>
            /// Interrupt Enable
            /// </summary>
            INEA = 1 << 6,

            /// <summary>
            /// Receiver On
            /// </summary>
            RXON = 1 << 5,

            /// <summary>
            /// Transmitter On
            /// </summary>
            TXON = 1 << 4,

            /// <summary>
            /// Transmit Demand
            /// </summary>
            TDMD = 1 << 3,

            /// <summary>
            /// Stop
            /// </summary>
            STOP = 1 << 2,

            /// <summary>
            /// Start
            /// </summary>
            STRT = 1 << 1,

            /// <summary>
            /// Initialize
            /// </summary>
            INIT = 1 << 0
        }

        /// <summary>
        /// CSR3 (Interrupt Masks and Deferral Control) bit definitions for AMD Am7990 LANCE.
        /// Controls interrupt masking and transmit deferral options.
        /// </summary>
        [Flags]
        internal enum CSR3Flags : ushort
        {
            /// <summary>
            /// Babble Mask - masks BABL interrupt
            /// </summary>
            BABLM = 1 << 14,

            /// <summary>
            /// Collision Error Mask - masks CERR interrupt
            /// </summary>
            CERRM = 1 << 13,

            /// <summary>
            /// Missed Packet Mask - masks MISS interrupt
            /// </summary>
            MISSM = 1 << 12,

            /// <summary>
            /// Memory Error Mask - masks MERR interrupt
            /// </summary>
            MERRM = 1 << 11,

            /// <summary>
            /// Receive Interrupt Mask - masks RINT interrupt
            /// </summary>
            RINTM = 1 << 10,

            /// <summary>
            /// Transmit Interrupt Mask - masks TINT interrupt
            /// </summary>
            TINTM = 1 << 9,

            /// <summary>
            /// Initialization Done Mask - masks IDON interrupt
            /// </summary>
            IDONM = 1 << 8,

            /// <summary>
            /// Enable Modified Back-off Algorithm
            /// </summary>
            EMBA = 1 << 3,

            /// <summary>
            /// Disable Transmit Two Part Deferral
            /// </summary>
            DXMT2PD = 1 << 0
        }
    }
}
