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
using RetroCore.Common.Format;
using RetroCore.CPU.Base;
using RetroCore.Debugger.Abstractions;
using RetroCore.Debugger.Symbols.Readers.Cc65;
using RetroCore.Debugger.Symbols.Readers.SourceMap;

namespace RetroCore.Machines.Base
{
    /// <summary>
    /// Loads a program file into any machine: the machine's own kinds of program its own way, and the text formats
    /// that every machine can take.
    /// </summary>
    /// <remarks>
    /// Motorola S-record and Intel HEX files say themselves where each byte goes and where the program starts, so
    /// no machine needs a loader of its own for them. They are known by their content. Memory is written as the
    /// debugger writes it, through the processor's address translation. A load that meets memory it cannot write
    /// is refused, and memory is put back as it was.
    /// </remarks>
    public static class ProgramFileLoader
    {
        private static readonly ProgramFileReader[] Readers = { new SRecordProgramReader(), new IntelHexProgramReader() };

        // What a refusal starts with when the loader names the file itself; the file's path follows it.
        private const string RefusalLead = "Failed to load program: ";

        /// <summary>
        /// Tells whether <see cref="TryLoad(MachineBase, string, bool, out string)"/> has a way to load a file: the machine names its ending or takes any
        /// file, or the file is an S-record or Intel HEX file.
        /// </summary>
        /// <param name="machine">
        /// The machine.
        /// </param>
        /// <param name="path">
        /// The file.
        /// </param>
        /// <returns>
        /// True when it has.
        /// </returns>
        public static bool Knows(MachineBase machine, string path)
        {
            return (machine is IProgramLoadable own && TakesEnding(own, path)) || FindTextReader(path, out _) != null;
        }

        /// <summary>
        /// Loads a program file, with its names and source lines when a debug file of the cc65 tools lies beside it
        /// (<c>game.dbg</c> for <c>game.prg</c>).
        /// </summary>
        /// <param name="machine">
        /// The machine. Call this on the machine's thread, or while it stands still.
        /// </param>
        /// <param name="path">
        /// The file.
        /// </param>
        /// <param name="autoRun">
        /// Whether the machine's own loader may start the program. A text format only sets the program counter.
        /// </param>
        /// <param name="problem">
        /// Why the file was not loaded; empty when it was.
        /// </param>
        /// <returns>
        /// True when the file was loaded.
        /// </returns>
        public static bool TryLoad(MachineBase machine, string path, bool autoRun, out string problem)
        {
            return TryLoad(machine, path, autoRun, out problem, out _);
        }

        /// <summary>
        /// Loads a program file as <see cref="TryLoad(MachineBase, string, bool, out string)"/> does, and hands on what
        /// the machine has to say to the user about a file it loaded.
        /// </summary>
        /// <param name="machine">
        /// The machine. Call this on the machine's thread, or while it stands still.
        /// </param>
        /// <param name="path">
        /// The file.
        /// </param>
        /// <param name="autoRun">
        /// Whether the machine's own loader may start the program. A text format only sets the program counter.
        /// </param>
        /// <param name="problem">
        /// Why the file was not loaded; empty when it was.
        /// </param>
        /// <param name="note">
        /// What the machine says about the file it loaded (<see cref="IProgramLoadable.TryLoadProgramFile"/>); empty
        /// when it says nothing, and when the file was not loaded.
        /// </param>
        /// <returns>
        /// True when the file was loaded.
        /// </returns>
        public static bool TryLoad(MachineBase machine, string path, bool autoRun, out string problem, out string note)
        {
            ArgumentNullException.ThrowIfNull(machine);
            note = string.Empty;

            // Read before memory is touched: a load that is refused changes nothing.
            if (!TryReadNames(path, out ProgramSymbols? names, out problem)) return false;
            if (!TryLoadFile(machine, path, autoRun, out problem)) return false;
            SetNames(machine, names);

            // A machine's loader gives its words about a file it took in the same text as its reason for a refusal.
            note = problem ?? string.Empty;
            problem = string.Empty;
            return true;
        }

        private static bool TryLoadFile(MachineBase machine, string path, bool autoRun, out string problem)
        {
            IProgramLoadable? own = machine as IProgramLoadable;
            if (own == null || !TakesEnding(own, path))
            {
                ProgramFileReader? reader = FindTextReader(path, out byte[] file);
                if (reader != null)
                {
                    if (TryPlaceText(machine, reader, file, out string reason))
                    {
                        problem = string.Empty;
                        return true;
                    }
                    problem = Refusal(path, reason);
                    return false;
                }
            }
            if (own != null) return own.TryLoadProgramFile(path, autoRun, out problem);

            problem = "This machine cannot load a program file: " + path;
            return false;
        }

        /// <summary>
        /// Makes the text of a refusal that names the file: "Failed to load program:", the path, and the reason after
        /// a full stop when there is one.
        /// </summary>
        /// <param name="path">
        /// The file that was not loaded.
        /// </param>
        /// <param name="reason">
        /// Why, in whole sentences; empty when it is not known.
        /// </param>
        /// <returns>
        /// The text, as <see cref="TryLoad(MachineBase, string, bool, out string)"/> gives it as the problem.
        /// </returns>
        public static string Refusal(string path, string reason)
        {
            return string.IsNullOrEmpty(reason) ? RefusalLead + path : RefusalLead + path + ". " + reason;
        }

        /// <summary>
        /// Takes the reason out of the problem a load gave: the text without the lead that names the file.
        /// </summary>
        /// <remarks>
        /// A host that names the file itself (a file dropped on the window) shows this after its own words, so the
        /// file is not named twice. A problem that <see cref="Refusal"/> did not make is a machine's own sentence and
        /// comes back as it is.
        /// </remarks>
        /// <param name="path">
        /// The file that was not loaded, as it was given to the load.
        /// </param>
        /// <param name="problem">
        /// The problem the load gave.
        /// </param>
        /// <returns>
        /// The reason in whole sentences; empty when the load gave none.
        /// </returns>
        public static string ReasonOf(string path, string problem)
        {
            if (string.IsNullOrEmpty(problem)) return string.Empty;
            string lead = RefusalLead + path;
            if (!problem.StartsWith(lead, StringComparison.Ordinal)) return problem;
            string rest = problem.Substring(lead.Length);
            return rest.StartsWith(". ", StringComparison.Ordinal) ? rest.Substring(2) : rest;
        }

        /// <summary>
        /// Puts plain bytes into memory.
        /// </summary>
        /// <param name="machine">
        /// The machine. Call this on the machine's thread, or while it stands still.
        /// </param>
        /// <param name="bytes">
        /// The bytes.
        /// </param>
        /// <param name="address">
        /// Where the first one goes, counted as the machine counts: words on the ND-100.
        /// </param>
        /// <param name="start">
        /// Where the program starts, or null to leave the program counter alone.
        /// </param>
        /// <param name="problem">
        /// Why nothing was loaded; empty when it was.
        /// </param>
        /// <param name="path">
        /// The file the bytes are from, to take its names and source lines as <see cref="TryLoad(MachineBase, string, bool, out string)"/> does; null for none.
        /// </param>
        /// <returns>
        /// True when the bytes are in memory.
        /// </returns>
        public static bool TryLoadBytes(MachineBase machine, byte[] bytes, uint address, uint? start, out string problem, string? path = null)
        {
            ArgumentNullException.ThrowIfNull(machine);
            ArgumentNullException.ThrowIfNull(bytes);
            ProgramImage image = new ProgramImage("plain bytes", (machine as IMachineDebugMemory)?.BytesPerAddress ?? 1) { EntryPoint = start };
            image.Add(new ProgramPart(address, bytes, (ulong)bytes.Length, ProgramSpace.Any));
            ProgramSymbols? names = null;
            if (path != null && !TryReadNames(path, out names, out problem)) return false;
            if (!TryPlace(machine, image, out problem)) return false;
            if (path != null) SetNames(machine, names);
            return true;
        }

        // False only when a debug file is there and cannot be read.
        private static bool TryReadNames(string path, out ProgramSymbols? names, out string problem)
        {
            names = null;
            problem = string.Empty;
            try
            {
                names = Cc65DebugFile.ReadBeside(path);
                return true;
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                problem = "The debug file beside " + path + " cannot be read. " + ex.Message;
                return false;
            }
        }

        // The names of the program loaded before do not belong to this one. Names from elsewhere stay.
        private static void SetNames(MachineBase machine, ProgramSymbols? names)
        {
            if (names != null || machine.Cpu.SymbolProvider is ProgramSymbols { Name: Cc65DebugFile.ProviderName })
            {
                machine.Cpu.SymbolProvider = names;
            }
        }

        private static bool TakesEnding(IProgramLoadable own, string path)
        {
            // A machine that names no ending looks at the content of every file itself.
            string[] endings = own.ProgramFileExtensions;
            if (endings.Length == 0) return true;
            for (int i = 0; i < endings.Length; i++)
            {
                if (path.EndsWith(endings[i], StringComparison.OrdinalIgnoreCase)) return true;
            }
            return false;
        }

        // Null for a file that is neither format, or cannot be read; then the machine's own loader tells what is wrong.
        private static ProgramFileReader? FindTextReader(string path, out byte[] file)
        {
            try
            {
                file = File.ReadAllBytes(path);
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                file = Array.Empty<byte>();
            }
            return ProgramFileReader.Find(Readers, file);
        }

        private static bool TryPlaceText(MachineBase machine, ProgramFileReader reader, byte[] file, out string problem)
        {
            ProgramImage image;
            try
            {
                image = reader.Read(file);
            }
            catch (FormatException ex)
            {
                problem = ex.Message;
                return false;
            }
            return TryPlace(machine, image, out problem);
        }

        private static bool TryPlace(MachineBase machine, ProgramImage image, out string problem)
        {
            CpuBase? cpu = machine.Cpu;
            if (cpu == null)
            {
                problem = "The machine has no processor.";
                return false;
            }

            IReadOnlyList<ProgramPart> parts = image.Parts;
            for (int i = 0; i < parts.Count; i++)
            {
                ulong addresses = (parts[i].MemorySize + (ulong)image.BytesPerAddress - 1) / (ulong)image.BytesPerAddress;
                if (parts[i].Address > cpu.AddressMask || addresses > (ulong)cpu.AddressMask + 1 - parts[i].Address)
                {
                    problem = "It has bytes for addresses above 0x" + cpu.AddressMask.ToString("X") + ", the last one of this processor.";
                    return false;
                }
            }

            byte[][] before = new byte[parts.Count][];
            int written = 0;
            problem = string.Empty;
            for (; written < parts.Count && problem.Length == 0; written++)
            {
                uint address = (uint)parts[written].Address;
                byte[] bytes = new byte[parts[written].MemorySize];
                parts[written].Bytes.CopyTo(bytes);
                before[written] = Read(machine, cpu, address, bytes.Length);
                Write(machine, cpu, address, bytes);
                int wrong = Read(machine, cpu, address, bytes.Length).AsSpan().CommonPrefixLength(bytes);
                if (wrong < bytes.Length)
                {
                    problem = "There is no memory that can be written at 0x" + (address + (uint)(wrong / image.BytesPerAddress)).ToString("X4")
                        + ". On a machine whose start-up program sets up its memory, let that run first.";
                }
            }

            if (problem.Length == 0 && image.EntryPoint.HasValue && !TryStartAt(cpu, image, out problem) && problem.Length == 0)
            {
                problem = "It cannot start there.";
            }
            if (problem.Length == 0) return true;

            // Backwards: where two parts lie over each other, the first one saved holds what was there.
            for (int i = written - 1; i >= 0; i--) Write(machine, cpu, (uint)parts[i].Address, before[i]);
            return false;
        }

        private static bool TryStartAt(CpuBase cpu, ProgramImage image, out string problem)
        {
            ulong entry = image.EntryPoint!.Value;
            string? error = null;
            if (entry <= uint.MaxValue && cpu.TryStartAddress((uint)entry, image.EntrySegment, out error))
            {
                problem = string.Empty;
                return true;
            }
            problem = "The program counter cannot be set to its start 0x" + entry.ToString("X4") + (error == null ? "." : ": " + error + ".");
            return false;
        }

        // The way the debugger reads and writes memory: a machine with address spaces of its own does it itself.
        private static byte[] Read(MachineBase machine, CpuBase cpu, uint address, int count)
        {
            if (machine is IMachineDebugMemory own) return own.ReadDebugMemory(Place(address), count, out _);
            byte[] bytes = new byte[count];
            for (int i = 0; i < count; i++) bytes[i] = cpu.ReadByteForDebugger(address + (uint)i);
            return bytes;
        }

        private static void Write(MachineBase machine, CpuBase cpu, uint address, byte[] bytes)
        {
            if (machine is IMachineDebugMemory own)
            {
                own.WriteDebugMemory(Place(address), bytes, out _);
                return;
            }
            for (int i = 0; i < bytes.Length; i++) cpu.WriteByteForDebugger(address + (uint)i, bytes[i]);
        }

        private static DebugMemoryReference Place(uint address) => new DebugMemoryReference { Space = DebugAddressSpace.Virtual, Pil = -1, Address = address };
    }
}
