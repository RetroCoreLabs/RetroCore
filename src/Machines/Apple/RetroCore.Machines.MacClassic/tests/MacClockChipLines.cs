//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Machines.MacClassic.Tests
{
    /// <summary>
    /// Talks to the clock chip the way a program on the Macintosh does: over the three lines on the
    /// VIA's port B, by bus accesses only.
    /// </summary>
    /// <remarks>
    /// The commands and their order are those of Inside Macintosh, volume III, "Accessing the Clock
    /// Chip" (page III-37): serial enable (bit 2) to 0 and kept there; for each bit the clock (bit 1)
    /// to 0 with the data bit (bit 0) and then to 1; for an answer the data line is turned to input
    /// and each bit is read after the clock is lowered. The lines rest at 1 between commands, and
    /// clock and data change in one write: that is what the ROMs of the 128K, 512K, Plus and SE
    /// write to the port (seen on the port 2026-12-28).
    /// </remarks>
    internal static class MacClockChipLines
    {
        // Port B's data and direction registers of the VIA: vBase $EFE1FE, vBufB +0, vDirB +512*2
        // (Inside Macintosh, volume III, page III-43, "Constants").
        private const uint PortB = 0x00EF_E1FE;
        private const uint PortBDirection = PortB + 512 * 2;

        // Bits 3-7 stay at 1: "don't alter any of bits 3-7 of VIA data register B" (page III-37).
        private const byte OtherBits = 0xF8;
        private const byte Data = 0x01;
        private const byte Clock = 0x02;
        private const byte NotEnabled = 0x04;
        private const byte AtRest = OtherBits | Data | Clock | NotEnabled;

        /// <summary>
        /// Writes one register of the clock chip.
        /// </summary>
        /// <param name="machine">
        /// The Macintosh.
        /// </param>
        /// <param name="command">
        /// The command byte, high bit 0 (table on page III-38).
        /// </param>
        /// <param name="value">
        /// The byte to store.
        /// </param>
        public static void Write(MacClassicMachine machine, byte command, byte value)
        {
            Begin(machine);
            Send(machine, command);
            Send(machine, value);
            End(machine);
        }

        /// <summary>
        /// Reads one register of the clock chip.
        /// </summary>
        /// <param name="machine">
        /// The Macintosh.
        /// </param>
        /// <param name="command">
        /// The command byte, high bit 1 (table on page III-38).
        /// </param>
        /// <returns>
        /// The byte the chip answers with.
        /// </returns>
        public static byte Read(MacClassicMachine machine, byte command)
        {
            Begin(machine);
            Send(machine, command);
            machine.Bus.WriteMemory(PortBDirection, Clock | NotEnabled);
            int value = 0;
            for (int i = 0; i < 8; i++)
            {
                machine.Bus.WriteMemory(PortB, OtherBits);
                value = (value << 1) | (machine.Bus.ReadMemory(PortB) & Data);
                machine.Bus.WriteMemory(PortB, OtherBits | Clock);
            }
            End(machine);
            return (byte)value;
        }

        /// <summary>
        /// Writes one register of the clock chip with every step of page III-37 as a write of its own.
        /// </summary>
        /// <param name="machine">
        /// The Macintosh.
        /// </param>
        /// <param name="command">
        /// The command byte, high bit 0.
        /// </param>
        /// <param name="value">
        /// The byte to store.
        /// </param>
        /// <param name="clockHighAtRest">
        /// How the clock line stands before and after the command.
        /// </param>
        public static void WriteInSteps(MacClassicMachine machine, byte command, byte value, bool clockHighAtRest)
        {
            BeginSteps(machine, clockHighAtRest);
            SendInSteps(machine, command);
            SendInSteps(machine, value);
            Change(machine, NotEnabled, true);
        }

        /// <summary>
        /// Reads one register of the clock chip with every step of page III-37 as a write of its own.
        /// </summary>
        /// <param name="machine">
        /// The Macintosh.
        /// </param>
        /// <param name="command">
        /// The command byte, high bit 1.
        /// </param>
        /// <param name="clockHighAtRest">
        /// How the clock line stands before the command.
        /// </param>
        /// <returns>
        /// The byte the chip answers with.
        /// </returns>
        public static byte ReadInSteps(MacClassicMachine machine, byte command, bool clockHighAtRest)
        {
            BeginSteps(machine, clockHighAtRest);
            SendInSteps(machine, command);
            // "clear the rTCData bit of the data direction register", then "lower the data-clock bit
            // and read the first (high-order) bit", then "raise the data-clock, lower it again, and
            // read the next bit".
            machine.Bus.WriteMemory(PortBDirection, Clock | NotEnabled);
            int value = 0;
            for (int i = 0; i < 8; i++)
            {
                if (i != 0) Change(machine, Clock, true);
                Change(machine, Clock, false);
                value = (value << 1) | (machine.Bus.ReadMemory(PortB) & Data);
            }
            Change(machine, NotEnabled, true);
            return (byte)value;
        }

        private static void BeginSteps(MacClassicMachine machine, bool clockHighAtRest)
        {
            machine.Bus.WriteMemory(PortB, (byte)(OtherBits | NotEnabled | (clockHighAtRest ? Clock : 0)));
            machine.Bus.WriteMemory(PortBDirection, Data | Clock | NotEnabled);
            Change(machine, NotEnabled, false);
        }

        // The clock to 0, the data line to the bit, the clock to 1.
        private static void SendInSteps(MacClassicMachine machine, byte value)
        {
            for (int i = 7; i >= 0; i--)
            {
                Change(machine, Clock, false);
                Change(machine, Data, ((value >> i) & 1) != 0);
                Change(machine, Clock, true);
            }
        }

        private static void Change(MacClassicMachine machine, byte line, bool high)
        {
            byte now = machine.Bus.ReadMemory(PortB);
            machine.Bus.WriteMemory(PortB, (byte)(high ? now | line : now & ~line));
        }

        private static void Begin(MacClassicMachine machine)
        {
            machine.Bus.WriteMemory(PortB, AtRest);
            machine.Bus.WriteMemory(PortBDirection, Data | Clock | NotEnabled);
        }

        private static void End(MacClassicMachine machine)
        {
            machine.Bus.WriteMemory(PortB, AtRest);
        }

        private static void Send(MacClassicMachine machine, byte value)
        {
            for (int i = 7; i >= 0; i--)
            {
                byte bit = (byte)((value >> i) & 1);
                machine.Bus.WriteMemory(PortB, (byte)(OtherBits | bit));
                machine.Bus.WriteMemory(PortB, (byte)(OtherBits | bit | Clock));
            }
        }
    }
}
