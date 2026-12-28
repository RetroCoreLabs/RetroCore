//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Globalization;
using System.IO;
using System.Runtime.CompilerServices;
using RetroCore.Commands.Abstractions;
using RetroCore.Common;
using RetroCore.CPU.ND100;

namespace RetroCore.Machines.ND100
{
    /// <content>
    /// The memory words of the old ND-100 debugger that put things into memory or write memory
    /// out as commands: <c>Deposit</c>, <c>DepositOut</c> and <c>LOAD</c>.
    /// </content>
    public sealed partial class ND100CommandModule
    {
        // Where the last Deposit of each machine wrote, so "deposit VALUE" goes on from there.
        private static readonly ConditionalWeakTable<ND100Machine, DepositPlace> DepositPlaces = new();

        /// <summary>
        /// Deposit data/code into memory  "address" + "value"
        /// </summary>
        /// <param name="first">The address when a value follows; else the value for the next address.</param>
        /// <param name="second">The value, when an address was given.</param>
        /// <param name="ctx">Context.</param>
        /// <remarks>
        /// ND-100 words: the address counts words of physical memory, the value is one 16-bit
        /// word. With one number the word goes to the address after the last deposit, as in the
        /// old command. The old command typed with no number at all wrote a 0 to the last
        /// address; here that is an error.
        /// </remarks>
        [Command("nd100.deposit", Description = "Write one word into the ND-100's physical memory: 'deposit ADDRESS VALUE', or 'deposit VALUE' for the address after the last one.", Aliases = new[] { "deposit" }, RequiresMachineThread = true)]
        public void Deposit(
            [Arg(Name = "first", Description = "The word address when a value follows; else the value for the next address.", Required = false)] string? first,
            [Arg(Name = "second", Description = "The value, when an address was given.", Required = false)] string? second,
            ICommandContext ctx)
        {
            ND100Machine? machine = Machine(ctx);
            if (machine == null) return;

            // used for 16 bits architecture
            string firstText = (first ?? string.Empty).Trim();
            string secondText = (second ?? string.Empty).Trim();
            if (firstText.Length == 0)
            {
                ctx.Output.WriteError("Usage: Deposit <address> <value>, or Deposit <value> for the address after the last one");
                return;
            }

            if (!Numeric.TryParseUInt32(firstText, out uint firstNumber) || (int)firstNumber < 0)
            {
                ctx.Output.WriteError("'" + firstText + "' is not a number");
                return;
            }

            DepositPlace place = DepositPlaces.GetOrCreateValue(machine);
            ushort value;
            if (secondText.Length == 0)
            {
                value = (ushort)firstNumber;
                place.LastAddress++;
            }
            else
            {
                if (!Numeric.TryParseUInt32(secondText, out uint secondNumber) || (int)secondNumber < 0)
                {
                    ctx.Output.WriteError("'" + secondText + "' is not a number");
                    return;
                }

                place.LastAddress = firstNumber;
                value = (ushort)secondNumber;
            }

            // ND-100 ONLY: word-addressed memory
            machine.mem.Bus.WriteMemory16(place.LastAddress << 1, value);
        }

        /// <summary>
        /// Generat Deposit "output" that can be used for "input"
        /// </summary>
        /// <param name="start">The first word address.</param>
        /// <param name="end">The last word address.</param>
        /// <param name="ctx">Context.</param>
        [Command("nd100.deposit-out", Description = "Print a range of the ND-100's physical memory as DEPOSIT lines that can be run again.", Aliases = new[] { "depositout" }, RequiresMachineThread = true)]
        public void DepositOut(
            [Arg(Name = "start", Description = "The first word address.", Required = false)] string? start,
            [Arg(Name = "end", Description = "The last word address.", Required = false)] string? end,
            ICommandContext ctx)
        {
            ND100Machine? machine = Machine(ctx);
            if (machine == null) return;

            string startText = (start ?? string.Empty).Trim();
            string endText = (end ?? string.Empty).Trim();
            if (startText.Length == 0 || endText.Length == 0)
            {
                ctx.Output.WriteError("Failed! Needs START and END address");
                return;
            }

            if (!Numeric.TryParseUInt32(startText, out uint startAddress) || (int)startAddress < 0)
            {
                ctx.Output.WriteError("'" + startText + "' is not a valid value for START");
                return;
            }

            if (!Numeric.TryParseUInt32(endText, out uint endAddress) || (int)endAddress < 0)
            {
                ctx.Output.WriteError("'" + endText + "' is not a valid value for END");
                return;
            }

            // ND-100 is unique with word addressing
            CpuND100 ndCpu = (CpuND100)machine.cpu;
            for (uint i = startAddress; i <= endAddress; i++)
            {
                int w = ndCpu.ReadPhysicalMemory(i);
                ctx.Output.WriteLine("DEPOSIT " + Numeric.Num2Str(i).Trim() + " " + Numeric.Num2Str(w).Trim());
            }
        }

        /// <summary>
        /// The old <c>LOAD</c>: puts the bytes of a file into memory.
        /// </summary>
        /// <param name="file">The file.</param>
        /// <param name="address">The byte address of the first byte; 0x400 when not given.</param>
        /// <param name="length">How many bytes at most; 0 or nothing is the rest of the file.</param>
        /// <param name="offset">How far into the file to start.</param>
        /// <param name="ctx">Context.</param>
        /// <remarks>
        /// The address counts bytes on the memory bus, as in the old command: ND-100 word N is
        /// the two bytes at 2N and 2N+1, high byte first. For a file whose name ends in .ASM the
        /// old command said "Loading source code file" and did nothing; here that is an error.
        /// </remarks>
        [Command("nd100.load", Description = "Put the bytes of a file into the ND-100's memory: 'load FILE [ADDRESS] [LENGTH] [OFFSET]', address in bytes.", Aliases = new[] { "load" }, RequiresMachineThread = true)]
        public void Load(
            [Arg(Name = "file", Description = "The file.", Required = false)] string? file,
            [Arg(Name = "address", Description = "The byte address of the first byte. 0x400 when not given.", Required = false)] string? address,
            [Arg(Name = "length", Description = "How many bytes at most. 0 or nothing: the rest of the file.", Required = false)] string? length,
            [Arg(Name = "offset", Description = "How far into the file to start.", Required = false)] string? offset,
            ICommandContext ctx)
        {
            ND100Machine? machine = Machine(ctx);
            if (machine == null) return;

            uint loadAddress = 0x400; // default load address if not given
            uint loadLen = 0; // how many bytes. 0 = whole file
            uint loadOffset = 0;
            string fileName = Unquote(file);

            if (!TryReadLoadNumber(address, ref loadAddress, ctx)) return;
            if (!TryReadLoadNumber(length, ref loadLen, ctx)) return;
            //offset into file we seek before we start reading
            if (!TryReadLoadNumber(offset, ref loadOffset, ctx)) return;

            if (!File.Exists(fileName))
            {
                ctx.Output.WriteError("File " + fileName + " doesnt exist!");
                return;
            }

            if (Path.GetExtension(fileName).ToUpperInvariant() == ".ASM")
            {
                ctx.Output.WriteError("LOAD: " + fileName + " is a source file; LOAD does not assemble it");
                return;
            }

            if (!TryReadFile(fileName, out byte[] bytes, out string? why))
            {
                ctx.Output.WriteError("LOAD: " + why);
                return;
            }

            ctx.Output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"Reading file {fileName} into memory address 0x{loadAddress:X4}, maxlen = {loadLen}, offset={loadOffset}"));

            long maxlen = loadLen;
            if (maxlen == 0)
            {
                maxlen = (long)bytes.Length - loadOffset;
            }

            int bytesRead = 0;
            uint to = loadAddress;
            long from = loadOffset;
            while (bytesRead < maxlen && from < bytes.Length)
            {
                machine.mem.Bus.WriteMemory(to++, bytes[from++]);
                bytesRead++;
            }

            if (bytesRead > 0)
                ctx.Output.WriteLine("Read " + bytesRead.ToString(CultureInfo.InvariantCulture) + " bytes");
            else
                ctx.Output.WriteError("Failed to load file!!");
        }

        // One of LOAD's numbers. Nothing typed keeps the value there is.
        private static bool TryReadLoadNumber(string? text, ref uint value, ICommandContext ctx)
        {
            string trimmed = (text ?? string.Empty).Trim();
            if (trimmed.Length == 0) return true;

            if (!Numeric.TryParseUInt32(trimmed, out uint number) || (int)number < 0)
            {
                ctx.Output.WriteError("Parameter '" + trimmed + "' is not a number");
                return false;
            }

            value = number;
            return true;
        }

        private sealed class DepositPlace
        {
            public uint LastAddress;
        }
    }
}
