//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Machines.Sun4m.Tests
{
    /// <summary>
    /// The interrupt level as the processor has it, for tests that raise an interrupt without running the machine.
    /// </summary>
    internal static class Sun4mInterruptPins
    {
        // "Three clock synchronizer" of the SuperSPARC's interrupt pins (Sun 800-4510-02, 7.5).
        private const int SynchronizerClocks = 3;

        /// <summary>
        /// Lets three processor clocks pass and gives the level the processor has then.
        /// </summary>
        /// <param name="machine">
        /// The machine. The SS10 and SS20 need the clocks; on the others the level is there at once.
        /// </param>
        /// <returns>
        /// The level, 0 for none.
        /// </returns>
        public static int InterruptLevelAfterThreeClocks(this Sun4mMachine machine)
        {
            for (int i = 0; i < SynchronizerClocks; i++)
            {
                machine.DeviceScheduler!.ProcessTick();
            }
            return machine.Sparc.PendingInterruptLevel;
        }
    }
}
