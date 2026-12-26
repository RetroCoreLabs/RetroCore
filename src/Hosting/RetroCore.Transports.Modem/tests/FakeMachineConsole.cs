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

namespace RetroCore.Transports.Modem.Tests
{
    /// <summary>
    /// Minimal thread-safe <see cref="IMachineConsole"/> stand-in for
    /// modem-transport tests. The host side (modem) writes bytes via
    /// <see cref="TryWriteByte"/>; the machine side (test driver)
    /// reads them out of <see cref="HostWriteLog"/>. The test driver
    /// simulates outbound machine bytes via <see cref="EmitFromMachine"/>.
    /// </summary>
    internal sealed class FakeMachineConsole : IMachineConsole
    {
        private readonly object _lock = new object();
        private readonly List<byte> _hostToMachine = new List<byte>();

        public string Name => "fake";
        public ConsoleKind Kind => ConsoleKind.Serial;
        public int? BaudRate => 9600;
        public Encoding Encoding => Encoding.ASCII;
        public bool CanAcceptInput => true;
        public int PendingInputCount { get { lock (_lock) { return _hostToMachine.Count; } } }
        public int PendingOutputCount => 0;

        public event ConsoleByteOutput? OnByteOutput;
        public event ConsoleBytesOutput? OnBytesOutput;

        public bool TryWriteByte(byte b)
        {
            lock (_lock) { _hostToMachine.Add(b); }
            return true;
        }

        public bool TryWriteBytes(ReadOnlySpan<byte> data)
        {
            lock (_lock)
            {
                for (int i = 0; i < data.Length; i++) _hostToMachine.Add(data[i]);
            }
            return true;
        }

        public void EmitFromMachine(byte b)
        {
            OnByteOutput?.Invoke(b);
        }

        public void EmitFromMachine(ReadOnlySpan<byte> data)
        {
            OnBytesOutput?.Invoke(data);
        }

        /// <summary>Type a command line (string + CR) one byte at a time.</summary>
        public void TypeCommand(string command)
        {
            byte[] bytes = Encoding.ASCII.GetBytes(command);
            for (int i = 0; i < bytes.Length; i++) EmitFromMachine(bytes[i]);
            EmitFromMachine(0x0D);
        }

        /// <summary>Snapshot the bytes the host has written so far, as ASCII.</summary>
        public string Snapshot()
        {
            lock (_lock)
            {
                return Encoding.ASCII.GetString(_hostToMachine.ToArray());
            }
        }

        public IReadOnlyList<byte> HostWriteLog
        {
            get { lock (_lock) { return _hostToMachine.ToArray(); } }
        }

        public void Clear()
        {
            lock (_lock) { _hostToMachine.Clear(); }
        }
    }
}
