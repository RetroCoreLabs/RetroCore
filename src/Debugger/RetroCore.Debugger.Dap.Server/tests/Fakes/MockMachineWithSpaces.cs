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
    public sealed class MockMachineWithSpaces : MachineBase, IMachineDebugMemory, IMachineDataBreakpoints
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

        // ── break points on memory, as a word machine does them ─────

        /// <summary>The CPU, for stopping and resuming it from a test.</summary>
        public MockCpu MockCpu => _mockCpu;

        /// <summary>The address space number this machine's access reports use for the data side.</summary>
        public const int DataSideSpace = 1;

        /// <summary>An address this machine refuses to watch.</summary>
        public const uint RefusedAddress = 0xDEAD;

        /// <summary>The program levels with a break point on a change of level.</summary>
        public List<int> LevelChangeBreakpoints { get; } = new List<int>();

        /// <inheritdoc/>
        public int CurrentDebugLevel { get; set; }

        /// <inheritdoc/>
        public bool TryMapDataBreakpoint(DebugMemoryReference reference, out DebugWatchRange range, out string? refusal)
        {
            range = default;
            refusal = null;
            if (reference.Address == RefusedAddress)
            {
                refusal = "The mock machine does not watch 0xDEAD";
                return false;
            }
            if (reference.Space == DebugAddressSpace.Physical)
            {
                // A word machine on a byte bus: word N is the bus bytes 2N and 2N+1.
                range.IsVirtual = false;
                range.Start = reference.Address * 2;
                range.End = reference.Address * 2 + 1;
                range.Space = WatchpointSpace.Any;
                return true;
            }
            range.IsVirtual = true;
            range.Start = reference.Address;
            range.End = reference.Address;
            range.Space = reference.Space == DebugAddressSpace.DSpace ? DataSideSpace
                : reference.Space == DebugAddressSpace.ISpace ? 0
                : WatchpointSpace.Any;
            return true;
        }

        /// <inheritdoc/>
        public void ClearLevelChangeBreakpoints() => LevelChangeBreakpoints.Clear();

        /// <inheritdoc/>
        public bool TryAddLevelChangeBreakpoint(int level, out string? refusal)
        {
            refusal = null;
            if (level < 0 || level > 15)
            {
                refusal = "The mock machine has the program levels 0 to 15";
                return false;
            }
            LevelChangeBreakpoints.Add(level);
            return true;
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
