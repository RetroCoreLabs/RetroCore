//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Chips;

namespace RetroCore.Chips.Creative
{
    /// <summary>
    /// What the DSP's 8051 reaches with MOVX: the two one-byte mailboxes between the 8051 and the
    /// PC, on the 8051's external data space.
    /// </summary>
    /// <remarks>
    /// <para>The 8051's port 0 (the DD bus) meets two 74LS374 latches (SnarkBarker board file, U18
    /// and U19). A MOVX read pulses RD (P3.7, DSP_READ#), which opens U18, the byte the PC wrote;
    /// the same line clears the DAV_DSP flag (U22 pin 13). A MOVX write pulses WR (P3.6,
    /// DSP_WRITE#), which clocks the byte into U19 for the PC and sets DAV_PC (U22 pin 4).
    /// Sb202Spec.md, "DAV_PC" and "DAV_DSP", says the same.</para>
    /// <para>No address line takes part (no decoder sits on P0 or P2), so every address of the
    /// 64 KB space reaches the same two latches. The DSP 2.02 program only uses MOVX @R0.</para>
    /// </remarks>
    // U18 and U19, two 74LS374, are the latches of the Snark Barker, Eric Schlaepfer's copy of the Sound Blaster 1.0 (its
    // parts list, SnarkBarker.csv, and the block "Bidirectional DSP bus latch" of its schematic). No schematic of the Sound
    // Blaster 2.0 was found, so which chips hold the two bytes on that card is not known: no part number, maker or year is
    // stated.
    [Chip(0,
        Name = "DSP mailbox latches",
        Description = "The two one-byte latches through which the PC and the 8051 of the Sound Blaster DSP hand each other bytes.")]
    public sealed class SoundBlaster20DspMailboxes : IMemoryDevice
    {
        // ── Fields ──

        private readonly SoundBlaster20 _card;

        // ── Constructors ──

        /// <summary>
        /// Builds the mailboxes of one card.
        /// </summary>
        /// <param name="card">
        /// The card whose latches and flags they are.
        /// </param>
        public SoundBlaster20DspMailboxes(SoundBlaster20 card)
        {
            _card = card;
        }

        // ── Properties ──

        /// <inheritdoc/>
        public string Name => "Sound Blaster DSP mailboxes";

        /// <inheritdoc/>
        public string ChipType => nameof(SoundBlaster20DspMailboxes);

        /// <inheritdoc/>
        public bool IsEnabled { get; set; } = true;

        /// <inheritdoc/>
        public uint StartAddress => 0x0000;

        /// <inheritdoc/>
        public uint EndAddress => 0xFFFF;

        /// <inheritdoc/>
        public uint Size => 0x10000;

        /// <inheritdoc/>
        public ushort MemoryType { get; set; }

        // ── Public methods ──

        /// <inheritdoc/>
        public bool IsMappedAddress(uint address) => address <= 0xFFFF;

        /// <inheritdoc/>
        /// <remarks>
        /// A MOVX read: the byte from the PC, and DAV_DSP goes low.
        /// </remarks>
        public byte ReadByte(uint address) => _card.DspReadsMailbox();

        /// <inheritdoc/>
        /// <remarks>
        /// The debugger's view: the byte waiting for the 8051, with no flag changed.
        /// </remarks>
        public byte PeekByte(uint address) => _card.ToDspLatch;

        /// <inheritdoc/>
        /// <remarks>
        /// A MOVX write: the byte goes to the PC's mailbox and DAV_PC goes high.
        /// </remarks>
        public void WriteByte(uint address, byte value) => _card.DspWritesMailbox(value);

        /// <inheritdoc/>
        /// <remarks>
        /// The latches keep their bytes; the card's reset handles the flags.
        /// </remarks>
        public void Reset()
        {
        }
    }
}
