//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

#nullable enable

using System;
using System.Collections.Generic;
using System.IO;
using RetroCore.Abstractions;
using RetroCore.Common.Format;
using RetroCore.Debugger.Symbols.Readers.SourceMap;
using RetroCore.Machines.Base;
using RetroCore.Machines.ND100.ProgramFiles;

namespace RetroCore.Machines.ND100
{
    // The old debugger's "launch" with a program file loaded a file of a type it did not know
    // straight into memory: byte for byte from address 0, and the program counter set to 0
    // (MachineBaseDAP.LoadRawBinary with GetDefaultLoadAddress = 0, MachineBase.WriteMemory).
    // A file in none of the formats of NdProgramFiles is still loaded that way.
    //
    // The old code also had a table of file endings that it attached as a device and booted
    // from. That table held Commodore file types (.d64, .t64, .prg, .crt) and is not brought
    // along.
    public partial class ND100Machine : IProgramLoadable
    {
        // Where the data of a program goes that has code and data in an address space each: 64K words
        // up in memory, clear of the code. The program itself sets up the page tables that make it
        // address 0 of the data space; the linker nd100-ld and the emulator nd100x keep the same rule.
        private const uint SplitDataBytes = 0x10000 * 2;

        /// <summary>
        /// No file ending is named, so the host does not take a file dropped on the window for
        /// an ND-100 program: a file in no known format is loaded as raw memory content, which no
        /// ending tells. The debugger's launch names its file itself.
        /// </summary>
        public string[] ProgramFileExtensions => Array.Empty<string>();

        /// <summary>
        /// Loads a program from its bytes.
        /// </summary>
        /// <param name="data">
        /// The file: ND-100 a.out, BPUN, S-record, Intel HEX, or anything else for raw memory content
        /// from address 0.
        /// </param>
        /// <param name="autoRun">
        /// Not used: the ND-100 is started and stopped by whoever asked for the load.
        /// </param>
        /// <returns>
        /// False for no bytes at all, otherwise true.
        /// </returns>
        /// <exception cref="InvalidDataException">
        /// The file is damaged, or does not fit in this machine's memory.
        /// </exception>
        public bool LoadProgram(byte[] data, bool autoRun) => LoadProgramBytes(null, data);

        /// <summary>
        /// Loads a program file, with its names and source lines when it has them.
        /// </summary>
        /// <param name="path">
        /// The file. Its source lines are read from the file with the same name and the ending
        /// <c>.srcmap</c> beside it.
        /// </param>
        /// <param name="autoRun">
        /// Not used: the ND-100 is started and stopped by whoever asked for the load.
        /// </param>
        /// <returns>
        /// False when the file cannot be read or is empty, otherwise true.
        /// </returns>
        /// <exception cref="InvalidDataException">
        /// The file is damaged, or does not fit in this machine's memory.
        /// </exception>
        public bool LoadProgramFile(string path, bool autoRun)
        {
            try
            {
                return LoadProgramBytes(path, File.ReadAllBytes(path));
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                return false;
            }
        }

        private bool LoadProgramBytes(string? path, byte[] file)
        {
            if (file.Length == 0) return false;

            ProgramFileReader? reader = NdProgramFiles.FindReader(path, file);
            ProgramImage image = reader != null ? reader.Read(file) : RawMemory(file);
            for (int i = 0; i < image.Parts.Count; i++) CheckPlace(image, image.Parts[i]);

            // The names are read before memory is touched: a file with a damaged symbol table changes nothing.
            ProgramSymbols? symbols = path == null ? null : ReadProgramSymbols(path, reader, file);

            for (int i = 0; i < image.Parts.Count; i++) PlacePart(image, image.Parts[i]);
            NDcpu.CpuRegisters.PC = (uint)(image.EntryPoint ?? image.Parts[0].Address * (ulong)image.BytesPerAddress / 2);

            // The names of the program loaded before do not belong to this one.
            if (symbols != null || NDcpu.SymbolProvider is ProgramSymbols) NDcpu.SymbolProvider = symbols;
            return true;
        }

        private static ProgramImage RawMemory(byte[] file)
        {
            ProgramImage image = new ProgramImage("raw memory content") { EntryPoint = 0 };
            image.Add(new ProgramPart(0, file, (ulong)file.Length, ProgramSpace.Any));
            return image;
        }

        private static ProgramSymbols? ReadProgramSymbols(string path, ProgramFileReader? reader, byte[] file)
        {
            string mapPath = Path.ChangeExtension(path, ".srcmap");
            return NdProgramSymbols.Read(
                reader is NdAoutProgramReader ? NdAoutFile.Parse(file) : null,
                File.Exists(mapPath) ? File.ReadAllText(mapPath) : null,
                path);
        }

        private static ulong FirstByte(ProgramImage image, ProgramPart part)
        {
            return (part.Address * (ulong)image.BytesPerAddress) + (part.Space == ProgramSpace.Data ? SplitDataBytes : 0);
        }

        private void CheckPlace(ProgramImage image, ProgramPart part)
        {
            if (part.MemorySize == 0) return;
            ulong first = FirstByte(image, part);
            ulong last = first + part.MemorySize - 1;
            IReadOnlyList<MemoryRegionInfo> regions = Bus.GetMemoryRegions();
            for (int i = 0; i < regions.Count; i++)
            {
                if (regions[i].SpaceName == null && regions[i].StartAddress <= first && last <= regions[i].EndAddress) return;
            }
            throw new InvalidDataException("This " + image.Format + " program needs memory from " + Convert.ToString((long)(first / 2), 8)
                + " to " + Convert.ToString((long)(last / 2), 8) + " (octal), which this machine does not have.");
        }

        private void PlacePart(ProgramImage image, ProgramPart part)
        {
            uint first = (uint)FirstByte(image, part);
            ReadOnlySpan<byte> bytes = part.Bytes.Span;
            for (int i = 0; i < (int)part.MemorySize; i++)
            {
                Bus.WriteMemory(first + (uint)i, i < bytes.Length ? bytes[i] : (byte)0);
            }
        }
    }
}
