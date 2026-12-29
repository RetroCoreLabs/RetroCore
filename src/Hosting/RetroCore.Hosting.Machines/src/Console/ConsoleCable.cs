//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Threading;
using RetroCore.Abstractions.Machines.Console;

namespace RetroCore.Hosting.Machines.Console
{
    /// <summary>
    /// A serial cable inside the program: it connects a computer's console port to the line of an
    /// emulated terminal, two machines that each run on a thread of their own.
    /// </summary>
    /// <remarks>
    /// <para>The terminal's end is a transport, so the terminal sees an ordinary connection on its line,
    /// the same as one over TCP. The computer's end only listens to and types into the port, as the
    /// text screen does, so a Telnet caller can be on the same port.</para>
    /// <para>Bytes wait in the cable, in order, while the receiving port is full, and one thread
    /// hands them over. What the computer prints also waits until the terminal has its carrier signal:
    /// a terminal throws away what arrives before that, and it needs some seconds to start.</para>
    /// </remarks>
    public sealed class ConsoleCable : IConsoleTransport
    {
        /// <summary>
        /// The most bytes that wait for the terminal, the same number as a console port remembers.
        /// When more come the oldest are dropped, as they would have scrolled off the screen.
        /// </summary>
        public const int LongestQueue = 262_144;

        private const int RetryMilliseconds = 1;

        private readonly IMachineConsole _computer;
        private readonly ISerialPort? _terminalLine;
        private readonly object _lock = new object();
        private readonly Queue<byte> _toTerminal = new Queue<byte>();
        private readonly Queue<byte> _toComputer = new Queue<byte>();
        private readonly AutoResetEvent _wake = new AutoResetEvent(false);
        private readonly ConsoleByteOutput _fromComputer;
        private readonly ConsoleBytesOutput _manyFromComputer;
        private readonly ConsoleByteOutput _fromTerminal;
        private readonly ConsoleBytesOutput _manyFromTerminal;

        private IMachineConsole? _terminal;
        private Thread? _thread;
        private volatile bool _stop;
        private ConsoleTransportState _state = ConsoleTransportState.Idle;

        /// <summary>Makes a cable from a computer's port; <see cref="Attach"/> plugs in the terminal.</summary>
        /// <param name="computer">The computer's console port.</param>
        /// <param name="terminalLine">
        /// The terminal's line with its modem signals, to see when the carrier is there; null when the
        /// line has none, and nothing is then held back.
        /// </param>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="computer"/> is null.</exception>
        public ConsoleCable(IMachineConsole computer, ISerialPort? terminalLine)
        {
            _computer = computer ?? throw new ArgumentNullException(nameof(computer));
            _terminalLine = terminalLine;
            _fromComputer = OnComputerByte;
            _manyFromComputer = OnComputerBytes;
            _fromTerminal = OnTerminalByte;
            _manyFromTerminal = OnTerminalBytes;
        }

        /// <inheritdoc/>
        public string Name => "cable:" + _computer.Name;

        /// <inheritdoc/>
        public ConsoleTransportState State => _state;

        /// <inheritdoc/>
        public event ConsoleTransportStateChanged? OnStateChanged;

        /// <summary>Plugs in the terminal. What the computer has printed so far is sent first.</summary>
        /// <param name="console">The terminal's line.</param>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="console"/> is null.</exception>
        /// <remarks>Call it while the computer stands still, so nothing it prints is sent twice or missed.</remarks>
        public void Attach(IMachineConsole console)
        {
            if (console == null) throw new ArgumentNullException(nameof(console));
            if (ReferenceEquals(console, _terminal)) return;
            if (_terminal != null) Detach();

            _terminal = console;
            _stop = false;

            if (_computer is IConsoleHistory history && history.HistoryCount > 0) history.ReplayHistory(_fromComputer);
            _computer.OnByteOutput += _fromComputer;
            _computer.OnBytesOutput += _manyFromComputer;
            console.OnByteOutput += _fromTerminal;
            console.OnBytesOutput += _manyFromTerminal;

            _thread = new Thread(Carry) { IsBackground = true, Name = "RetroCore-ConsoleCable" };
            _thread.Start();
            SetState(ConsoleTransportState.Open);
        }

        /// <summary>Takes the cable out of both ports. Bytes still in it are lost.</summary>
        public void Detach()
        {
            IMachineConsole? terminal = _terminal;
            if (terminal == null) return;

            _computer.OnByteOutput -= _fromComputer;
            _computer.OnBytesOutput -= _manyFromComputer;
            terminal.OnByteOutput -= _fromTerminal;
            terminal.OnBytesOutput -= _manyFromTerminal;
            _terminal = null;

            _stop = true;
            _wake.Set();
            _thread?.Join();
            _thread = null;
            lock (_lock)
            {
                _toTerminal.Clear();
                _toComputer.Clear();
            }

            SetState(ConsoleTransportState.Closed);
        }

        private void OnComputerByte(byte value)
        {
            // On a 7-bit line (ConsoleLineFormat) the terminal does not show the parity bit.
            Put(_toTerminal, ConsoleLineFormats.Of(_computer).ToTerminal(value));
        }

        private void OnComputerBytes(ReadOnlySpan<byte> data)
        {
            for (int i = 0; i < data.Length; i++) OnComputerByte(data[i]);
        }

        private void OnTerminalByte(byte value)
        {
            Put(_toComputer, ConsoleLineFormats.Of(_computer).FromTerminal(value));
        }

        private void OnTerminalBytes(ReadOnlySpan<byte> data)
        {
            for (int i = 0; i < data.Length; i++) OnTerminalByte(data[i]);
        }

        private void Put(Queue<byte> queue, byte value)
        {
            lock (_lock)
            {
                if (queue.Count == LongestQueue) queue.Dequeue();
                queue.Enqueue(value);
            }
            _wake.Set();
        }

        // The cable's own thread. The ports take bytes from any thread.
        private void Carry()
        {
            IMachineConsole? terminal = _terminal;
            int heldForTerminal = -1;
            int heldForComputer = -1;
            while (!_stop && terminal != null)
            {
                bool waiting = false;
                if (_terminalLine == null || _terminalLine.GetSignal(ConsoleSignal.Dcd)) waiting = !Deliver(_toTerminal, ref heldForTerminal, terminal);
                else lock (_lock) waiting = _toTerminal.Count > 0;
                if (!Deliver(_toComputer, ref heldForComputer, _computer)) waiting = true;

                // A port that is full, or a line without carrier, tells nobody when that ends.
                if (waiting) _wake.WaitOne(RetryMilliseconds);
                else _wake.WaitOne();
            }
        }

        // True when the queue is empty, false when the port took no more. The byte the port did not
        // take stays in held. The port is called outside the lock: it may have locks of its own.
        private bool Deliver(Queue<byte> queue, ref int held, IMachineConsole port)
        {
            while (!_stop)
            {
                if (held < 0)
                {
                    lock (_lock)
                    {
                        if (queue.Count == 0) return true;
                        held = queue.Dequeue();
                    }
                }

                if (!port.TryWriteByte((byte)held)) return false;
                held = -1;
            }
            return true;
        }

        private void SetState(ConsoleTransportState next)
        {
            if (_state == next) return;
            _state = next;
            OnStateChanged?.Invoke(next, string.Empty);
        }
    }
}
