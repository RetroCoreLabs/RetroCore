//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Abstractions.Chips
{
    /// <summary>
    /// One byte on a MIDI line.
    /// </summary>
    /// <param name="value">
    /// The byte, as it went over the wire (status or data; the line carries no framing beyond it).
    /// </param>
    public delegate void MidiByteHandler(byte value);

    /// <summary>
    /// A chip or card with a MIDI port: a MIDI OUT line the guest sends bytes on, and a MIDI IN
    /// line bytes arrive on.
    /// </summary>
    /// <remarks>
    /// <para>Shared by every machine: the chip says only which bytes it sent and takes the bytes
    /// that arrive; the host decides where its MIDI OUT goes (a host MIDI device, or nowhere) and
    /// what feeds its MIDI IN. A host finds the ports of the running machine through
    /// <see cref="IAudioPortsMachine"/> or by finding chips on the bus that implement this.</para>
    /// <para>The bytes are the raw MIDI stream (MIDI 1.0 Detailed Specification, 31.25 kbaud,
    /// one start bit, eight data bits, one stop bit): running status, real-time bytes between the
    /// bytes of another message and system exclusive data all come through as the guest sent
    /// them. Making whole messages out of them is the host's job.</para>
    /// <para>Added 2026-11-19 for the Sound Blaster 2.0's MIDI port (Nuget/TODO.md item 4).</para>
    /// </remarks>
    public interface IMidiPort
    {
        /// <summary>
        /// Raised on the machine's own thread for each byte the chip has sent on MIDI OUT, at the
        /// point in the machine's time the byte has been sent.
        /// </summary>
        event MidiByteHandler? MidiByteSent;

        /// <summary>
        /// Gets a short name for the port, for lists a person reads (for example
        /// "Sound Blaster 2.0 MIDI").
        /// </summary>
        string MidiPortName { get; }

        /// <summary>
        /// A byte arriving on MIDI IN. The chip takes it in at the line's own rate, after any
        /// bytes still arriving.
        /// </summary>
        /// <param name="value">
        /// The byte.
        /// </param>
        void MidiIn(byte value);
    }
}
