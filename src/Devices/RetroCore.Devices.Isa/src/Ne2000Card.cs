//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using RetroCore.Machines.Base.Network;
using RetroCore.Buses.Isa;
using RetroCore.Chips.NationalSemi;

namespace RetroCore.Devices.Isa
{
    /// <summary>
    /// The Novell NE2000: a 16-bit ISA Ethernet card with a National DP8390, 16 KB of buffer RAM
    /// and a station address PROM, all reached through 32 I/O ports.
    /// </summary>
    /// <remarks>
    /// <para><b>Sources.</b> National Semiconductor AN-887, "AT/LANTIC Software Developer's
    /// Guide", May 1993 (figure 4, the I/O map; figure 6, the memory map; figure 7 and section
    /// 3.2, the PROM; section 3.1, the reset port), and the DP8390D data sheet for the chip. The
    /// jumper choices are Novell's as quoted in the ISA design (section 5b of
    /// <c>src/docs/architecture/isa-plugin-cards-design.md</c>); no Novell manual was
    /// found.</para>
    /// <para><b>The chip's local memory</b> (AN-887 figure 6): the 64 KB the DP8390 addresses are
    /// only partly decoded. Address bit 14 selects the 16 KB of RAM, so the RAM is at 4000h-7FFFh
    /// (pages 40h-7Fh) and again at C000h-FFFFh; the PROM fills 0000h-3FFFh and 8000h-BFFFh,
    /// repeating every 32 bytes. Each of the PROM's 16 bytes appears at two addresses in a row,
    /// so a byte-wide read of 32 bytes from 0000h gives every byte twice: the station address in
    /// bytes 0-5 and 57h ("W", a word board) in bytes 14 and 15, so the word at 1Eh reads 5757h
    /// (AN-887 section 3.2). A write to the PROM changes nothing.</para>
    /// <para>Ethernet, reset and everything else the two Novell boards share are in
    /// <see cref="NovellEthernetCard"/>.</para>
    /// </remarks>
    // The jumper defaults are the card's own factory settings, 300h and IRQ 3 (Ronny's decision
    // of 2026-11-16). A machine whose default card list needs other settings sets them there: the
    // PC/AT fits its NE2000 on IRQ 2 (IRQ 9 on the AT) so it does not clash with COM2
    // (PcAtDefaultCards). Year 0: the year the NE2000 came out was not found in a Novell document.
    [IsaCard(Id = "ne2000", Name = "NE2000 network card (DP8390)", Maker = "Novell",
        Model = "NE2000", Year = 0, Width = IsaSlotWidth.Bits16,
        Description = "16-bit Ethernet card: a National DP8390, 16 KB of buffer RAM and a station address PROM behind 32 I/O ports.",
        IsNetworkCard = true)]
    [IsaJumper(IoJumper, "I/O base", Choices = "300|320|340|360", Default = "300", Hex = true,
        Labels = "300=300h-31Fh (factory setting)|320=320h-33Fh|340=340h-35Fh|360=360h-37Fh")]
    [IsaJumper(IrqJumper, "Interrupt", Choices = "2|3|4|5", Default = "3",
        Labels = "2=IRQ 2, which is IRQ 9 on an AT|3=IRQ 3 (factory setting; COM2 uses it)|4=IRQ 4 (COM1 uses it)|5=IRQ 5")]
    public sealed class Ne2000Card : NovellEthernetCard
    {
        // ── Constants ──

        /// <summary>
        /// The name the card's controller has on the Ethernet manager, and the card's id.
        /// </summary>
        public const string ControllerName = "ne2000";

        // The buffer RAM, and the local address bit that selects it (AN-887 figure 6).
        private const int RamBytes = 16384;
        private const ushort RamSelect = 0x4000;

        // ── Constructors ──

        /// <summary>
        /// Builds the card with a station address in its PROM.
        /// </summary>
        /// <param name="ethernet">
        /// The machine's Ethernet manager, which the card joins while it is in a slot.
        /// </param>
        /// <param name="stationAddress">
        /// The six bytes of the station (MAC) address.
        /// </param>
        /// <exception cref="ArgumentNullException">
        /// Thrown when <paramref name="ethernet"/> is null.
        /// </exception>
        public Ne2000Card(EthernetManager ethernet, byte[] stationAddress)
            : base(ethernet, stationAddress, "NE2000", ControllerName, RamBytes, RamSelect, 1)
        {
        }
    }
}
