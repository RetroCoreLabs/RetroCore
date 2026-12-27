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
using RetroCore.Machines.Base;

namespace RetroCore.Debugger.Dap.Server.Tests.Fakes
{
    /// <summary>
    /// A console port for tests: remembers every byte typed at it (up to <see cref="Capacity"/>)
    /// and prints what the test tells it to.
    /// </summary>
    public sealed class RecordingConsole : IMachineConsole
    {
        /// <summary>The bytes typed at the console, in order.</summary>
        public List<byte> Typed { get; } = new List<byte>();

        /// <summary>How many typed bytes the console takes before it refuses more.</summary>
        public int Capacity { get; set; } = int.MaxValue;

        /// <summary>How many listeners the output has.</summary>
        public int OutputListeners => OnByteOutput == null ? 0 : OnByteOutput.GetInvocationList().Length;

        /// <inheritdoc/>
        public string Name => "console";

        /// <inheritdoc/>
        public ConsoleKind Kind => ConsoleKind.Serial;

        /// <inheritdoc/>
        public int? BaudRate => null;

        /// <inheritdoc/>
        public Encoding Encoding => Encoding.ASCII;

        /// <inheritdoc/>
        public bool CanAcceptInput => Typed.Count < Capacity;

        /// <inheritdoc/>
        public int PendingInputCount => Typed.Count;

        /// <inheritdoc/>
        public int PendingOutputCount => 0;

        /// <inheritdoc/>
        public event ConsoleByteOutput? OnByteOutput;

        /// <inheritdoc/>
        public event ConsoleBytesOutput? OnBytesOutput
        {
            add { }
            remove { }
        }

        /// <inheritdoc/>
        public bool TryWriteByte(byte b)
        {
            if (Typed.Count >= Capacity) return false;
            Typed.Add(b);
            return true;
        }

        /// <inheritdoc/>
        public bool TryWriteBytes(ReadOnlySpan<byte> data)
        {
            if (Typed.Count + data.Length > Capacity) return false;
            for (int i = 0; i < data.Length; i++) Typed.Add(data[i]);
            return true;
        }

        /// <summary>The machine prints <paramref name="text"/> on the console.</summary>
        /// <param name="text">The text; one byte per character.</param>
        public void Print(string text)
        {
            ConsoleByteOutput? handler = OnByteOutput;
            if (handler == null) return;
            for (int i = 0; i < text.Length; i++) handler((byte)text[i]);
        }
    }

    /// <summary>A machine with one console port (<see cref="RecordingConsole"/>).</summary>
    public sealed class MockMachineWithConsole : MachineBase, IConsoleHost
    {
        private readonly MockCpu _mockCpu;
        private readonly MockMemoryBus _mockBus;
        private readonly IMachineConsole[] _consoles;

        /// <summary>The console port.</summary>
        public RecordingConsole Port { get; } = new RecordingConsole();

        private MockMachineWithConsole(MockMemoryBus bus, MockCpu cpu) : base(bus, cpu)
        {
            _mockBus = bus;
            _mockCpu = cpu;
            _consoles = new IMachineConsole[] { Port };
        }

        /// <summary>Factory — builds a fresh, zeroed machine.</summary>
        public static MockMachineWithConsole Create()
        {
            MockMemoryBus bus = new MockMemoryBus();
            MockCpu cpu = new MockCpu(bus);
            return new MockMachineWithConsole(bus, cpu);
        }

        /// <inheritdoc/>
        public IMachineConsole PrimaryConsole => Port;

        /// <inheritdoc/>
        public IReadOnlyList<IMachineConsole> Consoles => _consoles;

        /// <inheritdoc/>
        public override void Reset()
        {
            _mockCpu.Reset();
            _mockBus.Reset();
        }

        /// <inheritdoc/>
        public override long Run(int maxInstructions) => 0;
    }
}
