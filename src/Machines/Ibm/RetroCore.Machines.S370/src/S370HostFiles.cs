//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.IO;
using RetroCore.Abstractions.Paths;

namespace RetroCore.Machines.S370
{
    /// <summary>
    /// The host files a device list entry names (disk and tape images, card decks, printer and
    /// punch output): how a path in an entry becomes a full path, and the value that means "no
    /// file".
    /// </summary>
    /// <remarks>
    /// One rule for every device type: <c>%VAR%</c> names such as <c>%MACHINE_MEDIA%</c> are
    /// expanded first (<see cref="RetroCorePaths.BuildVariables(string)"/>, the same names the .ini
    /// scripts use), then a relative path is taken from the machine's media folder
    /// (<see cref="RetroCorePaths.GetMachineMediaRoot(string)"/>, <c>Machines/S370/Media</c>).
    /// Read-only storage (firmware) files are the exception: a relative path is taken from the
    /// machine's ROMs folder (<see cref="ResolveRom(string)"/>).
    /// </remarks>
    public sealed class S370HostFiles
    {
        /// <summary>
        /// The value of a file field that means no file: no tape mounted, no deck in the hopper,
        /// no output file. A field of a device list entry cannot be empty, so it needs a mark; <c>*</c>
        /// is the mark TK5's own configuration uses for "no tape mounted".
        /// </summary>
        public const string NoFile = "*";

        /// <summary>The <c>%VAR%</c> name of the machine's ROMs folder (<see cref="RetroCorePaths.BuildVariables(string)"/>).</summary>
        public const string RomsVariable = "MACHINE_ROMS";

        /// <summary>The <c>%VAR%</c> names of the machine.</summary>
        private readonly IReadOnlyDictionary<string, string> _variables;

        /// <summary>Make the rule for one machine.</summary>
        /// <param name="mediaRoot">The folder a relative path is taken from.</param>
        /// <param name="variables">The <c>%VAR%</c> names a path may use.</param>
        public S370HostFiles(string mediaRoot, IReadOnlyDictionary<string, string> variables)
        {
            ArgumentNullException.ThrowIfNull(mediaRoot);
            ArgumentNullException.ThrowIfNull(variables);
            MediaRoot = mediaRoot;
            _variables = variables;
        }

        /// <summary>Gets the folder a relative path is taken from.</summary>
        public string MediaRoot { get; }

        /// <summary>True when a file field holds <see cref="NoFile"/>.</summary>
        /// <param name="text">The field as written.</param>
        /// <returns>True for "no file".</returns>
        public static bool IsNone(string text) => string.Equals((text ?? string.Empty).Trim(), NoFile, StringComparison.Ordinal);

        /// <summary>The full path of a file field: <c>%VAR%</c> names expanded, a relative path taken from the media folder.</summary>
        /// <param name="text">The path as written in the entry.</param>
        /// <returns>The full path.</returns>
        public string Resolve(string text)
        {
            string path = RetroCorePaths.Expand(text.Trim().Trim('"'), _variables);
            if (!Path.IsPathRooted(path)) path = Path.Combine(MediaRoot, path);
            return Path.GetFullPath(path);
        }

        /// <summary>
        /// The full path of a read-only storage (firmware) file: <c>%VAR%</c> names expanded, a
        /// relative path taken from the machine's ROMs folder (<c>%MACHINE_ROMS%</c>,
        /// <see cref="RetroCorePaths.GetMachineRomsRoot(string)"/>, <c>Machines/S370/ROMs</c>),
        /// the folder every RetroCore machine keeps its ROMs in.
        /// </summary>
        /// <param name="text">The path as written in the entry.</param>
        /// <returns>The full path.</returns>
        /// <exception cref="InvalidOperationException">A relative path when the machine's names do not give a ROMs folder.</exception>
        public string ResolveRom(string text)
        {
            string path = RetroCorePaths.Expand(text.Trim().Trim('"'), _variables);
            if (!Path.IsPathRooted(path))
            {
                if (!_variables.TryGetValue(RomsVariable, out string? roms) || string.IsNullOrEmpty(roms))
                {
                    throw new InvalidOperationException("the machine has no ROMs folder (%" + RomsVariable + "%) for the relative path " + path + ".");
                }

                path = Path.Combine(roms, path);
            }

            return Path.GetFullPath(path);
        }

        /// <summary>Check a read-only storage file: <see cref="NoFile"/> or a file that exists, found as <see cref="ResolveRom(string)"/> says.</summary>
        /// <param name="text">The field as written.</param>
        /// <param name="error">What is wrong, in plain words.</param>
        /// <returns>True when it can be used.</returns>
        public bool CheckRom(string text, out string error)
        {
            error = string.Empty;
            if (IsNone(text)) return true;
            string path;
            try
            {
                path = ResolveRom(text);
            }
            catch (InvalidOperationException e)
            {
                error = e.Message;
                return false;
            }

            if (File.Exists(path)) return true;
            error = "the file " + path + " does not exist.";
            return false;
        }

        /// <summary>
        /// Check a file the device reads (an image, a deck): <see cref="NoFile"/> or a file that exists.
        /// </summary>
        /// <param name="text">The field as written.</param>
        /// <param name="error">What is wrong, in plain words.</param>
        /// <returns>True when it can be used.</returns>
        public bool CheckInput(string text, out string error)
        {
            error = string.Empty;
            if (IsNone(text)) return true;
            string path = Resolve(text);
            if (File.Exists(path)) return true;
            error = "the file " + path + " does not exist.";
            return false;
        }

        /// <summary>
        /// Check a file the device writes (printer paper, punched cards): <see cref="NoFile"/>, or a
        /// path whose folder exists. The file itself is made (or emptied) when the device is built.
        /// </summary>
        /// <param name="text">The field as written.</param>
        /// <param name="error">What is wrong, in plain words.</param>
        /// <returns>True when it can be used.</returns>
        public bool CheckOutput(string text, out string error)
        {
            error = string.Empty;
            if (IsNone(text)) return true;
            string path = Resolve(text);
            string? folder = Path.GetDirectoryName(path);
            if (folder != null && Directory.Exists(folder)) return true;
            error = "the folder of the output file " + path + " does not exist.";
            return false;
        }
    }
}
