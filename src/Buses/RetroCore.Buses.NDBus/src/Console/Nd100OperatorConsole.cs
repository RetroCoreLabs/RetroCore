//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Text;
using RetroCore.Abstractions.Machines.Console;
using RetroCore.Machines.Base.Console;

namespace RetroCore.Buses.NDBus
{
    /// <summary>
    /// What a machine gives the operator console port so typed characters reach it: the
    /// keyboard side of the screen the old machine base class owned. The ND-100 machine and
    /// the stand-alone ND-500 machine both have it.
    /// </summary>
    public interface INdOperatorKeyboard
    {
        /// <summary>Takes one character typed at the operator's terminal.</summary>
        /// <param name="out_char">The character as the host sent it.</param>
        void SerialDataOutput(char out_char);
    }

    /// <summary>
    /// The ND-100's operator console as a console port of this repository: the place a host
    /// window, a terminal program or a network line attaches to.
    /// </summary>
    /// <remarks>
    /// <para>Written new for the move from the old repository. The old machine base class owned
    /// a text screen and wrote the console's characters straight onto it; keys typed in that
    /// window went straight into the machine. This repository has no such screen in the machine:
    /// a machine hands out a port (<see cref="IMachineConsole"/>), and the host puts a screen or
    /// a line on it (docs: Core/RetroCore.Abstractions/src/docs/console-architecture.md).</para>
    ///
    /// <para>Out: the machine gives each character it shows on the operator's screen to
    /// <see cref="Emit"/> - already without the parity bit and already changed to the letter of
    /// the chosen national character set, as the old screen got it. It goes out as UTF-8
    /// (one byte for every character but the national letters).</para>
    ///
    /// <para>In: bytes written to the port wait in a ring and are typed into the machine when
    /// the machine thread asks (<see cref="DeliverQueuedInput"/>), through the same method the
    /// old window keyboard used (<see cref="INdOperatorKeyboard.SerialDataOutput"/>), which adds the
    /// parity bit SINTRAN wants.</para>
    /// </remarks>
    public sealed class Nd100OperatorConsole : IMachineConsole, IConsoleInputActivity, IQueuedInputConsole
    {
        private readonly INdOperatorKeyboard _machine;

        // Host -> machine hand-off. Written by whoever calls TryWriteByte (any thread), read only
        // by DeliverQueuedInput on the machine thread. Its output side is unused.
        private readonly MachineConsole _inbound;

        /// <summary>Creates the operator console port of one ND-100 machine.</summary>
        /// <param name="machine">The machine the port belongs to.</param>
        public Nd100OperatorConsole(INdOperatorKeyboard machine)
        {
            _machine = machine ?? throw new ArgumentNullException(nameof(machine));
            _inbound = new MachineConsole("console", ConsoleKind.Serial, null, MachineConsole.DefaultBufferSize, Encoding.UTF8);
        }

        /// <inheritdoc/>
        public string Name => "console";

        /// <inheritdoc/>
        public ConsoleKind Kind => ConsoleKind.Serial;

        /// <inheritdoc/>
        public int? BaudRate => null;

        /// <inheritdoc/>
        public Encoding Encoding => Encoding.UTF8;

        /// <inheritdoc/>
        public bool CanAcceptInput => _inbound.CanAcceptInput;

        /// <inheritdoc/>
        public int PendingInputCount => _inbound.PendingInputCount;

        /// <inheritdoc/>
        public int PendingOutputCount => 0;

        /// <inheritdoc/>
        public event ConsoleByteOutput? OnByteOutput;

        /// <inheritdoc/>
        public event ConsoleByteInput? OnByteInput
        {
            add { _inbound.OnByteInput += value; }
            remove { _inbound.OnByteInput -= value; }
        }

        /// <inheritdoc/>
        public event ConsoleBytesOutput? OnBytesOutput
        {
            add { /* never raised: the console shows one character at a time */ }
            remove { /* never raised */ }
        }

        /// <summary>True when something is attached that takes the console's output.</summary>
        public bool HasListener => OnByteOutput != null;

        /// <inheritdoc/>
        public bool TryWriteByte(byte b)
        {
            return _inbound.TryWriteByte(b);
        }

        /// <inheritdoc/>
        public bool TryWriteBytes(ReadOnlySpan<byte> data)
        {
            return _inbound.TryWriteBytes(data);
        }

        /// <summary>
        /// Sends one character of console output to whatever is attached.
        /// </summary>
        /// <param name="c">The character as the operator's screen is to show it.</param>
        /// <returns>
        /// <see langword="false"/> when nothing is attached, so that the caller can do what the
        /// old code did without a screen.
        /// </returns>
        public bool Emit(char c)
        {
            ConsoleByteOutput? handler = OnByteOutput;
            if (handler == null) return false;

            if (c < 0x80)
            {
                handler((byte)c);
                return true;
            }

            Span<char> one = stackalloc char[1];
            one[0] = c;
            Span<byte> bytes = stackalloc byte[4];
            int n = Encoding.UTF8.GetBytes(one, bytes);
            for (int i = 0; i < n; i++) handler(bytes[i]);
            return true;
        }

        /// <inheritdoc/>
        public int DeliverQueuedInput()
        {
            int delivered = 0;
            while (_inbound.TryDequeueInput(out byte b))
            {
                _machine.SerialDataOutput((char)b);
                delivered++;
            }
            return delivered;
        }
    }
}
