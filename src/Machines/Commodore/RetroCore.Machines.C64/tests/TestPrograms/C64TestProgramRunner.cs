//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Abstractions.Diagnostics;
using RetroCore.Abstractions.Iec;
using RetroCore.Abstractions.Memory;
using RetroCore.Machines.Base;

namespace RetroCore.Machines.C64.Tests.TestPrograms
{
    /// <summary>
    /// Runs one test program on a C64 and catches its exit code.
    /// </summary>
    /// <remarks>
    /// The programs report by writing one byte to $D7FF: $00 for a pass, $FF for a failure. On a
    /// real C64 that address is a SID mirror nobody uses. The byte is caught on the machine's bus
    /// through the memory streamer slot, so the machine itself needs no test register.
    /// </remarks>
    public sealed class C64TestProgramRunner : IMemoryStreamer
    {
        private const uint ExitRegister = 0xD7FF;
        private const int BasicStart = 0x0801;

        // Instructions per Run call while waiting for READY; the exit register stops a call at once.
        private const int Slice = 10_000;

        // READY. in screen codes. The KERNAL prints it when BASIC waits for a command.
        private static readonly byte[] ReadyPrompt = { 0x12, 0x05, 0x01, 0x04, 0x19, 0x2E };

        // BASIC V2 is at its prompt well before this; a machine that is not has not booted.
        private const long BootLimit = 5_000_000;

        private readonly C64Machine _machine;
        private int _exitCode = -1;

        /// <summary>
        /// Initializes a new instance of the <see cref="C64TestProgramRunner"/> class.
        /// </summary>
        /// <param name="machine">
        /// A freshly built C64 with its genuine ROMs.
        /// </param>
        public C64TestProgramRunner(C64Machine machine)
        {
            _machine = machine;
            _machine.Cpu.TurboMode = true;   // no pacing to 1 MHz
            _machine.Bus.MemoryStreamer = this;
        }

        /// <inheritdoc/>
        public bool IsEnabled => true;

        /// <summary>Gets the byte written to $D7FF, or -1 while there is none.</summary>
        public int ExitCode => _exitCode;

        /// <summary>
        /// Gets the number of cycles since power-on, counted by the clock the chips run on. The
        /// CPU's own count stands still while the video chip holds it or after a jam opcode.
        /// </summary>
        public long Cycles => _machine.DeviceScheduler!.CurrentTick;

        /// <summary>
        /// Boots, starts the program and runs it until it reports or reaches the cycle limit.
        /// </summary>
        /// <param name="image">
        /// The program file, or null when the cartridge is the test.
        /// </param>
        /// <param name="cycleLimit">
        /// The number of cycles after power-on to give up at.
        /// </param>
        /// <param name="startDelay">
        /// The number of cycles to wait at the BASIC prompt first, as a person does before RUN.
        /// </param>
        /// <returns>
        /// Null when the program was started, otherwise why it could not be.
        /// </returns>
        public string? Run(byte[]? image, long cycleLimit, long startDelay)
        {
            if (image != null)
            {
                if (!BootToReady()) return "the machine did not reach READY.";
                long start = Cycles + startDelay;
                while (Cycles < start) _machine.Run(Slice);
                image = FromBasicStart(image);
                if ((image[0] | (image[1] << 8)) != BasicStart) return "the program does not load at $0801, so RUN cannot start it";
                if (!((IProgramLoadable)_machine).LoadProgram(image, autoRun: true)) return "the program file was refused";
            }

            while (_exitCode < 0 && Cycles < cycleLimit) _machine.Run(Slice);
            return null;
        }

        /// <summary>
        /// Boots, loads the program from drive 8 over the serial bus as a person would, starts it and
        /// runs it until it reports or reaches the cycle limit.
        /// </summary>
        /// <param name="name">
        /// The file name to LOAD.
        /// </param>
        /// <param name="cycleLimit">
        /// The number of cycles after power-on to give up at.
        /// </param>
        /// <returns>
        /// Null when the program was started, otherwise why it could not be.
        /// </returns>
        public string? LoadAndRun(string name, long cycleLimit)
        {
            if (!BootToReady()) return "the machine did not reach READY.";
            _machine.IecTransportMode = IecTransportMode.BitLevel;
            Type("LOAD\"" + name + "\",8\r");
            while (C64TestSupport.CountOnScreen(_machine, ReadyPrompt) < 2)
            {
                if (Cycles >= cycleLimit) return "LOAD did not come back to READY.";
                _machine.Run(Slice);
            }
            _machine.Run(Slice);
            Type("RUN\r");
            while (_exitCode < 0 && Cycles < cycleLimit) _machine.Run(Slice);
            return null;
        }

        /// <inheritdoc/>
        public void RecordMemoryAccess(uint address, uint value, MemoryAccessType accessType)
        {
            // Only the first write counts, and only while the I/O chips are switched in: with RAM
            // banked in at $D000 the same address is ordinary memory.
            if (address != ExitRegister || accessType != MemoryAccessType.Write) return;
            if (_exitCode >= 0 || _machine.IoMode != C64IoMode.Io) return;
            _exitCode = (int)(value & 0xFF);
            _machine.Stop();   // stop now, so the picture is the one the program reported on
        }

        /// <inheritdoc/>
        public void RecordMemoryAccess(uint address, uint value, MemoryAccessType accessType, int space)
            => RecordMemoryAccess(address, value, accessType);

        // A few programs are saved from $0800, with the zero byte BASIC wants in front of a program.
        // That byte is already in memory, and the machine only starts programs that load at $0801.
        private static byte[] FromBasicStart(byte[] image)
        {
            if (image[0] != 0x00 || image[1] != 0x08 || image[2] != 0x00) return image;
            byte[] rest = new byte[image.Length - 1];
            rest[0] = 0x01;
            rest[1] = 0x08;
            Array.Copy(image, 3, rest, 2, image.Length - 3);
            return rest;
        }

        private void Type(string text)
        {
            for (int i = 0; i < text.Length; i++) ((IMatrixKeyboardMachine)_machine).QueueChar(text[i]);
        }

        private bool BootToReady()
        {
            while (Cycles < BootLimit)
            {
                _machine.Run(Slice);
                if (C64TestSupport.ScreenContains(_machine, ReadyPrompt))
                {
                    // READY. is printed just before BASIC starts to wait for keys.
                    _machine.Run(Slice);
                    return true;
                }
            }
            return false;
        }
    }
}
