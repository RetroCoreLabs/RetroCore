//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Globalization;
using RetroCore.Devices.IEC;

namespace RetroCore.Machines.C64
{
    /// <summary>
    /// Puts a program file (.prg, or a PC64 .p00 file) straight into memory, as after a LOAD, and types
    /// RUN when it is a BASIC program.
    /// </summary>
    internal static class C64ProgramLoader
    {
        // Where BASIC keeps its program.
        private const int BasicProgramStart = 0x0801;

        // The first disk drive, which a program that is put into memory is taken to come from.
        private const byte FirstDrive = 8;

        // RUN and RETURN in PETSCII.
        private static readonly byte[] RunCommand = { 0x52, 0x55, 0x4E, 0x0D };

        /// <summary>
        /// Gets the file extensions: .prg and .p00-.p99. The other PC64 files (.s00, .u00, .r00) are not
        /// programs.
        /// </summary>
        internal static string[] FileExtensions { get; } = BuildFileExtensions();

        /// <summary>
        /// Loads a program: two bytes load address, low byte first, then the program itself.
        /// </summary>
        /// <remarks>
        /// A program for the BASIC start ($0801) gets the BASIC pointers set, so LIST and RUN work. RUN is
        /// put in the keyboard buffer of the KERNAL, where the waiting BASIC finds it; that does not
        /// depend on when the keyboard is scanned. A program for any other address is not started: the
        /// file does not say where its first instruction is. A write under a ROM goes to the RAM below.
        /// </remarks>
        /// <param name="bus">The memory.</param>
        /// <param name="data">The file.</param>
        /// <param name="autoRun">Whether to start a BASIC program.</param>
        /// <returns><see langword="false"/> when the file is too short to be a program.</returns>
        internal static bool Load(SystemBus.SystemBus bus, byte[]? data, bool autoRun)
        {
            data = Unwrap(data);
            if (data == null)
            {
                return false;
            }

            int start = data[0] | (data[1] << 8);
            int end = start;
            for (int i = 2; i < data.Length; i++)
            {
                int address = (start + i - 2) & 0xFFFF;
                bus.WriteMemory((uint)address, data[i]);
                end = address + 1;
            }

            // The KERNAL LOAD leaves the end address here, and programs read it.
            WritePointer(bus, C64KernalZeroPage.LoadEnd, end);

            // LOAD"NAME",8 leaves the 8 here. A program that loads its next part takes the drive from it,
            // and with the 0 of the power-on it asks the keyboard for the file.
            bus.WriteMemory(C64KernalZeroPage.DeviceNumber, FirstDrive);

            if (start == BasicProgramStart)
            {
                WritePointer(bus, C64KernalZeroPage.VariablesStart, end);
                WritePointer(bus, C64KernalZeroPage.ArraysStart, end);
                WritePointer(bus, C64KernalZeroPage.ArraysEnd, end);
                if (autoRun)
                {
                    TypeRun(bus);
                }
            }
            return true;
        }

        /// <summary>Whether a file is a program for the start of BASIC, which RUN starts.</summary>
        /// <param name="data">The file.</param>
        /// <returns><see langword="true"/> when it is.</returns>
        internal static bool IsBasicProgram(byte[]? data)
        {
            data = Unwrap(data);
            return data != null && (data[0] | (data[1] << 8)) == BasicProgramStart;
        }

        // The program without the PC64 header; null when the file is too short to be one.
        private static byte[]? Unwrap(byte[]? data)
        {
            if (data != null && Pc64Container.IsContainer(data))
            {
                data = Pc64Container.StripHeader(data);
            }
            return data == null || data.Length < 3 ? null : data;
        }

        /// <summary>Writes a two-byte pointer, low byte first.</summary>
        /// <param name="bus">The memory.</param>
        /// <param name="place">Where the pointer is.</param>
        /// <param name="value">The address to store in it.</param>
        internal static void WritePointer(SystemBus.SystemBus bus, uint place, int value)
        {
            bus.WriteMemory(place, (byte)value);
            bus.WriteMemory(place + 1, (byte)(value >> 8));
        }

        private static void TypeRun(SystemBus.SystemBus bus)
        {
            for (int i = 0; i < RunCommand.Length; i++)
            {
                bus.WriteMemory(C64KernalZeroPage.KeyboardBuffer + (uint)i, RunCommand[i]);
            }
            bus.WriteMemory(C64KernalZeroPage.KeyboardCount, (byte)RunCommand.Length);
        }

        private static string[] BuildFileExtensions()
        {
            string[] extensions = new string[101];
            extensions[0] = ".prg";
            for (int i = 0; i < 100; i++)
            {
                extensions[1 + i] = ".p" + i.ToString("D2", CultureInfo.InvariantCulture);
            }
            return extensions;
        }
    }
}
