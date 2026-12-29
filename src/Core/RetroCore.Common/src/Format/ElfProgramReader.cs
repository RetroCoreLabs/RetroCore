//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

namespace RetroCore.Common.Format
{
    /// <summary>
    /// Reads an ELF file as a program: its load segments at their physical addresses, and its entry point.
    /// </summary>
    /// <remarks>
    /// The names in the file are read with <see cref="ElfReader"/>.
    /// </remarks>
    [ProgramFileFormat("ELF",
        Extensions = new[] { ".elf" },
        Processors = new[] { "RISC-V", "SPARC", "MC68000", "x86" })]
    public sealed class ElfProgramReader : ProgramFileReader
    {
        /// <inheritdoc/>
        public override bool Recognises(ReadOnlySpan<byte> file) => file.StartsWith("\x7F"u8) && file.Slice(1).StartsWith("ELF"u8);

        /// <inheritdoc/>
        public override ProgramImage Read(byte[] file)
        {
            ElfReader.ElfInfo elf = ElfReader.Parse(file);
            ProgramImage image = new ProgramImage(Format.Name)
            {
                EntryPoint = elf.EntryPoint,
                Processor = NameOf(elf.Machine) + (elf.Is32Bit ? ", 32 bits" : ", 64 bits"),
            };
            for (int i = 0; i < elf.LoadSegments.Count; i++)
            {
                ElfReader.LoadSegment segment = elf.LoadSegments[i];
                image.Add(new ProgramPart(segment.PhysicalAddress, segment.Bytes, segment.MemorySize, ProgramSpace.Any));
            }
            return image;
        }

        // The e_machine values of the processors here (System V ABI, chapter 4, "ELF header").
        private static string NameOf(ushort machine) => machine switch
        {
            2 or 18 or 43 => "SPARC",
            3 or 62 => "x86",
            4 => "MC68000",
            20 or 21 => "PowerPC",
            243 => "RISC-V",
            _ => "ELF machine number " + machine,
        };
    }
}
