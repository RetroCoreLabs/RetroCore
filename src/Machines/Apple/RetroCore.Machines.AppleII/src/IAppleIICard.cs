//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Machines.AppleII
{
    /// <summary>
    /// A peripheral card plugged into one of the Apple II's seven expansion
    /// slots (1-7). The <see cref="AppleIISlotManager"/> routes the three address
    /// windows the slot decodes to the card:
    /// <list type="bullet">
    ///   <item><description><b>Device I/O</b> — 16 bytes at <c>$C080 + slot*16</c> (slot 1 = <c>$C090</c> … slot 7 = <c>$C0F0</c>), reached via <see cref="ReadIo"/> / <see cref="WriteIo"/> with <c>reg</c> = 0..15.</description></item>
    ///   <item><description><b>Slot ROM</b> — 256 bytes at <c>$Cn00</c> (slot 1 = <c>$C100</c> … slot 7 = <c>$C700</c>), exposed via <see cref="SlotRom"/>. The card's boot/firmware entry lives here.</description></item>
    ///   <item><description><b>Expansion ROM</b> — the shared 2 KB window at <c>$C800-$CFFF</c>, exposed via <see cref="ExpansionRom"/>. The window belongs to the card whose <c>$Cn00</c> page was last accessed, of those that have something there, and is released by a read of <c>$CFFF</c>.</description></item>
    /// </list>
    ///
    /// <para>A card with chips on it takes their clock, its place in the sound and the interrupt line from
    /// the <see cref="AppleIISlot"/> it is given in <see cref="PlugIn"/>. A card with registers or RAM
    /// where others have ROM answers <see cref="ReadSlotPage"/> and <see cref="ReadExpansion"/> itself.</para>
    /// </summary>
    public interface IAppleIICard
    {
        /// <summary>Human-readable card name (for diagnostics / the slot list).</summary>
        string Name { get; }

        /// <summary>
        /// The card's 256-byte slot ROM (mapped at <c>$Cn00</c>), or <c>null</c>
        /// when the card has no slot ROM. The returned array is indexed 0..255.
        /// </summary>
        byte[]? SlotRom { get; }

        /// <summary>
        /// The card's shared 2 KB expansion ROM (mapped at <c>$C800-$CFFF</c>),
        /// or <c>null</c> when the card has none. Indexed 0..2047.
        /// </summary>
        byte[]? ExpansionRom { get; }

        /// <summary>Read one of the card's 16 device-I/O registers (<c>$C0n0 + reg</c>).</summary>
        /// <param name="reg">Register index 0..15.</param>
        /// <param name="openBus">The byte that is on the bus when nothing answers. A card gives it back for a register, or the bits of one, that it does not drive.</param>
        /// <returns>The byte the CPU reads.</returns>
        byte ReadIo(byte reg, byte openBus);

        /// <summary>
        /// Reads one of the card's 16 device-I/O registers for a debugger. On this bus a read works a
        /// switch as often as it reads a value, so every card says itself what a look shows.
        /// </summary>
        /// <param name="reg">
        /// Register index 0..15.
        /// </param>
        /// <returns>
        /// The byte a read would return, with nothing on the card changed.
        /// </returns>
        byte PeekIo(byte reg);

        /// <summary>Write one of the card's 16 device-I/O registers (<c>$C0n0 + reg</c>).</summary>
        /// <param name="reg">Register index 0..15.</param>
        /// <param name="value">The byte written by the CPU.</param>
        void WriteIo(byte reg, byte value);

        /// <summary>The card is put in a slot.</summary>
        /// <param name="slot">What the slot gives the card.</param>
        void PlugIn(AppleIISlot slot) { }

        /// <summary>The card is taken out of its slot: it gives back all it took from it.</summary>
        void PullOut() { }

        /// <summary>The CPU reads the card's page <c>$Cn00</c>.</summary>
        /// <param name="offset">The place in the page.</param>
        /// <param name="openBus">The byte that is on the bus when nothing answers.</param>
        /// <returns>The byte.</returns>
        byte ReadSlotPage(byte offset, byte openBus) => PeekSlotPage(offset, openBus);

        /// <summary>Reads the card's page <c>$Cn00</c> for a debugger, with nothing on the card changed.</summary>
        /// <param name="offset">The place in the page.</param>
        /// <param name="openBus">The byte that is on the bus when nothing answers.</param>
        /// <returns>The byte.</returns>
        byte PeekSlotPage(byte offset, byte openBus)
        {
            byte[]? rom = SlotRom;
            return rom != null ? rom[offset] : openBus;
        }

        /// <summary>The CPU writes to the card's page <c>$Cn00</c>.</summary>
        /// <param name="offset">The place in the page.</param>
        /// <param name="value">The byte.</param>
        void WriteSlotPage(byte offset, byte value) { }

        /// <summary>Whether the card has something at <c>$C800-$CFFF</c>. One that has not leaves the window to the others.</summary>
        bool HasExpansion => ExpansionRom != null;

        /// <summary>Reads <c>$C800-$CFFF</c> while the card has it. Reading there changes nothing on a card.</summary>
        /// <param name="offset">The place in the 2 KB.</param>
        /// <param name="openBus">The byte that is on the bus when nothing answers.</param>
        /// <returns>The byte.</returns>
        byte ReadExpansion(int offset, byte openBus)
        {
            byte[]? rom = ExpansionRom;
            return rom != null && offset < rom.Length ? rom[offset] : openBus;
        }

        /// <summary>The CPU writes to <c>$C800-$CFFF</c> while the card has it.</summary>
        /// <param name="offset">The place in the 2 KB.</param>
        /// <param name="value">The byte.</param>
        void WriteExpansion(int offset, byte value) { }

        /// <summary>The power is switched on. <see cref="Reset"/> follows.</summary>
        void PowerOn() { }

        /// <summary>The RESET line of the slots.</summary>
        void Reset();
    }
}
