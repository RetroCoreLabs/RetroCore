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
    /// A machine whose storage slots include cassette decks with a tape counter.
    /// </summary>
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
    }
}
