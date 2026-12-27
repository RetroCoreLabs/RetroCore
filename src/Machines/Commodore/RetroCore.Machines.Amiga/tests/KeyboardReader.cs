//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Machines.Amiga.Tests
{
    /// <summary>
    /// Plays the program's part at CIA-A: takes the key codes and answers each with the pulse.
    /// </summary>
    internal sealed class KeyboardReader
    {
        public const int ClocksPerMillisecond = 7094;
        public const int NoCode = -1;

        private const uint SerialData = 0xBFEC01;
        private const uint InterruptControl = 0xBFED01;
        private const uint ControlA = 0xBFEE01;

        // The manual asks a program to hold the line for at least 85 microseconds.
        private const int PulseClocks = 640;

        private readonly Amiga500Machine _machine;

        public KeyboardReader(Amiga500Machine machine)
        {
            _machine = machine;
        }

        // The last byte as the serial register held it.
        public int RawByte { get; private set; }

        public int NextWithoutAnswer(int milliseconds = 50)
        {
            long end = _machine.Cpu.TotalCycles + ((long)milliseconds * ClocksPerMillisecond);
            while (_machine.Cpu.TotalCycles < end)
            {
                TestRom.RunClocks(_machine, 200);
                if ((_machine.Bus.ReadMemory(InterruptControl) & 8) == 0) continue;
                RawByte = _machine.Bus.ReadMemory(SerialData);
                int code = ~RawByte & 0xFF;
                return (code >> 1) | ((code & 1) << 7);
            }
            return NoCode;
        }

        public void Answer(int clocks = PulseClocks)
        {
            _machine.Bus.WriteMemory(ControlA, 0x40);
            TestRom.RunClocks(_machine, clocks);
            _machine.Bus.WriteMemory(ControlA, 0x00);
        }

        public int Next(int milliseconds = 50)
        {
            int code = NextWithoutAnswer(milliseconds);
            if (code != NoCode) Answer();
            return code;
        }

        // Takes what the keyboard sends after power-up, to the end of its list of held keys.
        public void PassPowerUp()
        {
            for (int i = 0; i < 20; i++)
            {
                if (Next(2000) == 0xFE) return;
            }
            throw new System.InvalidOperationException("The keyboard never came to the end of its power-up list.");
        }
    }
}
