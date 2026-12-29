//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Machines.Base.Network;
using RetroCore.Buses.Isa;

namespace RetroCore.Devices.Isa
{
    /// <summary>
    /// The Novell NE1000: the 8-bit ISA Ethernet card, the same DP8390, ports and PROM as the
    /// NE2000 (<see cref="NovellEthernetCard"/>) with 8 KB of buffer RAM and byte transfers.
    /// </summary>
    /// <remarks>
    /// <para><b>Sources.</b> No Novell or National document for the NE1000 board was found. What
    /// is built is what the drivers written for it read and write, taken as the description of the
    /// board: the Crynwr packet driver <c>NE1000.ASM</c> (pktd11b.zip, 1993) puts the transmit
    /// buffer at page 20h and the receive ring at pages 26h-40h, so the RAM answers at
    /// 2000h-3FFFh; it reads the station address as 16 bytes from local address 0 one byte each,
    /// with the chip in byte mode; it resets the board by reading port base+1Fh and then writing
    /// it. The 32 ports are those of the NE2000 (AN-887 figure 4).</para>
    /// <para><b>The chip's local memory</b> (NOT VERIFIED, Nuget/BUGS.md): local address bit 13
    /// selects the RAM, which repeats every 8 KB where the bit is set; elsewhere the PROM answers,
    /// one byte per address, repeating every 16 bytes. The decode of address bits 14 and 15 on
    /// the real board is not known.</para>
    /// <para><b>Jumpers.</b> I/O base 300h, 320h, 340h or 360h and IRQ 2-5, as on the NE2000; the
    /// factory setting taken is the NE2000's, 300h and IRQ 3 (NOT VERIFIED for the NE1000,
    /// Nuget/BUGS.md). A machine whose default card list needs other settings sets them there
    /// (the PC/XT plan: 320h, as 300h is the XT-IDE card's).</para>
    /// </remarks>
    [IsaCard(Id = ControllerName, Name = "NE1000 network card (DP8390)", Maker = "Novell",
        Model = "NE1000", Year = 0, Width = IsaSlotWidth.Bits8,
        Description = "8-bit Ethernet card: a National DP8390, 8 KB of buffer RAM and a station address PROM behind 32 I/O ports.",
        IsNetworkCard = true)]
    [IsaJumper(IoJumper, "I/O base", Choices = "300|320|340|360", Default = "300", Hex = true,
        Labels = "300=300h-31Fh (factory setting)|320=320h-33Fh|340=340h-35Fh|360=360h-37Fh")]
    [IsaJumper(IrqJumper, "Interrupt", Choices = "2|3|4|5", Default = "3",
        Labels = "2=IRQ 2 (IRQ 9 on an AT)|3=IRQ 3 (factory setting; COM2 uses it)|4=IRQ 4 (COM1 uses it)|5=IRQ 5")]
    public sealed class Ne1000Card : NovellEthernetCard
    {
        // ── Constants ──

        /// <summary>
        /// The name the card's controller has on the Ethernet manager, and the card's id.
        /// </summary>
        public const string ControllerName = "ne1000";

        // The buffer RAM at pages 20h-3Fh (NE1000.ASM SM_TSTART_PG, SM_RSTOP_PG), and the local
        // address bit that selects it.
        private const int RamBytes = 8192;
        private const ushort RamSelect = 0x2000;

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
        public Ne1000Card(EthernetManager ethernet, byte[] stationAddress)
            : base(ethernet, stationAddress, "NE1000", ControllerName, RamBytes, RamSelect, 0)
        {
        }
    }
}
