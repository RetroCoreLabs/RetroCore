//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Abstractions.Chips
{
    /// <summary>
    /// Interrupt-line state carried between chips and the CPU during clock
    /// cycles. Holds actual interrupt signals (NMI / IRQ / FIRQ) and CPU
    /// control pins (Ready / Badline). Display sync (VSYNC / HSYNC) and
    /// sound samples travel through their own domain interfaces; they are
    /// not plumbed through here.
    /// </summary>
    public class InterruptInfo
    {
        /// <summary>NMI level from the previous clock — lets edge-triggered CPUs detect the 0→1 transition.</summary>
        public bool LastNMI = false;

        /// <summary>Non-maskable interrupt pin asserted this cycle.</summary>
        public bool NMI;

        /// <summary>Maskable interrupt pin asserted this cycle.</summary>
        public bool IRQ;

        /// <summary>Fast-interrupt pin — 6809 specific.</summary>
        public bool FIRQ;

        /// <summary>CPU <c>READY</c> pin. When false the CPU is halted (VIC-II badline, DMA bus grant, etc.).</summary>
        public bool Ready = true;

        /// <summary>VIC-II badline signal — wired to the CPU <c>RDY</c> pin on C64-family machines.</summary>
        public bool Badline;

        /// <summary>Extended interrupt bitfield used by CPUs with 16-bit interrupt vectors (ND-100).</summary>
        public ushort interruptBits;

        /// <summary>Construct with every signal cleared (and <see cref="Ready"/> = true).</summary>
        public InterruptInfo()
        {
            Clear();
        }

        /// <summary>Clear the signal fields in preparation for a new clock sample. Preserves <see cref="NMI"/> into <see cref="LastNMI"/> for edge detection.</summary>
        public void Clear()
        {
            LastNMI = NMI;
            NMI = false;
            IRQ = false;
            FIRQ = false;
            Ready = true;
            Badline = false;
            interruptBits = 0;
        }
    }
}
