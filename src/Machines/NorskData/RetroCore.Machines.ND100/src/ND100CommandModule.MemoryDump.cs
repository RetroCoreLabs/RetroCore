//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text;
using RetroCore.Commands.Abstractions;
using RetroCore.Common;
using RetroCore.CPU.ND100;

namespace RetroCore.Machines.ND100
{
    /// <content>
    /// The memory dump words of the old ND-100 debugger: <c>M</c> (words), <c>M!</c> and
    /// <c>MP</c> (bytes), and <c>Opcodes</c>.
    /// </content>
    public sealed partial class ND100CommandModule
    {
        // Where the last dump of each machine ended, so a dump with no address goes on from there.
        private static readonly ConditionalWeakTable<ND100Machine, DumpPlace> DumpPlaces = new();

        /// <summary>
        /// The old <c>M</c> on an ND-100: dumps physical memory as words, eight a line, with the
        /// two characters of each word at the side.
        /// </summary>
        /// <param name="address">The first word address; nothing goes on after the last dump, or starts at the program counter.</param>
        /// <param name="count">How many words; 256 when not given.</param>
        /// <param name="ctx">Context.</param>
        /// <remarks>
        /// The old command read words but counted bytes for the address at the start of each line
        /// and for where the next dump goes on, so the second line of a dump from 1000 was marked
        /// 1020 while it showed the words from 1010. Here both count words. An address or count
        /// that is no number is an error; the old command took its usual value instead.
        /// </remarks>
        [Command("nd100.mem", Description = "Dump the ND-100's physical memory as words: 'nd100 mem [ADDRESS] [COUNT]', both in words.", RequiresMachineThread = true)]
        public void DumpWords(
            [Arg(Name = "address", Description = "The first word address. Nothing: on from the last dump, or the program counter.", Required = false)] string? address,
            [Arg(Name = "count", Description = "How many words. 256 when not given.", Required = false)] string? count,
            ICommandContext ctx)
        {
            ND100Machine? machine = Machine(ctx);
            if (machine == null) return;

            DumpPlace place = DumpPlaces.GetOrCreateValue(machine);
            uint startMem = place.HasNextWord ? place.NextWord : machine.cpu.CpuRegisters.PC;
            uint unitCount = 16 * 16; // 16 lines of 16 units
            if (!TryReadDumpNumber(address, "address", ref startMem, ctx)) return;
            if (!TryReadDumpNumber(count, "count", ref unitCount, ctx)) return;

            StringBuilder hexDump = new StringBuilder(64);
            StringBuilder asciiDump = new StringBuilder(16);

            // 16-bit data bus (ND-100): read and display as WORDS
            for (uint i = 0; i < unitCount; i++)
            {
                // ND-100: word addressing
                ushort w = machine.mem.Bus.ReadMemory16((startMem + i) << 1);

                // Big endian: the high byte of the word is its first character.
                byte b1 = (byte)(w >> 8);
                byte b2 = (byte)w;
                char c1 = (b1 >= 32 && b1 <= 126) ? (char)b1 : '.';
                char c2 = (b2 >= 32 && b2 <= 126) ? (char)b2 : '.';

                if (hexDump.Length == 0)
                {
                    // The ND-100 has 25 address bits on its bus: three bytes of address.
                    hexDump.Append('[').Append(Numeric.Num2Str(startMem + i, len: 3)).Append("] ");
                }

                // Num2Str with len:2 handles all modes: octal=6 digits, hex=4 digits, dec=number
                hexDump.Append(Numeric.Num2Str(w, len: 2)).Append(' ');
                asciiDump.Append(c1);
                asciiDump.Append(c2);

                if (((i + 1) % 8) == 0)
                {
                    ctx.Output.WriteLine(hexDump.ToString().PadRight(59) + "  -  " + asciiDump);
                    hexDump.Clear();
                    asciiDump.Clear();
                }
            }

            if (hexDump.Length > 0)
            {
                ctx.Output.WriteLine(hexDump.ToString().PadRight(59) + "  -  " + asciiDump);
            }

            ctx.Output.WriteLine("");

            place.NextWord = startMem + unitCount;
            place.HasNextWord = true;
        }

        /// <summary>
        /// Dump physical memory - bypasses MMU translation
        /// </summary>
        /// <param name="address">The first byte address.</param>
        /// <param name="length">How many bytes; 128 when not given.</param>
        /// <param name="ctx">Context.</param>
        /// <remarks>
        /// Bytes of the memory bus: ND-100 word N is the bytes 2N and 2N+1. With no address the
        /// dump goes on after the last byte dump, or starts at the bytes of the word the program
        /// counter points at (the old command took the program counter itself as a byte address).
        /// </remarks>
        [Command("nd100.mem-physical", Description = "Dump bytes straight from the ND-100's memory bus, in hex: 'm! [ADDRESS] [LENGTH]', both in bytes.", Aliases = new[] { "m!" }, RequiresMachineThread = true)]
        public void DumpPhysicalMemory(
            [Arg(Name = "address", Description = "The first byte address.", Required = false)] string? address,
            [Arg(Name = "length", Description = "How many bytes. 128 when not given.", Required = false)] string? length,
            ICommandContext ctx)
        {
            DumpBytes(address, length, "Physical memory dump", ctx);
        }

        /// <summary>
        /// Dump memory via program MMU (PC capabilities)
        /// </summary>
        /// <param name="address">The first byte address.</param>
        /// <param name="length">How many bytes; 128 when not given.</param>
        /// <param name="ctx">Context.</param>
        /// <remarks>
        /// The program address translation this command is named after is the ND-500's. On an
        /// ND-100 the old command read the same bytes as <c>M!</c> under another first line, and
        /// so does this one.
        /// </remarks>
        [Command("nd100.mem-program", Description = "On an ND-100 the same bytes as 'm!', under the old first line of 'mp'.", Aliases = new[] { "mp" }, RequiresMachineThread = true)]
        public void DumpProgramMemory(
            [Arg(Name = "address", Description = "The first byte address.", Required = false)] string? address,
            [Arg(Name = "length", Description = "How many bytes. 128 when not given.", Required = false)] string? length,
            ICommandContext ctx)
        {
            DumpBytes(address, length, "Program memory dump (via PC capability)", ctx);
        }

        /// <summary>
        /// Dump all CPU opcodes
        /// </summary>
        /// <param name="ctx">Context.</param>
        [Command("nd100.opcodes", Description = "List every instruction code the ND-100 CPU knows.", Aliases = new[] { "opcodes" }, RequiresMachineThread = true)]
        public void DumpOpcodes(ICommandContext ctx)
        {
            ND100Machine? machine = Machine(ctx);
            if (machine == null) return;

            List<string> result = ((CpuND100)machine.cpu).DumpOpCodes();
            if (result == null)
            {
                ctx.Output.WriteLine("No data");
                return;
            }

            for (int i = 0; i < result.Count; i++)
            {
                ctx.Output.WriteLine(result[i]);
            }
        }

        private void DumpBytes(string? address, string? length, string title, ICommandContext ctx)
        {
            ND100Machine? machine = Machine(ctx);
            if (machine == null) return;

            DumpPlace place = DumpPlaces.GetOrCreateValue(machine);
            uint startMem = place.HasNextByte ? place.NextByte : machine.cpu.CpuRegisters.PC << 1;
            uint dumpLen = 128; // Default length
            if (!TryReadDumpNumber(address, "address", ref startMem, ctx)) return;
            if (!TryReadDumpNumber(length, "length", ref dumpLen, ctx)) return;
            dumpLen = (ushort)dumpLen;

            ctx.Output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"{title} at 0x{startMem:X8}, {dumpLen} bytes:"));

            StringBuilder hexDump = new StringBuilder(64);
            StringBuilder asciiDump = new StringBuilder(16);

            for (uint i = 0; i < dumpLen; i++)
            {
                // Read directly from SystemBus - bypasses MMU
                byte b = machine.mem.Bus.ReadMemory(startMem + i);
                char c = (b >= 32 && b <= 126) ? (char)b : '.';

                if (hexDump.Length == 0)
                {
                    hexDump.Append(string.Create(CultureInfo.InvariantCulture, $"[0x{startMem + i:X8}] "));
                }

                hexDump.Append(string.Create(CultureInfo.InvariantCulture, $"{b:X2} "));
                asciiDump.Append(c);

                if (((i + 1) % 16) == 0)
                {
                    ctx.Output.WriteLine(hexDump.ToString().PadRight(55) + "  -  " + asciiDump);
                    hexDump.Clear();
                    asciiDump.Clear();
                }
            }

            if (hexDump.Length > 0)
            {
                ctx.Output.WriteLine(hexDump.ToString().PadRight(55) + "  -  " + asciiDump);
            }

            ctx.Output.WriteLine("");
            place.NextByte = startMem + dumpLen;
            place.HasNextByte = true;
        }

        // One of a dump's numbers. Nothing typed keeps the value there is.
        private static bool TryReadDumpNumber(string? text, string what, ref uint value, ICommandContext ctx)
        {
            string trimmed = (text ?? string.Empty).Trim();
            if (trimmed.Length == 0) return true;

            if (!Numeric.TryParseUInt32(trimmed, out uint number))
            {
                ctx.Output.WriteError("'" + trimmed + "' is not a valid value for the " + what);
                return false;
            }

            value = number;
            return true;
        }

        private sealed class DumpPlace
        {
            public uint NextWord;
            public bool HasNextWord;
            public uint NextByte;
            public bool HasNextByte;
        }
    }
}
