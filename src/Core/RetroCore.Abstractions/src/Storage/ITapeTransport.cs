//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Abstractions.Storage
{
    /// <summary>
    /// The keys, the state and the time counter of a cassette deck: what one row of the storage window and the
    /// <c>tape.*</c> commands work, the same for every machine with a cassette.
    /// </summary>
    /// <remarks>
    /// <para><b>Why a second interface beside ITapeDeck</b></para>
    /// <see cref="ITapeDeck"/> counts in bytes of the tape file and has one key, rewind. Play, stop, record, a state
    /// and a time were not put into it with ready-made answers, because a deck that never wrote them would then show
    /// keys that do nothing and a state that is a guess. A deck has the keys only when its class says so by taking
    /// this interface. <see cref="ITapeDeck"/> stays as it was for a deck whose tape is a row of bytes; a tape of
    /// pulses or of recorded sound has no honest byte count and takes only this interface.
    /// <para><b>What a deck cannot do, it says</b></para>
    ///  - No recorder, or a tape that cannot be written: <see cref="RecordMode"/> is
    ///    <see cref="TapeRecordMode.None"/> and <see cref="Record"/> does nothing.
    ///  - No names on the tape: <see cref="BlockCount"/> is 0 and <see cref="CurrentBlockName"/> is empty.
    ///  - No motor line from the computer: <see cref="MotorControlled"/> is false, and the deck never gives
    ///    <see cref="TapeDeckState.Waiting"/>.
    /// <para><b>The keys</b></para>
    /// The keys are those of a cassette recorder. <see cref="Play"/> and <see cref="Record"/> stay down until
    /// <see cref="Stop"/>. On a machine that switches the motor of its recorder, a key that is down does not move the
    /// tape by itself: the tape runs while the key is down and the motor is on, and the state says which of the two
    /// is missing. On a machine with no motor line the tape runs from the moment the key goes down.
    /// <see cref="Rewind"/>, <see cref="WindToEnd"/>, <see cref="SeekSeconds"/> and <see cref="SeekBlock"/> move the
    /// tape and leave the keys as they are: a tape that played goes on playing from the new place.
    /// <para><b>Time</b></para>
    /// The place and the length are in seconds of tape at the speed of the real machine. The time of a tape moves
    /// with the time of the machine, not with the clock on the wall.
    /// <para><b>Threads</b></para>
    /// There is no change notice: the window asks twice a second. <see cref="State"/>,
    /// <see cref="PositionSeconds"/>, <see cref="LengthSeconds"/>, <see cref="CurrentBlockName"/>,
    /// <see cref="MotorControlled"/>, <see cref="RecordMode"/> and <see cref="Note"/> only read plain values and may
    /// be asked from any thread while the machine runs; what they give may be one step old. Every other member
    /// changes the deck, or reads its list of blocks, and is called on the machine's thread or while the machine
    /// stands still.
    /// </remarks>
    public interface ITapeTransport
    {
        /// <summary>
        /// Gets what the deck is doing now.
        /// </summary>
        TapeDeckState State { get; }

        /// <summary>
        /// Gets a value indicating whether the computer switches the motor of this deck. When true, a key that is
        /// down moves the tape only while the computer has the motor on.
        /// </summary>
        bool MotorControlled { get; }

        /// <summary>
        /// Gets where the tape stands, in seconds of tape from its start.
        /// </summary>
        double PositionSeconds { get; }

        /// <summary>
        /// Gets how long the tape is, in seconds. 0 with no tape in the deck. A tape that is being recorded gets
        /// longer.
        /// </summary>
        double LengthSeconds { get; }

        /// <summary>
        /// Gets the name of the named place the tape is in or has last passed; empty when the tape has no names or
        /// stands before the first of them.
        /// </summary>
        string CurrentBlockName { get; }

        /// <summary>
        /// Gets how the deck comes to record, now, with the tape that is in it.
        /// </summary>
        TapeRecordMode RecordMode { get; }

        /// <summary>
        /// Gets one or two sentences in plain words that the deck wants shown with its state: where a recording goes,
        /// why the tape stopped, what to press next. Empty when there is nothing to say.
        /// </summary>
        string Note { get; }

        /// <summary>
        /// Gets the number of named places on the tape; 0 when the tape has none or the deck does not read names.
        /// </summary>
        int BlockCount { get; }

        /// <summary>
        /// Presses the play key. With no tape in the deck nothing happens.
        /// </summary>
        void Play();

        /// <summary>
        /// Presses the stop key: the play key and the record key come up and the tape stands still where it is.
        /// </summary>
        void Stop();

        /// <summary>
        /// Presses the record key. Does nothing unless <see cref="RecordMode"/> is <see cref="TapeRecordMode.Key"/>.
        /// </summary>
        void Record();

        /// <summary>
        /// Winds the tape back to its start.
        /// </summary>
        void Rewind();

        /// <summary>
        /// Winds the tape to its end.
        /// </summary>
        void WindToEnd();

        /// <summary>
        /// Moves the tape to a time.
        /// </summary>
        /// <param name="seconds">
        /// Seconds of tape from the start. A value below 0 is taken as 0, a value past the end as the end. A deck
        /// whose tape only loads from the start of a block goes to the start of the block at that time, and says so
        /// in its own remarks.
        /// </param>
        void SeekSeconds(double seconds);

        /// <summary>
        /// Gives one named place of the tape.
        /// </summary>
        /// <param name="index">
        /// Its number, 0 to <see cref="BlockCount"/> - 1, in the order of the tape.
        /// </param>
        /// <returns>
        /// Its name and where it starts.
        /// </returns>
        /// <exception cref="System.ArgumentOutOfRangeException">
        /// <paramref name="index"/> is not a number of a named place.
        /// </exception>
        TapeBlockInfo GetBlock(int index);

        /// <summary>
        /// Moves the tape to the start of a named place.
        /// </summary>
        /// <param name="index">
        /// Its number, 0 to <see cref="BlockCount"/> - 1.
        /// </param>
        /// <exception cref="System.ArgumentOutOfRangeException">
        /// <paramref name="index"/> is not a number of a named place.
        /// </exception>
        void SeekBlock(int index);
    }
}
