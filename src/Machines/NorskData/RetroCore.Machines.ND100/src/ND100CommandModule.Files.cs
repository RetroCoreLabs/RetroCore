//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Globalization;
using System.IO;
using System.Text;
using RetroCore.Commands.Abstractions;
using RetroCore.Common;
using RetroCore.CPU.ND100;
using RetroCore.Machines.ND100.Utilities.FileLoader;
using RetroCore.Machines.ND100.Utilities.FileSystem;

namespace RetroCore.Machines.ND100
{
    /// <content>
    /// The file commands of the old ND-100 debugger: <c>prog</c>, <c>dump</c> and <c>dir</c>.
    /// </content>
    public sealed partial class ND100CommandModule
    {
        /// <summary>
        /// Loads a program file in SINTRAN's PROG format into memory. Command: prog FILE
        /// </summary>
        /// <param name="file">The PROG file.</param>
        /// <param name="ctx">Context.</param>
        /// <remarks>
        /// The first bank goes into memory through the normal page table and the program counter
        /// is set to the file's start address. A second bank goes in through the alternative
        /// page table: the program itself turns that table on early (monitor call ALTON).
        /// The lines are the old command's. Two things differ from it: a file that ends inside
        /// the second bank is an error here (the old command wrote the word 177777 for every
        /// word that was not in the file), and the file is closed when the command is done.
        /// </remarks>
        [Command("nd100.prog", Description = "Load a program file in SINTRAN's PROG format into memory and set the program counter to its start address.", Aliases = new[] { "prog" }, RequiresMachineThread = true)]
        public void Prog(
            [Arg(Name = "file", Description = "The PROG file.", Required = true, Rest = true)] string file,
            ICommandContext ctx)
        {
            ND100Machine? machine = Machine(ctx);
            if (machine == null) return;

            string fname = Unquote(file);
            if (fname.Length == 0)
            {
                ctx.Output.WriteError("Usage: 'prog' [fileName]");
                return;
            }

            // The bytes are read here and handed over, not the file name: the reader's own
            // "load from a file name" leaves the file open.
            if (!TryReadFile(fname, out byte[] bytes, out string? why))
            {
                ctx.Output.WriteError("PROG load failed: " + why);
                return;
            }

            PROG prog = new PROG();
            if (!prog.LoadPROG(bytes) || prog.Code == null)
            {
                ctx.Output.WriteError("PROG load failed: '" + fname + "' is not a PROG file");
                return;
            }

            ctx.Output.WriteLine("PROG load OK");

            ctx.Output.WriteLine("StartAddress        : " + Numeric.Num2Str(prog.StartAddress));
            ctx.Output.WriteLine("RestartAddress      : " + Numeric.Num2Str(prog.RestartAddress));
            ctx.Output.WriteLine("Banks               : " + Numeric.Num2Str(prog.Banks));

            ctx.Output.WriteLine("--- Code ---");
            ctx.Output.WriteLine("First Address Bank 1 : " + Numeric.Num2Str(prog.FirstAddressBank1));
            ctx.Output.WriteLine("Last Address Bank  1 : " + Numeric.Num2Str(prog.LastAddressBank1));

            ctx.Output.WriteLine("First Address Bank 2 : " + Numeric.Num2Str(prog.FirstAddressBank2));
            ctx.Output.WriteLine("Last Address Bank  2 : " + Numeric.Num2Str(prog.LastAddressBank2));

            CpuND100 cpu = (CpuND100)machine.cpu;
            int data;
            uint memoryAddress = prog.FirstAddressBank1;

            prog.Code.Seek(512, SeekOrigin.Begin);
            uint numWords = prog.LastAddressBank1 - prog.FirstAddressBank1 + 1;

            ctx.Output.WriteLine("Loading bank 1.. " + numWords.ToString(CultureInfo.InvariantCulture) + " words");

            while (numWords > 0)
            {
                data = prog.ReadWord(prog.Code);
                if (data < 0)
                {
                    ctx.Output.WriteError("[ERROR] Unexpected EOF at word " + numWords.ToString(CultureInfo.InvariantCulture));
                    return;
                }

                cpu.WriteVirtualMemory(memoryAddress, (ushort)data, CpuND100.PageTable.StandardPageTable);

                memoryAddress++;
                numWords--;
            }

            machine.cpu.CpuRegisters.PC = (ushort)prog.StartAddress;

            // Load bank 2 ?
            if (prog.Banks == 2)
            {
                //  The application will call Mon ALTON early on, to enable the alternative page table.

                memoryAddress = prog.FirstAddressBank2;
                numWords = prog.LastAddressBank2 - prog.FirstAddressBank2 + 1;

                ctx.Output.WriteLine("Loading bank 2.. " + numWords.ToString(CultureInfo.InvariantCulture) + " words");

                // Header for block 2 starts always at 131072, or 0x20000
                // M :  256-word blocks, starting at file byte offset 0x20200,  up to a maximum of either 255 or 256 blocks(TBD).
                prog.Code.Seek(0x20200, SeekOrigin.Begin);

                while (numWords > 0)
                {
                    data = prog.ReadWord(prog.Code);
                    if (data < 0)
                    {
                        ctx.Output.WriteError("[ERROR] Unexpected EOF at word " + numWords.ToString(CultureInfo.InvariantCulture) + " of bank 2");
                        return;
                    }

                    cpu.WriteVirtualMemory(memoryAddress, (ushort)data, CpuND100.PageTable.AlternativePageTable); // USE ALTERNATE PAGE TABLE FOR BANK 2

                    memoryAddress++;
                    numWords--;
                }
            }
        }

        /// <summary>
        /// Writes a file as the text SINTRAN's LOOK-AT MEMORY takes, word by word, ended with
        /// the DUMP command that saves it under the file's name. Command: dump FILE [OUTFILE]
        /// </summary>
        /// <param name="file">The file to read.</param>
        /// <param name="outfile">The text file to write; without it the text is printed.</param>
        /// <param name="ctx">Context.</param>
        /// <remarks>
        /// The text is the old command's, byte for byte. Two things differ from it: the old
        /// command failed when no file to write was given (it read the word that was not
        /// there), and it wrote over the front of a file that was there before and left the
        /// rest of it; here the text is printed, and the file holds the new text only.
        /// </remarks>
        [Command("nd100.dump", Description = "Write a file as the text SINTRAN's LOOK-AT MEMORY takes, to a text file or to the screen.", Aliases = new[] { "dump" })]
        public void Dump(
            [Arg(Name = "file", Description = "The file to read.", Required = false)] string? file,
            [Arg(Name = "outfile", Description = "The text file to write. Without it the text is printed.", Required = false)] string? outfile,
            ICommandContext ctx)
        {
            string fname = Unquote(file);
            if (fname.Length == 0)
            {
                ctx.Output.WriteError("Usage: 'dump' [fileName] {outfile}");
                return;
            }

            string outName = Unquote(outfile);

            if (!TryReadFile(fname, out byte[] bytes, out string? why))
            {
                ctx.Output.WriteError("Failed: " + why);
                return;
            }

            StringBuilder text = new StringBuilder();
            text.Append("MEMORY 0 " + Numeric.Num2Str((uint)bytes.Length, trim: true) + "\r\n");

            text.Append("LOOK MEMORY 0/");

            int wordCount = 0;
            for (int i = 0; i + 1 < bytes.Length; i += 2)
            {
                int w = bytes[i] << 8 | bytes[i + 1];
                wordCount++;

                text.Append(Numeric.Num2Str((uint)w, trim: true) + "\r\n");
            }

            text.Append(".\r\n");

            text.Append("\r\n");

            string name = Path.GetFileNameWithoutExtension(fname);
            string ext = Path.GetExtension(fname);

            string ndname = name;
            // A SINTRAN file name is NAME:TYPE. The ending of the PC file name comes with its dot
            // (".BIN"); the dot is not part of the SINTRAN name, so it is left out (decision 55).
            if (!string.IsNullOrEmpty(ext)) ndname += ":" + ext.Substring(1);

            text.Append("@DUMP \"" + ndname + "\" 0 1");

            if (outName.Length > 0)
            {
                try
                {
                    File.WriteAllBytes(outName, Encoding.ASCII.GetBytes(text.ToString()));
                }
                catch (IOException ex)
                {
                    ctx.Output.WriteError("Failed: " + ex.Message);
                    return;
                }
                catch (UnauthorizedAccessException ex)
                {
                    ctx.Output.WriteError("Failed: " + ex.Message);
                    return;
                }

                ctx.Output.WriteLine("Opening stream write " + outName);
            }
            else
            {
                string[] lines = text.ToString().Split("\r\n");
                for (int i = 0; i < lines.Length; i++)
                    ctx.Output.WriteLine(lines[i]);
            }

            ctx.Output.WriteLine("Dumped " + wordCount.ToString(CultureInfo.InvariantCulture) + " words");
        }

        /// <summary>
        /// Lists what is on an ND disk image, or copies one file out of it.
        /// Command: dir IMAGE, or dir IMAGE NDFILE OUTFILE
        /// </summary>
        /// <param name="image">The disk image file.</param>
        /// <param name="ndFile">The name of a file on the image, to copy out.</param>
        /// <param name="outfile">The file to write the copy to.</param>
        /// <param name="ctx">Context.</param>
        /// <remarks>
        /// The old command wrote the copy into one fixed folder of one PC and so took no file
        /// to write to. Here the file to write to is given.
        /// </remarks>
        [Command("nd100.dir", Description = "List what is on an ND disk image, or copy one file out of it.", Aliases = new[] { "dir" })]
        public void Dir(
            [Arg(Name = "image", Description = "The disk image file.", Required = false)] string? image,
            [Arg(Name = "ndfile", Description = "The name of a file on the image, to copy out.", Required = false)] string? ndFile,
            [Arg(Name = "outfile", Description = "The file to write the copy to.", Required = false)] string? outfile,
            ICommandContext ctx)
        {
            string fname = Unquote(image);
            if (fname.Length == 0)
            {
                ctx.Output.WriteError("Usage: 'dir' [fileName]");
                return;
            }

            string nordFileName = Unquote(ndFile);
            if (nordFileName.Length > 0)
            {
                string exportName = Unquote(outfile);
                if (exportName.Length == 0)
                {
                    ctx.Output.WriteError("dir: give the file to write the copy to: dir IMAGE NDFILE OUTFILE");
                    return;
                }

                using NordFileSystem reader = new NordFileSystem();
                Stream? found;
                try
                {
                    found = reader.ReadNordFile(fname, nordFileName);
                }
                catch (IOException ex)
                {
                    ctx.Output.WriteError("Unable to export " + nordFileName + ": " + ex.Message);
                    return;
                }

                if (found is null)
                {
                    ctx.Output.WriteError("Unable to export " + nordFileName);
                    return;
                }

                try
                {
                    using FileStream exportFile = new FileStream(exportName, FileMode.Create, FileAccess.Write);
                    ctx.Output.WriteLine("Creating file [" + exportName + "]");
                    found.Seek(0, SeekOrigin.Begin);
                    found.CopyTo(exportFile);
                    ctx.Output.WriteLine("Exported " + exportFile.Length.ToString(CultureInfo.InvariantCulture) + " bytes!");
                }
                catch (IOException ex)
                {
                    ctx.Output.WriteError("Unable to export " + nordFileName + ": " + ex.Message);
                }
                catch (UnauthorizedAccessException ex)
                {
                    ctx.Output.WriteError("Unable to export " + nordFileName + ": " + ex.Message);
                }

                return;
            }

            if (!File.Exists(fname))
            {
                ctx.Output.WriteError("Failed to initialize NordFileSystem from " + fname);
                return;
            }

            // Opened for reading only: listing an image must not need the right to write it.
            using FileStream stream = new FileStream(fname, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            using NordFileSystem fs = new NordFileSystem();
            if (fs.InitializeFromStream(stream))
            {
                string content = fs.DumpContents();
                string[] lines = content.Replace("\r\n", "\n", StringComparison.Ordinal).TrimEnd('\n').Split('\n');
                for (int i = 0; i < lines.Length; i++)
                    ctx.Output.WriteLine(lines[i]);
            }
            else
            {
                ctx.Output.WriteError("Failed to initialize NordFileSystem from " + fname);
            }
        }

        /// <summary>
        /// Reads a whole file.
        /// </summary>
        /// <param name="path">The file.</param>
        /// <param name="bytes">The bytes of the file; empty when it could not be read.</param>
        /// <param name="why">Why it could not be read; null when it was.</param>
        /// <returns>True when the file was read.</returns>
        private static bool TryReadFile(string path, out byte[] bytes, out string? why)
        {
            bytes = Array.Empty<byte>();
            why = null;
            if (!File.Exists(path))
            {
                why = "file not found: " + path;
                return false;
            }

            try
            {
                bytes = File.ReadAllBytes(path);
                return true;
            }
            catch (IOException ex)
            {
                why = ex.Message;
                return false;
            }
            catch (UnauthorizedAccessException ex)
            {
                why = ex.Message;
                return false;
            }
        }
    }
}
