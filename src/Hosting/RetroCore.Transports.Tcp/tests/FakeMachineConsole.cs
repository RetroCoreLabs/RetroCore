//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Text;
using RetroCore.Abstractions.Machines.Console;

namespace RetroCore.Transports.Tcp.Tests
{
    /// <summary>
    /// Minimal in-memory <see cref="IMachineConsole"/> for transport unit
    /// tests. Records bytes written by the host side (<see cref="TryWriteByte"/>),
    /// re-emits bytes for the machine side via <see cref="EmitFromMachine"/>.
    /// </summary>
    internal sealed class FakeMachineConsole : IMachineConsole, IConsoleLineFormat
    {
        private readonly List<byte> _hostToMachine = new List<byte>();
        private readonly string _name;
        private int _tries;

        public FakeMachineConsole(string name = "fake")
        {
            _name = name;
        }

        public string Name => _name;

        public ConsoleKind Kind => ConsoleKind.Teletype;

        public int? BaudRate => 9600;

        public Encoding Encoding => Encoding.UTF8;

        public bool CanAcceptInput => true;

        public int PendingInputCount => _hostToMachine.Count;

        public int PendingOutputCount => 0;

        public event ConsoleByteOutput? OnByteOutput;

        public event ConsoleBytesOutput? OnBytesOutput;

        /// <summary>
        /// When above zero, every try whose number is a multiple of this is refused, as a machine
        /// whose input is full refuses a byte. Zero (the default) takes every byte.
        /// </summary>
        /// <summary>
        /// The terminal format the port says its line expects; 8N1 unless a test sets it.
        /// </summary>
        public ConsoleLineFormat LineFormat { get; set; } = ConsoleLineFormat.EightNone;

        public int RefuseEveryNthTry { get; set; }

        /// <summary>
        /// How many tries were refused.
        /// </summary>
        public int RefusedTries { get; private set; }

        public bool TryWriteByte(byte b)
        {
            _tries++;
            if (RefuseEveryNthTry > 0 && (_tries % RefuseEveryNthTry) == 0)
            {
                RefusedTries++;
                return false;
            }
            _hostToMachine.Add(b);
            return true;
        }

        public bool TryWriteBytes(ReadOnlySpan<byte> data)
        {
            for (int i = 0; i < data.Length; i++)
            {
                _hostToMachine.Add(data[i]);
            }
            return true;
        }

        /// <summary>Simulate the emulated chip emitting one byte.</summary>
        public void EmitFromMachine(byte b)
        {
            OnByteOutput?.Invoke(b);
        }

        /// <summary>Simulate a multi-byte burst from the machine.</summary>
        public void EmitFromMachine(ReadOnlySpan<byte> data)
        {
            OnBytesOutput?.Invoke(data);
        }

        /// <summary>Diagnostic: bytes the host wrote toward the machine.</summary>
        public IReadOnlyList<byte> HostWriteLog => _hostToMachine;
    }
}
