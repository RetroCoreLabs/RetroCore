//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;
using System.Reflection;
using System.Text;

using RetroCore.Abstractions.Machines;
using RetroCore.Abstractions.Paths;

namespace RetroCore.Hosting.Machines.Session
{
    /// <summary>
    /// Where a machine's own startup script lives and what a fresh one looks like. Every host that
    /// starts a machine runs this file, when it exists, after the machine's saved options, ports and
    /// media are applied, so the user can finish setting the machine up with CLI commands.
    /// </summary>
    /// <remarks>
    /// The file is <c>startup-&lt;machine id&gt;.cli</c> in the machine's home folder under the
    /// Machines root (the folder that holds its roms and media), ONE PER MACHINE: the Macintosh
    /// folder serves the 128K, 512K, Plus, SE and IIci, and each has its own script
    /// (<c>startup-mac512.cli</c>, <c>startup-macIIci.cli</c>, ...). There is no shared script and
    /// no fallback file: a script that mounted one disk into every model of a family put a System 7
    /// floppy into a Macintosh 512K, whose ROM cannot read it, and the machine showed a Sad Mac at
    /// every start (2026-11-02). Running the script is the host's job through its own
    /// <c>ScriptHost</c>; this class only answers where the file is and what to put in a new one,
    /// so the desktop app, the SDL host and any editor agree.
    /// </remarks>
    public static class MachineStartupScript
    {
        /// <summary>
        /// What the script's file name starts with; the machine id and <see cref="FileExtension"/> follow.
        /// </summary>
        public const string FileNamePrefix = "startup-";

        /// <summary>
        /// The script's file extension.
        /// </summary>
        public const string FileExtension = ".cli";

        /// <summary>
        /// Gives the script's file name for a machine id.
        /// </summary>
        /// <param name="machineId">
        /// The machine's id from its <c>[Machine]</c> attribute, such as <c>mac512</c>.
        /// </param>
        /// <returns>
        /// The file name, such as <c>startup-mac512.cli</c>.
        /// </returns>
        public static string FileNameFor(string machineId)
        {
            if (string.IsNullOrWhiteSpace(machineId))
            {
                throw new ArgumentException("A machine id is required: the startup script is one per machine.", nameof(machineId));
            }
            return FileNamePrefix + machineId + FileExtension;
        }

        /// <summary>
        /// Gives the startup script path for a machine class, whether or not the file exists.
        /// </summary>
        /// <param name="machineType">
        /// The machine class; its folder name and id come from its <c>[Machine]</c> attribute.
        /// </param>
        /// <returns>
        /// The absolute path of the script.
        /// </returns>
        public static string PathFor(Type machineType)
        {
            if (machineType == null) throw new ArgumentNullException(nameof(machineType));
            MachineAttribute? attribute = machineType.GetCustomAttribute<MachineAttribute>();
            string id = attribute != null && !string.IsNullOrWhiteSpace(attribute.Id) ? attribute.Id : machineType.Name;
            return Path.Combine(RetroCorePaths.GetMachineHome(machineType), FileNameFor(id));
        }

        /// <summary>
        /// Gives the startup script path for a machine folder name and machine id.
        /// </summary>
        /// <param name="folderName">
        /// The machine's folder under the Machines root.
        /// </param>
        /// <param name="machineId">
        /// The machine's id from its <c>[Machine]</c> attribute.
        /// </param>
        /// <returns>
        /// The absolute path of the script.
        /// </returns>
        public static string PathFor(string folderName, string machineId)
        {
            return Path.Combine(RetroCorePaths.GetMachineHome(folderName), FileNameFor(machineId));
        }

        /// <summary>
        /// Finds the startup script a machine class has, if any.
        /// </summary>
        /// <param name="machineType">
        /// The machine class.
        /// </param>
        /// <returns>
        /// The script's path when the file exists; otherwise <c>null</c>.
        /// </returns>
        public static string? Resolve(Type machineType)
        {
            string path = PathFor(machineType);
            return File.Exists(path) ? path : null;
        }

        /// <summary>
        /// Writes the text a new startup script starts with: what the file is for, and commented-out
        /// examples of the commands people put in one.
        /// </summary>
        /// <param name="machineDisplayName">
        /// The machine's name, for the heading.
        /// </param>
        /// <returns>
        /// The template text, with line breaks of the host platform.
        /// </returns>
        public static string Template(string machineDisplayName)
        {
            StringBuilder sb = new StringBuilder();
            sb.Append("# Startup script for ").AppendLine(machineDisplayName);
            sb.AppendLine("#");
            sb.AppendLine("# RetroCore runs this file every time THIS machine starts, after its saved");
            sb.AppendLine("# options, ports and disks are applied. It is this machine's own file: other");
            sb.AppendLine("# models in the same folder have their own. One command per line; a line that");
            sb.AppendLine("# starts with # is a comment. Every command the console accepts works here.");
            sb.AppendLine("# Type \"help\" in the console for the list, \"machine.slots\" for this");
            sb.AppendLine("# machine's drives, and \"console.list\" for its serial ports.");
            sb.AppendLine("#");
            sb.AppendLine("# Examples, remove the # to use one:");
            sb.AppendLine("#");
            sb.AppendLine("# Put a disk in the first drive:");
            sb.AppendLine("# machine.mount floppy0 path/to/disk.img");
            sb.AppendLine("#");
            sb.AppendLine("# Copy a host file onto a disk image that is not in a drive yet (on a hard-disk");
            sb.AppendLine("# image, --part picks the partition), then put the disk in:");
            sb.AppendLine("# disk.put path/to/data.img path/to/file.txt \\FOLDER --part=0");
            sb.AppendLine("# machine.mount hdd path/to/data.img --unit=1");
            sb.AppendLine("#");
            sb.AppendLine("# Listen for a terminal on TCP port 9000 on the first serial port:");
            sb.AppendLine("# console.attach ttya tcp:server:9000");
            sb.AppendLine("#");
            sb.AppendLine("# Send the machine's MIDI OUT to a MIDI device of this computer (Windows), and");
            sb.AppendLine("# feed its sound input from a microphone; audio.midi.list and audio.input.list");
            sb.AppendLine("# name the devices. With no line nothing is opened:");
            sb.AppendLine("# audio.midi.out Microsoft GS Wavetable Synth");
            sb.AppendLine("# audio.input <recording device name>");
            sb.AppendLine("#");
            sb.AppendLine("# Type a text file into the machine's keyboard once it is up:");
            sb.AppendLine("# kb.load path/to/type-this.txt");
            sb.AppendLine("#");
            sb.AppendLine("# List this board's setups (saved versions of it: settings, disks, BIOS settings);");
            sb.AppendLine("# the machine has already started with the one in use when this file runs:");
            sb.AppendLine("# machine.setup.list");
            sb.AppendLine("#");
            sb.AppendLine("# Start a board with a setup, in a script run before any machine is started");
            sb.AppendLine("# (script.run, or retrocore-cli --setup):");
            sb.AppendLine("# machine.start <board> --setup=\"<setup name>\"");
            sb.AppendLine("#");
            sb.AppendLine("# Say something in the console when the script is done:");
            sb.AppendLine("# echo Startup script finished.");
            return sb.ToString();
        }
    }
}
