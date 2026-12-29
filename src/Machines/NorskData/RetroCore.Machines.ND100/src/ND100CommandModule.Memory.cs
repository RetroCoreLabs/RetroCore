//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Globalization;
using System.IO;
using RetroCore.Commands.Abstractions;
using RetroCore.Common;

namespace RetroCore.Machines.ND100
{
    /// <content>
    /// The old ND-100 debugger's <c>LOAD</c>. (<c>Deposit</c> and <c>DepositOut</c> are
    /// <c>mem.write</c> and <c>mem.dump --as write</c> now, commands for every machine.)
    /// </content>
    public sealed partial class ND100CommandModule
    {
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
    }
}
