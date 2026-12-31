//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Machines.Amiga.Tests
{
    /// <summary>
    /// What a driver program does with the WD33C93: a register number to one port, its value through the next.
    /// </summary>
    internal static class ScsiChipDriver
    {
        // READ(6) or WRITE(6) of one block, by Select-with-ATN-and-Transfer.
        public static void Command(AmigaMachineBase machine, uint port, int id, byte operation, byte block)
        {
            byte[] registers = { 0x80, 25, operation, 0, 0, block, 1, 0 };
            for (int i = 0; i < registers.Length; i++) Write(machine, port, (byte)(i + 1), registers[i]);
            Write(machine, port, 0x0F, 0);
            Write(machine, port, 0x12, 0);
            Write(machine, port, 0x13, 2);
            Write(machine, port, 0x14, 0);
            Write(machine, port, 0x15, (byte)(id | (operation == 0x08 ? 0x40 : 0)));
            Write(machine, port, 0x18, 0x08);
        }

        public static void Write(AmigaMachineBase machine, uint port, byte register, byte value)
        {
            machine.Bus.WriteMemory(port, register);
            machine.Bus.WriteMemory(port + 2, value);
        }

        public static byte Read(AmigaMachineBase machine, uint port, byte register)
        {
            machine.Bus.WriteMemory(port, register);
            return machine.Bus.ReadMemory(port + 2);
        }

        public static byte[] Image()
        {
            byte[] image = new byte[64 * 512];
            for (int i = 0; i < image.Length; i++) image[i] = (byte)((i * 7) + (i / 512));
            return image;
        }
    }
}
