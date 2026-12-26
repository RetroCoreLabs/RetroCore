//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Abstractions.Chips
{
    /// <summary>
    /// Recorded sound a chip can take in: a stream of mono samples at a fixed rate, read by the
    /// chip as its own time goes on.
    /// </summary>
    /// <remarks>
    /// The host fills it from a recording device (a microphone) on the device's own thread; the
    /// chip reads it on the machine's thread. The machine and the host's sound card do not run
    /// from the same clock, so the chip may find no sample waiting; it then keeps the level it had
    /// (the recording lags), which is a host timing matter and nothing the emulated hardware does.
    /// </remarks>
    public interface IAudioInputSource
    {
        /// <summary>
        /// Gets the rate the samples were recorded at, in Hz.
        /// </summary>
        int SampleRate { get; }

        /// <summary>
        /// Takes the next recorded sample.
        /// </summary>
        /// <param name="sample">
        /// The sample, -1 to +1 (0 is silence) of the recording device's full scale; 0 when none
        /// was waiting.
        /// </param>
        /// <returns>
        /// True when a sample was waiting.
        /// </returns>
        bool TryRead(out float sample);
    }

    /// <summary>
    /// A chip or card with a sound input (a microphone or line input) the host can feed with
    /// recorded sound.
    /// </summary>
    /// <remarks>
    /// <para>Shared by every machine: the chip reads samples from <see cref="AudioInput"/> at the
    /// rate its own hardware samples its input; the host decides which recording device, if any,
    /// fills the source. With no source the input is silent, as a card with nothing plugged in.</para>
    /// <para>Added 2026-11-19 for the Sound Blaster 2.0's microphone input (Nuget/TODO.md item 4).</para>
    /// </remarks>
    public interface IAudioInputPort
    {
        /// <summary>
        /// Gets a short name for the input, for lists a person reads (for example
        /// "Sound Blaster 2.0 microphone").
        /// </summary>
        string AudioInputName { get; }

        /// <summary>
        /// Gets or sets where the input's recorded sound comes from; null for nothing plugged in
        /// (silence).
        /// </summary>
        IAudioInputSource? AudioInput { get; set; }
    }

    /// <summary>
    /// A machine that lists the MIDI ports and sound inputs of its chips and cards, so a host can
    /// connect them to host devices.
    /// </summary>
    /// <remarks>
    /// A machine whose cards can change (an ISA machine) lists the ones fitted now. A host also
    /// finds chips on the machine's bus that implement <see cref="IMidiPort"/> or
    /// <see cref="IAudioInputPort"/>, so a machine whose chips are all on its bus does not need
    /// this.
    /// </remarks>
    public interface IAudioPortsMachine
    {
        /// <summary>
        /// Gets the MIDI ports fitted now, in the order a person would number them.
        /// </summary>
        System.Collections.Generic.IReadOnlyList<IMidiPort> MidiPorts { get; }

        /// <summary>
        /// Gets the sound inputs fitted now, in the order a person would number them.
        /// </summary>
        System.Collections.Generic.IReadOnlyList<IAudioInputPort> AudioInputPorts { get; }
    }
}
