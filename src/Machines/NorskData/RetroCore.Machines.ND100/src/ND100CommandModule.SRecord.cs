//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using RetroCore.Commands.Abstractions;
using RetroCore.Common;
using RetroCore.Machines.ND100.Utilities.FileFormat;

namespace RetroCore.Machines.ND100
{
    /// <content>
    /// The old <c>LOADS</c>: loads a Motorola S-record file into memory.
    /// </content>
    public sealed partial class ND100CommandModule
    {
        /// <summary>
        /// Loads a Motorola S-Record (SREC) format file into memory. S-Record files contain
        /// address information within the file, so no address specification is needed.
        /// </summary>
        /// <param name="file">The S-record file (.s19, .s28, .s37, .srec).</param>
        /// <param name="ctx">Context.</param>
        /// <remarks>
        /// <para>
        /// As the old command: each data record with a good checksum is written to memory byte by
        /// byte at the address in the record, and a start address record sets the program counter
        /// and the place the next memory dump starts. What it did is written to the debug log, as
        /// before. On an ND-100 the addresses of the data records are byte addresses on the bus
        /// (two for each word), while the start address goes into the program counter as it
        /// stands, which is a word address; the old command did the same.
        /// </para>
        /// <para>
        /// Differences from the old command: no file name, a file that is not there and a line
        /// that cannot be read are error lines (the old command ended with an exception), and a
        /// record with a wrong checksum is also said on the prompt, not only in the log. The file
        /// is read to its end before anything is written, as before.
        /// </para>
        /// </remarks>
        [Command("nd100.load-srecord", Description = "Load a Motorola S-record file into memory and set the program counter from its start record: 'loads FILE'.", Aliases = new[] { "loads" }, RequiresMachineThread = true)]
        public void LoadSrecFile(
            [Arg(Name = "file", Description = "The S-record file.", Required = false, Rest = true)] string? file,
            ICommandContext ctx)
        {
            ND100Machine? machine = Machine(ctx);
            if (machine == null) return;

            string fileName = file?.Trim().Trim('"') ?? string.Empty;
            if (fileName.Length == 0)
            {
                ctx.Output.WriteLine("Usage: LOADS <filename>");
                return;
            }

            if (!File.Exists(fileName))
            {
                ctx.Output.WriteError("File " + fileName + " doesnt exist!");
                return;
            }

            SRecordLoader sRecordLoader = new SRecordLoader();
            List<SRecord> sRecords;
            try
            {
                sRecords = sRecordLoader.LoadSRecords(fileName);
            }
            catch (Exception ex) when (ex is FormatException || ex is ArgumentOutOfRangeException || ex is IndexOutOfRangeException || ex is OverflowException)
            {
                ctx.Output.WriteError("LOADS: " + fileName + " has a line that is not an S-record (" + ex.Message + "); nothing was loaded");
                return;
            }

            for (int r = 0; r < sRecords.Count; r++)
            {
                SRecord record = sRecords[r];
                switch (record.Type)
                {
                    case SRecordType.S0_Header:
                        Logger.Dbg(Encoding.ASCII.GetString(record.Data));
                        break;
                    case SRecordType.S1_Data:
                    case SRecordType.S2_Data:
                    case SRecordType.S3_Data:
                        if (record.checksum_ok)
                        {
                            Logger.Dbg($"Writing memory Address {Numeric.Num2Str(record.Address)}-{Numeric.Num2Str(record.Address + record.Len)}, Data: {BitConverter.ToString(record.Data)}");
                            for (int i = 0; i < record.Len; i++)
                            {
                                machine.mem.Bus.WriteMemory((uint)(record.Address + i), record.Data[i]);
                            }
                        }
                        else
                        {
                            string notOk = $"Checksum NOT ok for memory Address {Numeric.Num2Str(record.Address)}-{Numeric.Num2Str(record.Address + record.Len)}";
                            Logger.Dbg(notOk);
                            ctx.Output.WriteError(notOk);
                        }

                        break;
                    case SRecordType.S4_Reserved:
                        break;
                    case SRecordType.S5_Count:
                    case SRecordType.S6_Count:
                        break;
                    case SRecordType.S7_StartAddress:
                    case SRecordType.S8_StartAddress:
                    case SRecordType.S9_StartAddress:
                        Logger.Dbg($"Setting PC to {Numeric.Num2Str(record.Address)}");
                        machine.cpu.CpuRegisters.PC = record.Address;

                        // (old: currentMemPhysicalAddress = machine.cpu.CpuRegisters.PC;)
                        DumpPlace place = DumpPlaces.GetOrCreateValue(machine);
                        place.NextWord = machine.cpu.CpuRegisters.PC;
                        place.HasNextWord = true;
                        place.NextByte = machine.cpu.CpuRegisters.PC << 1;
                        place.HasNextByte = true;

                        break;
                    default:
                        break;
                }
            }
        }
    }
}
