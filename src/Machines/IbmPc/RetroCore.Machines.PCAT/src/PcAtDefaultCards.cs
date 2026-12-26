//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Machines.PCAT
{
    /// <summary>
    /// The cards a new PC/AT starts with, before anything is saved for it: THE one place that
    /// says so, for every AT model (pcat286, pcat386, pcat486, pcat486-cs4031).
    /// </summary>
    /// <remarks>
    /// <para>Ronny's decision of 2026-11-16: COM1 in slot 1 and COM2 in slot 7 (the two 8-bit
    /// slots, where the machine put them before the card list existed), and an NE2000 network
    /// card in slot 2, the first free 16-bit slot. The NE2000 is on IRQ 2, which the AT routes to
    /// IRQ 9: the card's factory setting is IRQ 3, which COM2 uses. Its I/O base is the factory
    /// setting, 300h. An NE2000 with no host network chosen (the net setting at none) is simply
    /// not connected to anything; that is not an error.</para>
    /// <para>Ronny's decision later the same day: the IBM Parallel Printer Adapter (card
    /// <c>parallel</c>) in slot 3, the next free slot, at its factory settings, 378h and IRQ 7, so
    /// a new machine has LPT1. A Sound Blaster left at its IRQ 7 then shows the sharing warning,
    /// which is accepted (decision D4: a clash is shown, never refused).</para>
    /// <para>2026-11-17 (ISA design phase 3, the board-built controllers become cards): the IBM
    /// AT Fixed Disk and Diskette Drive Adapter (card <c>atdisk</c>, hard disks at 1F0h and 3F6h on
    /// IRQ 14, floppy drives at 3F0h on IRQ 6 and DMA 2) in slot 6 and the second IDE channel
    /// (card <c>ide2</c>, 170h and 376h on IRQ 15, where the CD-ROM drive goes) in slot 8, so the
    /// machine has the same ports, interrupts and DMA channel as when both were built into the
    /// board.</para>
    /// <para>2026-11-18 (the last of ISA design phase 3): the video card (card <c>vga</c>, the VGA
    /// chip at 3B0h-3DFh with its display memory at A0000h-BFFFFh and the model's video BIOS at
    /// C0000h) in slot 5, one of the two slots that were still free.</para>
    /// <para>Ronny's decision later on 2026-11-18: the slots are THE model. For each slot the user
    /// picks a card, and a card takes one slot whatever it carries (a serial card with one port, an
    /// AST FourPort with four). The defaults leave slot 4, a 16-bit slot, empty: room for a second
    /// network card, a Sound Blaster or a FourPort. A third and fourth serial port come from a
    /// serial card set to COM3 there, or from a FourPort in place of a single-port card. The older
    /// serial-ports and adlib settings only exist in old saved settings and old .ini lines, and
    /// become cards in the free slots of this list (<see cref="PcAtMachineBase.ApplyOldSettings"/>).</para>
    /// <para>A card's factory settings are the card's own (its jumper defaults); this list only
    /// writes a jumper where the machine needs something else. The user's own card list, when
    /// saved, replaces this one.</para>
    /// <para>Each line is one card, written as the machine's own card argument
    /// (<c>--isaN=CARD[,JUMPER=VALUE...]</c>, see <see cref="RetroCore.Buses.Isa.IsaCardSetup"/>),
    /// so a change is one line here. A slot not named is empty.</para>
    /// </remarks>
    public static class PcAtDefaultCards
    {
        /// <summary>
        /// The default cards, one per line.
        /// </summary>
        public static readonly string[] Lines =
        {
            "--isa1=serial,port=COM1",
            "--isa2=ne2000,irq=2",
            "--isa3=parallel",
            "--isa5=vga",
            "--isa6=atdisk",
            "--isa7=serial,port=COM2",
            "--isa8=ide2",
        };
    }
}
