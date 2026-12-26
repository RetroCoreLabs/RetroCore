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

namespace RetroCore.Hosting.Machines.Audio
{
    /// <summary>
    /// The machine's host sound devices (MIDI output, recording input) as the
    /// <c>audio.midi.out</c> and <c>audio.input</c> lines of its startup script: read from the
    /// script and written back into it in place of the old lines.
    /// </summary>
    /// <remarks>
    /// <para>The settings live only in the startup script (<c>startup-&lt;machine id&gt;.cli</c>,
    /// <see cref="Session.MachineStartupScript"/>), as the commands a person would type, so every
    /// host runs them the same way at every start. The desktop app's settings window (the Sound
    /// section of the Ports page) writes them through this class.</para>
    /// <para>Writing takes every <c>audio.midi.out</c> and <c>audio.input</c> line out of the
    /// script and puts the new ones where the first of them was (at the end when there was none).
    /// Every other line, comments included, stays as it was. "None" writes no line: with no line
    /// nothing is opened, the default.</para>
    /// </remarks>
    public sealed class HostAudioScript
    {
        // ── Constants ──

        /// <summary>The command that chooses the MIDI output device.</summary>
        public const string MidiOutCommand = "audio.midi.out";

        /// <summary>The command that chooses the recording device.</summary>
        public const string InputCommand = "audio.input";

        // ── Properties ──

        /// <summary>Gets or sets the MIDI output device's name; empty for none.</summary>
        public string MidiOut { get; set; } = string.Empty;

        /// <summary>Gets or sets the recording device's name; empty for none.</summary>
        public string Input { get; set; } = string.Empty;

        // ── Public methods ──

        /// <summary>
        /// Reads the lines from a startup script's text; the last line of each kind wins, as it
        /// would when the script runs.
        /// </summary>
        /// <param name="scriptText">The script's text; null or empty for none.</param>
        /// <returns>The settings; none chosen when the script has no such line.</returns>
        public static HostAudioScript Read(string? scriptText)
        {
            HostAudioScript s = new HostAudioScript();
            if (string.IsNullOrEmpty(scriptText)) return s;
            string[] lines = scriptText.Replace("\r\n", "\n").Split('\n');
            for (int i = 0; i < lines.Length; i++)
            {
                string line = lines[i].Trim();
                string command = FirstWord(line, out string rest);
                string value = IsNone(rest) ? string.Empty : rest.Trim('"');
                if (string.Equals(command, MidiOutCommand, StringComparison.OrdinalIgnoreCase)) s.MidiOut = value;
                else if (string.Equals(command, InputCommand, StringComparison.OrdinalIgnoreCase)) s.Input = value;
            }
            return s;
        }

        /// <summary>
        /// Reads the settings from a startup script file.
        /// </summary>
        /// <param name="path">The script's path.</param>
        /// <returns>The settings; none chosen when the file does not exist.</returns>
        public static HostAudioScript Load(string path)
        {
            if (path == null) throw new ArgumentNullException(nameof(path));
            return Read(File.Exists(path) ? File.ReadAllText(path) : null);
        }

        /// <summary>
        /// The lines for these settings.
        /// </summary>
        /// <returns>The lines; none when nothing is chosen.</returns>
        public List<string> Lines()
        {
            List<string> lines = new List<string>(2);
            if (MidiOut.Trim().Length > 0) lines.Add(MidiOutCommand + " " + MidiOut.Trim());
            if (Input.Trim().Length > 0) lines.Add(InputCommand + " " + Input.Trim());
            return lines;
        }

        /// <summary>
        /// Puts these settings into a script's text.
        /// </summary>
        /// <param name="scriptText">The script's text; null or empty for a new script.</param>
        /// <returns>The new text, with the line breaks the old text used (the host's for a new one).</returns>
        public string WriteInto(string? scriptText)
        {
            string text = scriptText ?? string.Empty;
            string newline = text.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : (text.Length > 0 ? "\n" : Environment.NewLine);
            string[] lines = text.Replace("\r\n", "\n").Split('\n');
            int count = lines.Length;
            if (count > 0 && lines[count - 1].Length == 0) count--;

            List<string> block = Lines();
            StringBuilder sb = new StringBuilder(text.Length + 128);
            bool placed = false;
            for (int i = 0; i < count; i++)
            {
                if (IsOwnLine(lines[i].Trim()))
                {
                    if (!placed)
                    {
                        AppendLines(sb, block, newline);
                        placed = true;
                    }
                    continue;
                }
                sb.Append(lines[i]).Append(newline);
            }
            if (!placed && block.Count > 0)
            {
                if (sb.Length > 0) sb.Append(newline);
                sb.Append("# Host sound devices (written by the settings window):").Append(newline);
                AppendLines(sb, block, newline);
            }
            return sb.ToString();
        }

        /// <summary>
        /// Writes these settings into a machine's startup script file, making the file from the
        /// template when it does not exist yet and something is chosen.
        /// </summary>
        /// <param name="path">The script's path.</param>
        /// <param name="machineDisplayName">The machine's name, for a new script's heading.</param>
        /// <param name="problem">What went wrong, or null.</param>
        /// <returns>True when the file was written or nothing needed writing.</returns>
        public bool Save(string path, string machineDisplayName, out string? problem)
        {
            if (path == null) throw new ArgumentNullException(nameof(path));
            problem = null;
            if (HasLineBreak(MidiOut) || HasLineBreak(Input))
            {
                problem = "A device name cannot have a line break in it.";
                return false;
            }
            try
            {
                bool exists = File.Exists(path);
                if (!exists && Lines().Count == 0) return true;
                string old = exists ? File.ReadAllText(path) : Session.MachineStartupScript.Template(machineDisplayName ?? string.Empty);
                string updated = WriteInto(old);
                if (exists && string.Equals(old, updated, StringComparison.Ordinal)) return true;
                string folder = Path.GetDirectoryName(path) ?? string.Empty;
                if (folder.Length > 0) Directory.CreateDirectory(folder);
                File.WriteAllText(path, updated);
                return true;
            }
            catch (IOException ex)
            {
                problem = "The startup script could not be written: " + ex.Message;
                return false;
            }
            catch (UnauthorizedAccessException ex)
            {
                problem = "The startup script could not be written: " + ex.Message;
                return false;
            }
        }

        // ── Private methods ──

        private static bool IsOwnLine(string trimmed)
        {
            string command = FirstWord(trimmed, out _);
            return string.Equals(command, MidiOutCommand, StringComparison.OrdinalIgnoreCase)
                || string.Equals(command, InputCommand, StringComparison.OrdinalIgnoreCase);
        }

        private static string FirstWord(string line, out string rest)
        {
            int space = 0;
            while (space < line.Length && line[space] != ' ' && line[space] != '\t') space++;
            rest = space < line.Length ? line.Substring(space).Trim() : string.Empty;
            return line.Substring(0, space);
        }

        private static bool IsNone(string value)
        {
            string v = value.Trim();
            return v.Length == 0 || string.Equals(v, "none", StringComparison.OrdinalIgnoreCase);
        }

        private static bool HasLineBreak(string value)
        {
            return value.IndexOf('\n') >= 0 || value.IndexOf('\r') >= 0;
        }

        private static void AppendLines(StringBuilder sb, List<string> lines, string newline)
        {
            for (int i = 0; i < lines.Count; i++)
            {
                sb.Append(lines[i]).Append(newline);
            }
        }
    }
}
