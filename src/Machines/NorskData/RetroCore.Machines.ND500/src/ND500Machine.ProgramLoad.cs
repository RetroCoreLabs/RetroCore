//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

#nullable enable

using System;
using System.IO;
using RetroCore.CPU.ND500;
using RetroCore.CPU.ND500.Helpers;
using RetroCore.Debugger.Symbols.Readers.SourceMap;
using RetroCore.Machines.Base;
using RetroCore.Machines.ND500.ProgramFiles;

namespace RetroCore.Machines.ND500
{
    // Loading a program for the debugger and for a file dropped on the window, and the names of the loaded programs.
    public partial class ND500Machine : IProgramLoadable
    {
        private const byte ProgramDomain = 1;

        // The names of the program in each domain, for the debugger. Two programs use the same addresses.
        private readonly ProgramSymbols?[] _symbols = new ProgramSymbols?[256];

        /// <inheritdoc/>
        public string[] ProgramFileExtensions => new[] { ".dom" };

        /// <summary>
        /// Not possible for the ND-500: a domain file names the segment files it needs, and they are looked for in
        /// its folder, so the file itself is needed.
        /// </summary>
        /// <param name="data">
        /// The bytes.
        /// </param>
        /// <param name="autoRun">
        /// Not used.
        /// </param>
        /// <returns>
        /// Always false.
        /// </returns>
        public bool LoadProgram(byte[] data, bool autoRun) => false;

        /// <summary>
        /// Loads a domain file into domain 1, in place of the program that is there, and makes it ready to run.
        /// </summary>
        /// <param name="path">
        /// The domain file. A source map beside it gives the debugger the source lines.
        /// </param>
        /// <param name="autoRun">
        /// Not used: the program runs when the machine runs.
        /// </param>
        /// <returns>
        /// False when the file cannot be read, otherwise true.
        /// </returns>
        /// <exception cref="InvalidDataException">
        /// The file is not a domain file, needs a segment file that is not there, or does not fit in memory.
        /// </exception>
        public bool LoadProgramFile(string path, bool autoRun)
        {
            try
            {
                CheckDomainFile(path);
                CpuND500.LoadedDomainInfo[] loaded = cpu500.GetLoadedDomains();
                if (loaded[ProgramDomain] != null && loaded[ProgramDomain].IsLoaded) cpu500.UnloadDomain(ProgramDomain);
                LoadDOMFile(path, ProgramDomain);
                KeepNames(ProgramDomain, path);
                UseNames(ProgramDomain);
                return true;
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                return false;
            }
            catch (Exception ex) when (ex is ArgumentException || ex is OutOfMemoryException)
            {
                throw new InvalidDataException(ex.Message, ex);
            }
        }

        /// <summary>
        /// Reads the names and source lines of a program that has been loaded.
        /// </summary>
        /// <param name="domain">
        /// The domain it is in.
        /// </param>
        /// <param name="path">
        /// Its domain file.
        /// </param>
        public void KeepNames(byte domain, string path)
        {
            _symbols[domain] = Nd500DomainSymbols.Read(path);
        }

        /// <summary>
        /// Gives the debugger the names of the program in a domain, when that domain becomes the executing one.
        /// </summary>
        /// <param name="domain">
        /// The domain.
        /// </param>
        public void UseNames(byte domain)
        {
            cpu500.SymbolProvider = _symbols[domain];
        }

        // Looked at before the program that is there is taken out.
        private static void CheckDomainFile(string path)
        {
            DomFile? file = DOMLoaders.LoadDomFile(path);
            if (file?.DOMhdr == null) throw new InvalidDataException("It is not an ND-500 domain file.");

            string folder = Path.GetDirectoryName(Path.GetFullPath(path)) ?? string.Empty;
            for (int i = 0; i < file.DOMhdr.SegmentDescriptors.Length; i++)
            {
                RetroCore.CPU.ND500.Helpers.Headers.SegmentDescriptor segment = file.DOMhdr.SegmentDescriptors[i];
                if (segment.IsProgramLinked) CheckSegmentFile(folder, segment.ProgramName, i);
                if (segment.IsDataLinked) CheckSegmentFile(folder, segment.DataName, i);
            }
        }

        private static void CheckSegmentFile(string folder, string? name, int segment)
        {
            if (string.IsNullOrEmpty(name) || File.Exists(Path.Combine(folder, name + ".seg"))) return;
            throw new InvalidDataException("Its segment " + Convert.ToString(segment, 8) + " (octal) is in the file " + name + ".seg, which is not beside it.");
        }
    }
}
