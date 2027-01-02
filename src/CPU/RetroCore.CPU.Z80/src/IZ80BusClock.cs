//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.CPU.Z80
{
    /// <summary>
    /// The clock of a machine whose hardware can hold the Z80 back: the Z80 tells it of every bus cycle before the
    /// cycle begins and adds the T-states it is told to wait.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Given to <see cref="CpuZ80.AttachBusClock"/>. The Z80 knows nothing of the machine or its chips. It counts its
    /// own T-states and says how many have passed since its last call, so the other side can bring the chips up to
    /// that moment before it answers. The chips are moved here and nowhere else: a machine that uses this must not
    /// give them the T-states that <see cref="CpuZ80.ExecuteOne"/> returns once more.
    /// </para>
    /// <para>
    /// The Z80 moves its data between the calls, at the T-state of the cycle in which the real one does (see
    /// <see cref="Z80BusCycle"/>), so a chip is read and written as it is at that moment.
    /// </para>
    /// </remarks>
    public interface IZ80BusClock
    {
        /// <summary>
        /// Called before each part of a bus cycle that can be held back.
        /// </summary>
        /// <param name="cycle">
        /// What begins.
        /// </param>
        /// <param name="address">
        /// The address on the address bus: a memory address, a port address, or I and R.
        /// </param>
        /// <param name="tStates">
        /// T-states that have passed since the last call of any method of this clock. After them the machine stands
        /// at the start of the cycle.
        /// </param>
        /// <returns>
        /// T-states the Z80 has to wait before the cycle begins, 0 or more. They have already passed when the call
        /// returns.
        /// </returns>
        int BeforeCycle(Z80BusCycle cycle, ushort address, int tStates);

        /// <summary>
        /// Lets T-states pass up to the moment the Z80 moves data inside the cycle that has begun. Straight after the
        /// call the Z80 reads or writes the memory or the port.
        /// </summary>
        /// <param name="tStates">
        /// T-states that have passed since the last call of any method of this clock; 0 or more.
        /// </param>
        void Pass(int tStates);

        /// <summary>
        /// Called once at the end of every instruction, and at the end of the cycles that accept an interrupt: lets the
        /// last T-states pass. After the call all T-states that <see cref="CpuZ80.ExecuteOne"/> returns have been told.
        /// </summary>
        /// <param name="tStates">
        /// T-states that have passed since the last call of any method of this clock; 0 or more.
        /// </param>
        void EndInstruction(int tStates);
    }
}
