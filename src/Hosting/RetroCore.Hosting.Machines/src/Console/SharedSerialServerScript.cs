//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using RetroCore.Transports.Tcp;

namespace RetroCore.Hosting.Machines.Console
{
    /// <summary>
    /// The machine's shared serial server settings as the <c>console.mux</c> lines of its startup
    /// script: read from the script, checked, and written back into it in place of the old lines.
    /// </summary>
    /// <remarks>
    /// <para>The settings live only in the startup script (<c>startup-&lt;machine id&gt;.cli</c>,
    /// <see cref="Session.MachineStartupScript"/>), as the commands a person would type, so the
    /// script stays the one place they are kept and every host runs them the same way at every
    /// start. The desktop app's settings window (the server section of the Ports page) and the
    /// <c>console.mux.save</c> command both write them through this class; nothing else does.</para>
    /// <para>Writing takes every line that starts with <c>console.mux</c> out of the script and
    /// puts the new block where the first of them was (at the end when there was none). Every
    /// other line, comments included, stays as it was. The block is written in the order the
    /// commands need: the menu key, top line and SSH login first, because they hold only for
    /// servers started after them, then the lines that start the servers.</para>
    /// <para>The SSH password is written as typed, as <c>console.mux.ssh.password</c> takes it. The
    /// script is in the person's own settings folder, never in a repository.</para>
    /// <para>Added 2026-11-18 (shared serial server design, "Settings").</para>
    /// </remarks>
    public sealed class SharedSerialServerScript
    {
        // ── Constants ──

        /// <summary>The command every line this class owns starts with.</summary>
        public const string CommandPrefix = "console.mux";

        /// <summary>The telnet port a new setting starts with.</summary>
        public const int DefaultTelnetPort = 2300;

        /// <summary>The SSH port a new setting starts with.</summary>
        public const int DefaultSshPort = 2322;

        // ── Properties ──

        /// <summary>Gets or sets a value indicating whether the telnet side starts with the machine.</summary>
        public bool TelnetOn { get; set; }

        /// <summary>Gets or sets the telnet port (1-65535).</summary>
        public int TelnetPort { get; set; } = DefaultTelnetPort;

        /// <summary>
        /// Gets or sets a value indicating whether telnet takes clients from any address (the
        /// <c>all</c> word); false, the default, is this computer and the local network only.
        /// </summary>
        public bool TelnetAnyAddress { get; set; }

        /// <summary>
        /// Gets or sets which network cards the server listens on (<c>console.mux.listen</c>):
        /// <c>all</c> (the default, writes no line), <c>local</c>, a card's name or an IPv4 address.
        /// </summary>
        public string ListenAddress { get; set; } = SharedSerialServerOptions.DefaultListenAddress;

        /// <summary>Gets or sets a value indicating whether the SSH side starts with the machine.</summary>
        public bool SshOn { get; set; }

        /// <summary>Gets or sets the SSH port (1-65535).</summary>
        public int SshPort { get; set; } = DefaultSshPort;

        /// <summary>Gets or sets the menu key, a control character; see <see cref="SharedSerialServerOptions.TryParseMenuKey"/>.</summary>
        public byte MenuKey { get; set; } = SharedSerialServerOptions.DefaultMenuKey;

        /// <summary>Gets or sets the menu's top line; empty or the default writes no line.</summary>
        public string Banner { get; set; } = string.Empty;

        /// <summary>Gets or sets the SSH user name; empty writes no line.</summary>
        public string SshUser { get; set; } = string.Empty;

        /// <summary>Gets or sets the SSH password; empty writes no line.</summary>
        public string SshPassword { get; set; } = string.Empty;

        /// <summary>Gets or sets the SSH key file (authorized_keys lines); empty writes no line.</summary>
        public string SshKeyFile { get; set; } = string.Empty;

        /// <summary>
        /// Gets the 3270 settings (<c>console.mux.3270...</c> lines, serial-port-shared-server-design.md
        /// "3270 terminals"). Only the 3270 members of this options object are read or written here;
        /// the rules for each line live once, in <see cref="SharedSerialServerOptions.TryApply3270Setting"/>
        /// and <see cref="SharedSerialServerOptions.Setting3270Lines"/>. Added 2026-12-02.
        /// </summary>
        public SharedSerialServerOptions Options3270 { get; } = new SharedSerialServerOptions();

        // ── Public methods ──

        /// <summary>
        /// Reads the <c>console.mux</c> lines of a startup script. A line it cannot read is left
        /// out of the result (the script itself still says what it says).
        /// </summary>
        /// <param name="scriptText">The script's text; null or empty for none.</param>
        /// <returns>The settings; the defaults (nothing on) when the script has no such line.</returns>
        public static SharedSerialServerScript Read(string? scriptText)
        {
            SharedSerialServerScript s = new SharedSerialServerScript();
            if (string.IsNullOrEmpty(scriptText)) return s;
            string[] lines = scriptText.Replace("\r\n", "\n").Split('\n');
            for (int i = 0; i < lines.Length; i++)
            {
                string line = lines[i].Trim();
                if (!IsOwnLine(line)) continue;
                string command = FirstWord(line, out string rest);
                if (Is3270Line(command))
                {
                    s.Options3270.TryApply3270Setting(command, rest, out _);
                }
                else if (string.Equals(command, "console.mux", StringComparison.OrdinalIgnoreCase))
                {
                    s.ReadStartLine(rest);
                }
                else if (string.Equals(command, SharedSerialServerOptions.LineListen, StringComparison.OrdinalIgnoreCase))
                {
                    if (rest.Length > 0) s.ListenAddress = rest;
                }
                else if (string.Equals(command, "console.mux.key", StringComparison.OrdinalIgnoreCase))
                {
                    if (SharedSerialServerOptions.TryParseMenuKey(rest, out byte key, out _)) s.MenuKey = key;
                }
                else if (string.Equals(command, "console.mux.banner", StringComparison.OrdinalIgnoreCase))
                {
                    s.Banner = rest;
                }
                else if (string.Equals(command, "console.mux.ssh.user", StringComparison.OrdinalIgnoreCase))
                {
                    s.SshUser = rest;
                }
                else if (string.Equals(command, "console.mux.ssh.password", StringComparison.OrdinalIgnoreCase))
                {
                    s.SshPassword = IsOff(rest) ? string.Empty : rest;
                }
                else if (string.Equals(command, "console.mux.ssh.keys", StringComparison.OrdinalIgnoreCase))
                {
                    s.SshKeyFile = IsOff(rest) ? string.Empty : rest.Trim('"');
                }
            }
            return s;
        }

        /// <summary>
        /// Reads the settings from a startup script file.
        /// </summary>
        /// <param name="path">The script's path.</param>
        /// <returns>The settings; the defaults when the file does not exist.</returns>
        public static SharedSerialServerScript Load(string path)
        {
            if (path == null) throw new ArgumentNullException(nameof(path));
            return Read(File.Exists(path) ? File.ReadAllText(path) : null);
        }

        /// <summary>
        /// Says what is wrong with the settings, in words a person can act on, or null when they
        /// can be written.
        /// </summary>
        /// <returns>The first problem, or null.</returns>
        public string? Problem()
        {
            if (TelnetOn && (TelnetPort < 1 || TelnetPort > 65535)) return "The telnet port must be a number from 1 to 65535.";
            if (SshOn && (SshPort < 1 || SshPort > 65535)) return "The SSH port must be a number from 1 to 65535.";
            if (TelnetOn && SshOn && TelnetPort == SshPort) return "Telnet and SSH need two different ports.";
            if (!SharedSerialServerOptions.TryParseMenuKey(SharedSerialServerOptions.MenuKeyText(MenuKey), out _, out string? keyError)) return keyError;
            string listen = ListenAddress.Trim();
            if (listen.Length == 0 || HasLineBreak(listen)) return "The listen setting must be all, local, a network card's name or an IPv4 address.";
            if (!RetroCore.Abstractions.Network.HostListenAddresses.TryResolve(listen, out _, out string listenError)) return "Listen on: " + listenError;
            if (HasLineBreak(Banner) || HasLineBreak(SshUser) || HasLineBreak(SshPassword) || HasLineBreak(SshKeyFile))
            {
                return "A setting cannot have a line break in it.";
            }
            if (SshUser.Trim().Length > 0 && SshUser.Trim().IndexOf(' ') >= 0) return "The SSH user name cannot have a space in it.";
            if (SshPassword.Length > 0 && (SshPassword[0] == '-' || SshPassword != SshPassword.Trim() || IsOff(SshPassword)))
            {
                return "The SSH password cannot start with '-', start or end with a space, or be the word 'off' (the startup script line would read it differently).";
            }
            if (HasLineBreak(Options3270.Busy3270Text)) return "A setting cannot have a line break in it.";
            // Every 3270 line must read back as written: the same rules as the console command.
            List<string> lines3270 = Options3270.Setting3270Lines();
            SharedSerialServerOptions check = new SharedSerialServerOptions();
            for (int i = 0; i < lines3270.Count; i++)
            {
                string command = FirstWord(lines3270[i], out string rest);
                if (!check.TryApply3270Setting(command, rest, out string? error)) return error;
            }
            if (SshOn)
            {
                if (SshUser.Trim().Length == 0) return "SSH needs a user name.";
                if (SshPassword.Length == 0 && SshKeyFile.Trim().Length == 0) return "SSH needs a password or a key file for its user.";
            }
            return null;
        }

        /// <summary>
        /// The <c>console.mux</c> lines for these settings, in the order the commands need.
        /// </summary>
        /// <returns>The lines; none when nothing is set.</returns>
        public List<string> Lines()
        {
            List<string> lines = new List<string>(8);
            if (MenuKey != SharedSerialServerOptions.DefaultMenuKey)
            {
                lines.Add("console.mux.key " + SharedSerialServerOptions.MenuKeyText(MenuKey));
            }
            string banner = Banner.Trim();
            if (banner.Length > 0 && !string.Equals(banner, SharedSerialServerOptions.DefaultBanner, StringComparison.Ordinal))
            {
                lines.Add("console.mux.banner " + banner);
            }
            string listenOn = ListenAddress.Trim();
            if (listenOn.Length > 0 && !string.Equals(listenOn, SharedSerialServerOptions.DefaultListenAddress, StringComparison.OrdinalIgnoreCase))
            {
                lines.Add(SharedSerialServerOptions.LineListen + " " + listenOn);
            }
            if (SshUser.Trim().Length > 0) lines.Add("console.mux.ssh.user " + SshUser.Trim());
            if (SshPassword.Length > 0) lines.Add("console.mux.ssh.password " + SshPassword);
            if (SshKeyFile.Trim().Length > 0) lines.Add("console.mux.ssh.keys " + SshKeyFile.Trim());
            // The 3270 lines, defaults left out; before the start lines like the other settings.
            lines.AddRange(Options3270.Setting3270Lines());
            if (TelnetOn)
            {
                lines.Add("console.mux " + TelnetPort.ToString(CultureInfo.InvariantCulture) + " telnet " + (TelnetAnyAddress ? "all" : "local"));
            }
            if (SshOn)
            {
                lines.Add("console.mux " + SshPort.ToString(CultureInfo.InvariantCulture) + " ssh");
            }
            return lines;
        }

        /// <summary>
        /// Puts these settings into a script's text: every <c>console.mux</c> line comes out, and
        /// the new lines go where the first of them was, or at the end.
        /// </summary>
        /// <param name="scriptText">The script's text; null or empty for a new script.</param>
        /// <returns>The new text, with the line breaks the old text used (the host's for a new one).</returns>
        public string WriteInto(string? scriptText)
        {
            string text = scriptText ?? string.Empty;
            string newline = text.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : (text.Length > 0 ? "\n" : Environment.NewLine);
            string[] lines = text.Replace("\r\n", "\n").Split('\n');
            int count = lines.Length;
            if (count > 0 && lines[count - 1].Length == 0) count--;   // the break after the last line

            List<string> block = Lines();
            StringBuilder sb = new StringBuilder(text.Length + 256);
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
                sb.Append("# The shared serial server (written by the settings window or console.mux.save):").Append(newline);
                AppendLines(sb, block, newline);
            }
            return sb.ToString();
        }

        /// <summary>
        /// Writes these settings into a machine's startup script file, making the file from the
        /// template when it does not exist yet.
        /// </summary>
        /// <param name="path">The script's path.</param>
        /// <param name="machineDisplayName">The machine's name, for a new script's heading.</param>
        /// <param name="problem">What went wrong, or null.</param>
        /// <returns>True when the file was written.</returns>
        public bool Save(string path, string machineDisplayName, out string? problem)
        {
            if (path == null) throw new ArgumentNullException(nameof(path));
            problem = Problem();
            if (problem != null) return false;
            try
            {
                string old = File.Exists(path) ? File.ReadAllText(path) : Session.MachineStartupScript.Template(machineDisplayName ?? string.Empty);
                string folder = Path.GetDirectoryName(path) ?? string.Empty;
                if (folder.Length > 0) Directory.CreateDirectory(folder);
                File.WriteAllText(path, WriteInto(old));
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

        // A line this class owns: a command that starts with console.mux (not a comment).
        private static bool IsOwnLine(string trimmed)
        {
            if (!trimmed.StartsWith(CommandPrefix, StringComparison.OrdinalIgnoreCase)) return false;
            if (trimmed.Length == CommandPrefix.Length) return true;
            char next = trimmed[CommandPrefix.Length];
            return next == ' ' || next == '\t' || next == '.';
        }

        // A console.mux.3270 or console.mux.3270.<setting> line.
        private static bool Is3270Line(string command)
        {
            if (!command.StartsWith(SharedSerialServerOptions.Line3270Mode, StringComparison.OrdinalIgnoreCase)) return false;
            return command.Length == SharedSerialServerOptions.Line3270Mode.Length || command[SharedSerialServerOptions.Line3270Mode.Length] == '.';
        }

        // The command word and the rest of the line, trimmed.
        private static string FirstWord(string line, out string rest)
        {
            int space = 0;
            while (space < line.Length && line[space] != ' ' && line[space] != '\t') space++;
            rest = space < line.Length ? line.Substring(space).Trim() : string.Empty;
            return line.Substring(0, space);
        }

        // console.mux <port> [telnet|ssh] [local|all]; status and stop lines are not settings.
        private void ReadStartLine(string rest)
        {
            string[] words = rest.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
            if (words.Length == 0 || !int.TryParse(words[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out int port)) return;
            bool ssh = words.Length > 1 && string.Equals(words[1], "ssh", StringComparison.OrdinalIgnoreCase);
            if (ssh)
            {
                SshOn = true;
                SshPort = port;
                return;
            }
            TelnetOn = true;
            TelnetPort = port;
            TelnetAnyAddress = words.Length > 2 && string.Equals(words[2], "all", StringComparison.OrdinalIgnoreCase);
        }

        private static bool IsOff(string value)
        {
            return string.Equals(value.Trim(), "off", StringComparison.OrdinalIgnoreCase);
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
