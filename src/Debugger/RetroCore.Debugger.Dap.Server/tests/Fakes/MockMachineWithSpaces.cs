//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using RetroCore.Debugger.Abstractions;
using RetroCore.Machines.Base;

namespace RetroCore.Debugger.Dap.Server.Tests.Fakes
{
    /// <summary>
    /// A machine that reads, writes and disassembles its own memory for the debugger. It
    /// remembers the last reference it was handed and answers with bytes that say which address
    /// space was asked for.
    /// </summary>
    public sealed class MockMachineWithSpaces : MachineBase, IMachineDebugMemory
    {
        private readonly MockCpu _mockCpu;
        private readonly MockMemoryBus _mockBus;

        /// <summary>The reference of the last read, write or disassembly.</summary>
        public DebugMemoryReference LastReference;

        /// <summary>How many reads, writes and disassemblies the machine was handed.</summary>
        public int Calls { get; private set; }

        /// <summary>The bytes of the last write.</summary>
        public byte[] LastWritten { get; private set; } = System.Array.Empty<byte>();

        /// <summary>How many bytes a read reports as unreadable.</summary>
        public int UnreadableToReport { get; set; }

        /// <summary>How many bytes a write takes; -1 takes all.</summary>
        public int WriteLimit { get; set; } = -1;

        private MockMachineWithSpaces(MockMemoryBus bus, MockCpu cpu) : base(bus, cpu)
        {
            _mockBus = bus;
            _mockCpu = cpu;
        }

        /// <summary>Factory — builds a fresh, zeroed machine.</summary>
        public static MockMachineWithSpaces Create()
        {
            MockMemoryBus bus = new MockMemoryBus();
            MockCpu cpu = new MockCpu(bus);
            return new MockMachineWithSpaces(bus, cpu);
        }

        /// <inheritdoc/>
        public byte[] ReadDebugMemory(DebugMemoryReference reference, int byteCount, out int unreadableBytes)
        {
            Calls++;
            LastReference = reference;
            unreadableBytes = UnreadableToReport;
            byte[] data = new byte[byteCount];
            // Every byte: the address space in the high half, the byte's place in the low half.
            for (int i = 0; i < byteCount; i++) data[i] = (byte)(((int)reference.Space << 4) | (i & 0x0F));
            return data;
        }

        /// <inheritdoc/>
        public bool WriteDebugMemory(DebugMemoryReference reference, byte[] data, out int bytesWritten)
        {
            Calls++;
            LastReference = reference;
            LastWritten = data;
            bytesWritten = WriteLimit < 0 ? data.Length : WriteLimit;
            return bytesWritten > 0;
        }

        /// <inheritdoc/>
        public Dictionary<uint, string> DisassembleDebugMemory(DebugMemoryReference reference, int instructionCount)
        {
            Calls++;
            LastReference = reference;
            Dictionary<uint, string> lines = new Dictionary<uint, string>();
            for (int i = 0; i < instructionCount; i++) lines[reference.Address + (uint)i] = "INSTR" + i;
            return lines;
        }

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
