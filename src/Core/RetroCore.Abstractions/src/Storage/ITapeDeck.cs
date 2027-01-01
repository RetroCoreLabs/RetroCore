//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Abstractions.Storage
{
    /// <summary>
    /// The tape counter of a cassette deck: one position that both play and record use.
    /// </summary>
    /// <remarks>
    /// The position is a byte offset into the tape image. Playing reads from it and recording writes at it, and both
    /// move it on. Recording over existing bytes replaces them; recording at the end makes the tape longer.
    /// The keys of the deck, its state and its place in time are in <see cref="ITapeTransport"/>.
    /// </remarks>
    public interface ITapeDeck
    {
        /// <summary>
        /// The tape position as a byte offset into the image. Setting it clamps the value to 0 through
        /// <see cref="Length"/>.
        /// </summary>
        long Position { get; set; }

        /// <summary>
        /// The length of the tape image in bytes.
        /// </summary>
        long Length { get; }

        /// <summary>
        /// The tape speed in bits per second, used to show a position as playing time.
        /// </summary>
        int BitsPerSecond { get; }

        /// <summary>
        /// Winds the tape back to position 0.
        /// </summary>
        void Rewind();
    }

    /// <summary>
    /// A machine whose storage slots include cassette decks.
    /// </summary>
    /// <remarks>
    /// A deck can be asked for in two shapes. <see cref="GetTapeTransport"/> gives its keys, state and time, which is
    /// what the storage window and the <c>tape.*</c> commands use. <see cref="GetTapeDeck"/> gives its counter in
    /// bytes, for a deck whose tape is a row of bytes; a deck of pulses or of recorded sound gives null there.
    /// </remarks>
    public interface ITapeDeckMachine
    {
        /// <summary>
        /// Returns the deck behind a storage slot unit.
        /// </summary>
        /// <param name="slotId">
        /// The slot id, as in <see cref="StorageSlotDescriptor.SlotId"/>.
        /// </param>
        /// <param name="unit">
        /// The unit within the slot.
        /// </param>
        /// <returns>
        /// The deck, or null when that slot unit is not a cassette deck.
        /// </returns>
        ITapeDeck? GetTapeDeck(string slotId, int unit);

        /// <summary>
        /// Returns the keys, the state and the time counter of the deck behind a storage slot unit.
        /// </summary>
        /// <remarks>
        /// Without an answer of its own a machine gives the deck of <see cref="GetTapeDeck"/> when that deck has the
        /// keys. A machine whose deck has no byte counter writes this method itself.
        /// </remarks>
        /// <param name="slotId">
        /// The slot id, as in <see cref="StorageSlotDescriptor.SlotId"/>.
        /// </param>
        /// <param name="unit">
        /// The unit within the slot.
        /// </param>
        /// <returns>
        /// The deck, or null when that slot unit is not a cassette deck or its deck has no keys.
        /// </returns>
        ITapeTransport? GetTapeTransport(string slotId, int unit) => GetTapeDeck(slotId, unit) as ITapeTransport;
    }
}
