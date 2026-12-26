//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;

namespace RetroCore.Hosting.Abstractions
{
    /// <summary>
    /// Takes a block of sound a host recording device has captured.
    /// </summary>
    /// <remarks>
    /// Called on the device's own real-time thread: the handler must not block and must not
    /// keep <paramref name="mono"/>, which the device fills again for the next block.
    /// </remarks>
    /// <param name="mono">
    /// The samples, one channel, -1 to +1 of the device's full scale.
    /// </param>
    /// <param name="count">
    /// How many samples of <paramref name="mono"/> are new.
    /// </param>
    public delegate void AudioCaptureCallback(float[] mono, int count);

    /// <summary>
    /// One open host recording device (a microphone or line input).
    /// </summary>
    public interface IAudioInputDevice : IDisposable
    {
        /// <summary>
        /// Gets the rate the device records at, in Hz.
        /// </summary>
        int SampleRate { get; }

        /// <summary>
        /// Gets a value indicating whether the device is recording.
        /// </summary>
        bool IsRunning { get; }

        /// <summary>
        /// Gets why the device stopped or could not start, or null.
        /// </summary>
        string? LastError { get; }

        /// <summary>
        /// Starts recording; each captured block goes to <paramref name="callback"/>.
        /// </summary>
        /// <param name="callback">
        /// Takes the blocks, on the device's thread.
        /// </param>
        void Start(AudioCaptureCallback callback);

        /// <summary>
        /// Stops recording. Safe to call when stopped.
        /// </summary>
        void Stop();
    }

    /// <summary>
    /// The host's recording devices: what there is and opening one. Each host supplies its own
    /// (the desktop app through PortAudio, retrocore-cli through SDL).
    /// </summary>
    public interface IHostAudioInputs
    {
        /// <summary>
        /// Gets why this host can record nothing, in words a person can act on, or null when it
        /// can.
        /// </summary>
        string? Unavailable { get; }

        /// <summary>
        /// The names of the recording devices the host has now.
        /// </summary>
        /// <returns>
        /// The names, as a person picks them; empty when there are none.
        /// </returns>
        IReadOnlyList<string> DeviceNames();

        /// <summary>
        /// Opens a recording device by its name, without starting it.
        /// </summary>
        /// <param name="name">
        /// A name from <see cref="DeviceNames"/>.
        /// </param>
        /// <param name="device">
        /// The device, or null.
        /// </param>
        /// <param name="problem">
        /// Why it could not be opened, or null.
        /// </param>
        /// <returns>
        /// True when the device was opened.
        /// </returns>
        bool TryOpen(string name, out IAudioInputDevice? device, out string? problem);
    }

    /// <summary>
    /// One open host MIDI output device. It takes whole MIDI messages: the bytes a guest sends one
    /// at a time are put together first (running status and real-time bytes sorted out), because
    /// host MIDI services take messages, not single bytes.
    /// </summary>
    public interface IMidiOutputDevice : IDisposable
    {
        /// <summary>
        /// Gets the device's name.
        /// </summary>
        string Name { get; }

        /// <summary>
        /// Sends one message of one to three bytes.
        /// </summary>
        /// <param name="status">
        /// The status byte.
        /// </param>
        /// <param name="data1">
        /// The first data byte (0 when the message has none).
        /// </param>
        /// <param name="data2">
        /// The second data byte (0 when the message has fewer).
        /// </param>
        /// <param name="length">
        /// How many bytes the message has, 1 to 3.
        /// </param>
        void SendShort(byte status, byte data1, byte data2, int length);

        /// <summary>
        /// Sends system exclusive bytes as they came (from F0h; an F7h ends it when the guest sent
        /// one).
        /// </summary>
        /// <param name="data">
        /// The bytes.
        /// </param>
        /// <param name="count">
        /// How many bytes of <paramref name="data"/> to send.
        /// </param>
        void SendSystemExclusive(byte[] data, int count);
    }

    /// <summary>
    /// The host's MIDI output devices: what there is and opening one.
    /// </summary>
    public interface IHostMidiOutputs
    {
        /// <summary>
        /// Gets why this host can send MIDI nowhere, in words a person can act on, or null when
        /// it can.
        /// </summary>
        string? Unavailable { get; }

        /// <summary>
        /// The names of the MIDI output devices the host has now.
        /// </summary>
        /// <returns>
        /// The names, as a person picks them; empty when there are none.
        /// </returns>
        IReadOnlyList<string> DeviceNames();

        /// <summary>
        /// Opens a MIDI output device by its name.
        /// </summary>
        /// <param name="name">
        /// A name from <see cref="DeviceNames"/>.
        /// </param>
        /// <param name="device">
        /// The device, or null.
        /// </param>
        /// <param name="problem">
        /// Why it could not be opened, or null.
        /// </param>
        /// <returns>
        /// True when the device was opened.
        /// </returns>
        bool TryOpen(string name, out IMidiOutputDevice? device, out string? problem);
    }
}
