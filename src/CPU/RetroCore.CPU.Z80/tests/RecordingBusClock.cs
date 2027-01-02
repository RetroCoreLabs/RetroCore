//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

namespace RetroCore.CPU.Z80.Tests
{
    /// <summary>
    /// A clock for the tests: it writes down every cycle the Z80 tells it of, with the T-state of the instruction at
    /// which the cycle was told, and makes the Z80 wait where a test says so.
    /// </summary>
    internal sealed class RecordingBusClock : IZ80BusClock
    {
        private const int Most = 64;

        private readonly int[] _waits = new int[Most];

        /// <summary>
        /// Gets the kind of each cycle told, in order.
        /// </summary>
        public Z80BusCycle[] Kinds { get; } = new Z80BusCycle[Most];

        /// <summary>
        /// Gets the address of each cycle told.
        /// </summary>
        public ushort[] Addresses { get; } = new ushort[Most];

        /// <summary>
        /// Gets the T-state at which each cycle was told, counted from the last <see cref="Clear"/>; a wait given
        /// for the cycle comes after it.
        /// </summary>
        public int[] Starts { get; } = new int[Most];

        /// <summary>
        /// Gets the number of cycles told.
        /// </summary>
        public int Count { get; private set; }

        /// <summary>
        /// Gets the T-states that have passed, waits included.
        /// </summary>
        public int Now { get; private set; }

        /// <summary>
        /// Gets the number of instructions, and interrupts accepted, whose end was told.
        /// </summary>
        public int Ends { get; private set; }

        /// <summary>
        /// Makes the Z80 wait at one cycle.
        /// </summary>
        /// <param name="index">
        /// Which cycle in the order they are told, from 0.
        /// </param>
        /// <param name="tStates">
        /// How long.
        /// </param>
        public void WaitAt(int index, int tStates) => _waits[index] = tStates;

        /// <summary>
        /// Gets the wait set for a cycle.
        /// </summary>
        /// <param name="index">
        /// Which cycle.
        /// </param>
        /// <returns>
        /// The wait in T-states.
        /// </returns>
        public int WaitOf(int index) => _waits[index];

        /// <summary>
        /// Forgets the cycles told and starts the count of T-states at 0. The waits stay.
        /// </summary>
        public void Clear()
        {
            Count = 0;
            Now = 0;
            Ends = 0;
        }

        /// <inheritdoc/>
        public int BeforeCycle(Z80BusCycle cycle, ushort address, int tStates)
        {
            if (tStates < 0) throw new ArgumentOutOfRangeException(nameof(tStates));
            Now += tStates;
            Kinds[Count] = cycle;
            Addresses[Count] = address;
            Starts[Count] = Now;
            int wait = _waits[Count];
            Count++;
            Now += wait;
            return wait;
        }

        /// <inheritdoc/>
        public void Pass(int tStates)
        {
            if (tStates < 0) throw new ArgumentOutOfRangeException(nameof(tStates));
            Now += tStates;
        }

        /// <inheritdoc/>
        public void EndInstruction(int tStates)
        {
            if (tStates < 0) throw new ArgumentOutOfRangeException(nameof(tStates));
            Now += tStates;
            Ends++;
        }
    }
}
