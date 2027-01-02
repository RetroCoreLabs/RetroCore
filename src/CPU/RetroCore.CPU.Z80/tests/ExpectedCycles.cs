//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using NUnit.Framework;

namespace RetroCore.CPU.Z80.Tests
{
    /// <summary>
    /// The cycles a test expects, written in the order and with the lengths of the documents, and compared with what
    /// a <see cref="RecordingBusClock"/> wrote down.
    /// </summary>
    internal sealed class ExpectedCycles
    {
        private const int Most = 64;

        private readonly Z80BusCycle[] _kinds = new Z80BusCycle[Most];
        private readonly ushort[] _addresses = new ushort[Most];
        private readonly int[] _starts = new int[Most];
        private readonly RecordingBusClock _clock;
        private readonly byte _i;
        private byte _r;
        private int _count;

        /// <summary>
        /// Starts an empty list.
        /// </summary>
        /// <param name="clock">
        /// The clock whose waits count: a cycle after a wait starts that much later.
        /// </param>
        /// <param name="i">
        /// Register I at the start.
        /// </param>
        /// <param name="r">
        /// Register R at the start.
        /// </param>
        public ExpectedCycles(RecordingBusClock clock, byte i, byte r)
        {
            _clock = clock;
            _i = i;
            _r = r;
        }

        /// <summary>
        /// Gets the T-states of all cycles so far, waits included.
        /// </summary>
        public int TStates { get; private set; }

        private ushort Ir => (ushort)((_i << 8) | _r);

        /// <summary>
        /// An opcode fetch: two T-states with the address, two with I and R, then R counts up.
        /// </summary>
        /// <param name="address">
        /// Address of the byte.
        /// </param>
        /// <returns>
        /// This list.
        /// </returns>
        public ExpectedCycles Fetch(int address)
        {
            Add(Z80BusCycle.OpcodeFetch, address, 2);
            Add(Z80BusCycle.Refresh, Ir, 2);
            _r = (byte)((_r & 0x80) | ((_r + 1) & 0x7F));
            return this;
        }

        /// <summary>
        /// The cycle that accepts a maskable interrupt: four T-states with the address, two with I and R.
        /// </summary>
        /// <param name="address">
        /// The program counter.
        /// </param>
        /// <returns>
        /// This list.
        /// </returns>
        public ExpectedCycles Acknowledge(int address)
        {
            Add(Z80BusCycle.InterruptAcknowledge, address, 4);
            Add(Z80BusCycle.Refresh, Ir, 2);
            _r = (byte)((_r & 0x80) | ((_r + 1) & 0x7F));
            return this;
        }

        /// <summary>
        /// A memory read of three T-states.
        /// </summary>
        /// <param name="address">
        /// Address of the byte.
        /// </param>
        /// <returns>
        /// This list.
        /// </returns>
        public ExpectedCycles Read(int address) => Add(Z80BusCycle.MemoryRead, address, 3);

        /// <summary>
        /// A memory write of three T-states.
        /// </summary>
        /// <param name="address">
        /// Address of the byte.
        /// </param>
        /// <returns>
        /// This list.
        /// </returns>
        public ExpectedCycles Write(int address) => Add(Z80BusCycle.MemoryWrite, address, 3);

        /// <summary>
        /// T-states without a data move, each told by itself.
        /// </summary>
        /// <param name="address">
        /// The address that stands on the bus meanwhile.
        /// </param>
        /// <param name="tStates">
        /// How many.
        /// </param>
        /// <returns>
        /// This list.
        /// </returns>
        public ExpectedCycles Idle(int address, int tStates)
        {
            for (int n = 0; n < tStates; n++) Add(Z80BusCycle.Internal, address, 1);
            return this;
        }

        /// <summary>
        /// T-states without a data move with I and R on the bus.
        /// </summary>
        /// <param name="tStates">
        /// How many.
        /// </param>
        /// <returns>
        /// This list.
        /// </returns>
        public ExpectedCycles IdleIr(int tStates) => Idle(Ir, tStates);

        /// <summary>
        /// A port read: T1, T2, TW and T3, each told by itself.
        /// </summary>
        /// <param name="port">
        /// The port address.
        /// </param>
        /// <returns>
        /// This list.
        /// </returns>
        public ExpectedCycles PortIn(int port) => Port(Z80BusCycle.PortRead, port);

        /// <summary>
        /// A port write: T1, T2, TW and T3, each told by itself.
        /// </summary>
        /// <param name="port">
        /// The port address.
        /// </param>
        /// <returns>
        /// This list.
        /// </returns>
        public ExpectedCycles PortOut(int port) => Port(Z80BusCycle.PortWrite, port);

        /// <summary>
        /// Compares with what the clock wrote down: kind, address and start of every cycle, and their number.
        /// </summary>
        /// <param name="clock">
        /// The clock that wrote down the cycles.
        /// </param>
        public void AssertSameAs(RecordingBusClock clock)
        {
            int shared = Math.Min(_count, clock.Count);
            for (int n = 0; n < shared; n++)
            {
                Assert.That(clock.Kinds[n], Is.EqualTo(_kinds[n]), "kind of cycle " + n);
                Assert.That(clock.Addresses[n], Is.EqualTo(_addresses[n]), "address of cycle " + n + " (" + _kinds[n] + ")");
                Assert.That(clock.Starts[n], Is.EqualTo(_starts[n]), "T-state at which cycle " + n + " (" + _kinds[n] + ") starts");
            }
            Assert.That(clock.Count, Is.EqualTo(_count), "number of cycles");
        }

        private ExpectedCycles Port(Z80BusCycle first, int port)
        {
            Add(first, port, 1);
            Add(Z80BusCycle.PortT2, port, 1);
            Add(Z80BusCycle.PortTW, port, 1);
            return Add(Z80BusCycle.PortT3, port, 1);
        }

        private ExpectedCycles Add(Z80BusCycle kind, int address, int tStates)
        {
            _kinds[_count] = kind;
            _addresses[_count] = (ushort)address;
            _starts[_count] = TStates;
            TStates += _clock.WaitOf(_count) + tStates;
            _count++;
            return this;
        }
    }
}
