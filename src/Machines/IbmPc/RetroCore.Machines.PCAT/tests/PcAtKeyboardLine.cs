//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Machines.PCAT.Tests
{
    /// <summary>
    /// Lets emulated time pass for the PC/AT's devices, so a byte from the keyboard can cross
    /// the serial line into the 8042.
    /// </summary>
    /// <remarks>
    /// The keyboard sends each byte as an 11-bit frame on its own clock, and the next one only
    /// after the CPU has read the last (IBM PC AT Technical Reference 1502494, pages 1-31 and
    /// 4-14). The machine's device scheduler clocks the 8042 at
    /// <see cref="RetroCore.Chips.Intel.Keyboard.I8042.I8042Controller.KeyboardClockHz"/>.
    /// These tests have no BIOS, so they advance the scheduler alone: the CPU runs nothing,
    /// and nothing but the test reads port 0x60.
    /// </remarks>
    internal static class PcAtKeyboardLine
    {
        // CPU cycles per step of the wait, and the most steps: 200 x 100 cycles is 20,000
        // cycles, more than two byte times (2 x 880 us) at every PC/AT CPU clock.
        private const int CyclesPerStep = 100;
        private const int MaxSteps = 200;

        private const uint StatusPort = 0x64;
        private const byte StatusObf = 0x01;

        /// <summary>
        /// Advance the machine's devices until the 8042's output buffer is full or one byte
        /// time has surely passed without a byte arriving.
        /// </summary>
        /// <param name="machine">The PC/AT.</param>
        /// <returns>True when a byte is waiting at port 0x60.</returns>
        public static bool WaitForByte(PcAtMachineBase machine)
        {
            for (int i = 0; i < MaxSteps; i++)
            {
                if ((machine.KeyboardController.PeekPort(StatusPort) & StatusObf) != 0)
                {
                    return true;
                }
                machine.DeviceScheduler!.ProcessTicks(CyclesPerStep);
            }
            return (machine.KeyboardController.PeekPort(StatusPort) & StatusObf) != 0;
        }

        /// <summary>
        /// Write the 8042 command byte the IBM AT BIOS writes in its power-on test: 45h,
        /// "SET SYSTEM FLAG - OUTBUF INTERRUPT - PC 1 COMPATIBILITY" (IBM PC AT Technical
        /// Reference 6183355, POST listing at label F1). Bit 6 of it makes the 8042 translate
        /// the keyboard's set 2 codes to set 1. These tests have no BIOS, so without it the
        /// command byte is the 8042's own start value and the host would get set 2 codes, as
        /// a real AT would.
        /// </summary>
        /// <param name="machine">The PC/AT.</param>
        public static void SetCommandByteAsTheAtBios(PcAtMachineBase machine)
        {
            machine.Bus.WriteIO((ushort)StatusPort, 0x60);
            machine.Bus.WriteIO(0x60, 0x45);
        }
    }
}
