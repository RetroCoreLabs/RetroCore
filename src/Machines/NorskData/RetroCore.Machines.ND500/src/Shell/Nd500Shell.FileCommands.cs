//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;
using System.Text;
using RetroCore.CPU.ND500.Sintran.FileSystem;

namespace RetroCore.Machines.ND500.Shell
{
    /// <summary>
    /// The ND-500 shell's file commands - the SINTRAN file-maintenance surface.
    /// </summary>
    /// <remarks>
    /// Ported from nd500x nd500x_shell.c. Every path resolves as
    /// "&lt;root&gt;/&lt;USER&gt;/&lt;NAME&gt;.&lt;TYPE&gt;"; reads fall back to the SYSTEM
    /// directory, writes never do.
    /// <para>
    /// nd500x also has an EDIT command that opens the file in VS Code on the host. It is
    /// deliberately NOT ported: it is a developer convenience rather than SINTRAN behaviour, and
    /// LED - the real ND screen editor - now runs as a domain, so editing belongs inside the
    /// emulated system.
    /// </para>
    /// </remarks>
    public partial class Nd500Shell
    {
        /// <summary>Reported when a command that needs a file name was given none.</summary>
        public const string MsgFileNameMissing = "FILE NAME MISSING";

        /// <summary>Reported when a named file does not exist.</summary>
        public const string MsgNoSuchFileName = "NO SUCH FILE NAME";

        /// <summary>Reported when CREATE-FILE is asked for a name that is already taken.</summary>
        public const string MsgFileAlreadyExists = "FILE ALREADY EXISTS";

        /// <summary>Reported when a file cannot be created or written.</summary>
        public const string MsgCannotCreateFile = "CANNOT CREATE FILE";

        private void RegisterFileCommands()
        {
            RegisterCommand("LIST-FILES", CmdListFiles, true, "LIST-FILES [<pattern>] - list files");
            RegisterCommand("CREATE-FILE", CmdCreateFile, true, "CREATE-FILE <name> - create an empty file (default type :DATA)");
            RegisterCommand("TYPE", CmdType, true, "TYPE <name>:<type> - copy a file's contents to the terminal");
            RegisterCommand("DELETE-FILE", CmdDeleteFile, true, "DELETE-FILE <name>:<type> - delete a file");
            RegisterCommand("RENAME-FILE", CmdRenameFile, true, "RENAME-FILE <old>,<new> - rename a file");
            RegisterCommand("COPY-FILE", CmdCopyFile, true, "COPY-FILE <destination>,<source> - copy a file");
            RegisterCommand("LIST-USERS", CmdListUsers, false, "LIST-USERS - list users (directories under the SINTRAN root)");
            RegisterCommand("CREATE-USER", CmdCreateUser, false, "CREATE-USER <name> - create a user directory");
        }

        /// <summary>
        /// Turn a SINTRAN file reference into a host base name: upper-cased, with NAME:TYPE
        /// becoming NAME.TYPE and a per-command default type applied when none was given.
        /// </summary>
        /// <param name="name">The reference as typed.</param>
        /// <param name="defaultType">Default type to apply, or null for none.</param>
        /// <returns>The host base name.</returns>
        private static string ShellBaseName(string name, string defaultType)
        {
            string up = name.ToUpperInvariant().Replace(':', '.');
            if (up.IndexOf('.') < 0 && !string.IsNullOrEmpty(defaultType))
            {
                up = up + "." + defaultType.ToUpperInvariant();
            }
            return up;
        }

        /// <summary>Host path for a file in the CURRENT user's directory.</summary>
        /// <param name="name">The reference as typed.</param>
        /// <param name="defaultType">Default type to apply, or null for none.</param>
        /// <returns>The full host path.</returns>
        private string ShellUserPath(string name, string defaultType)
        {
            string user = string.IsNullOrEmpty(CurrentUser) ? "SYSTEM" : CurrentUser;
            return Path.Combine(SintranRoot, user, ShellBaseName(name, defaultType));
        }

        /// <summary>
        /// Resolve a file for READING: the current user's directory first, then SYSTEM.
        /// </summary>
        /// <param name="name">The reference as typed.</param>
        /// <param name="path">Receives the resolved path, or the current-user candidate.</param>
        /// <returns>True when the file exists.</returns>
        /// <remarks>
        /// The own-user-then-SYSTEM order is how SINTRAN resolves names, so shared files under
        /// SYSTEM are reachable without qualifying them.
        /// </remarks>
        /// <remarks>
        /// Protected because MODE resolves its script file the same own-user-then-SYSTEM way; a
        /// second copy of that rule is how a script found by one command goes missing in another.
        /// </remarks>
        protected bool ShellResolveFile(string name, out string path)
        {
            path = ShellUserPath(name, null);
            if (File.Exists(path)) return true;

            string systemPath = Path.Combine(SintranRoot, "SYSTEM", ShellBaseName(name, null));
            if (File.Exists(systemPath))
            {
                path = systemPath;
                return true;
            }

            return false;
        }

        /// <summary>List one directory, filtered by an optional SINTRAN file spec.</summary>
        /// <param name="label">Directory label shown in the listing.</param>
        /// <param name="directory">Host directory to list.</param>
        /// <param name="pattern">SINTRAN NAME:TYPE spec, or null for everything.</param>
        private void ListDirectory(string label, string directory, string pattern)
        {
            if (!Directory.Exists(directory)) return;

            WriteLine($"  ({label})");

            string[] entries = Directory.GetFiles(directory);
            int n = 0;
            for (int i = 0; i < entries.Length; i++)
            {
                string baseName = Path.GetFileName(entries[i]);
                if (baseName.Length == 0 || baseName[0] == '.') continue;

                // Filter the SINTRAN way: COMPS-match the host name against the NAME:TYPE spec,
                // so ":DOM" lists only type-DOM files and "LINK*" only matching names.
                if (!SintranNameMatch.Matches(pattern, baseName)) continue;

                n++;
                WriteLine($"    {n,3}  {HostToSintranName(baseName)}");
            }

            if (n == 0) WriteLine("    (no files)");
        }

        /// <summary>Render a host file name as SINTRAN would show it: NAME.TYPE becomes NAME:TYPE.</summary>
        /// <param name="hostBaseName">Host file name.</param>
        /// <returns>The SINTRAN-style name.</returns>
        private static string HostToSintranName(string hostBaseName)
        {
            int dot = hostBaseName.LastIndexOf('.');
            if (dot < 0) return hostBaseName;
            return hostBaseName.Substring(0, dot) + ":" + hostBaseName.Substring(dot + 1);
        }

        private void CmdListFiles(string[] args)
        {
            // The optional SINTRAN file-spec filters the listing (NAME:TYPE, empty parts = "any"):
            // LIST-FILES :DOM lists only type-DOM files, LIST-FILES LINK* only names starting LINK.
            string pattern = args.Length >= 2 ? args[1] : null;
            string user = string.IsNullOrEmpty(CurrentUser) ? "SYSTEM" : CurrentUser;

            ListDirectory(user, Path.Combine(SintranRoot, user), pattern);

            // SYSTEM is listed too, since that is the second place a name resolves - unless it IS
            // the current user, which would list it twice.
            if (!string.Equals(user, "SYSTEM", StringComparison.OrdinalIgnoreCase))
            {
                ListDirectory("SYSTEM", Path.Combine(SintranRoot, "SYSTEM"), pattern);
            }
        }

        private void CmdCreateFile(string[] args)
        {
            if (args.Length < 2) { WriteLine(MsgFileNameMissing); return; }

            string path = ShellUserPath(args[1], "DATA");   // SINTRAN's default type for CREATE-FILE
            if (File.Exists(path)) { WriteLine(MsgFileAlreadyExists); return; }

            try
            {
                string dir = Path.GetDirectoryName(path);
                if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                using (File.Create(path)) { }
            }
            catch (IOException) { WriteLine(MsgCannotCreateFile); return; }
            catch (UnauthorizedAccessException) { WriteLine(MsgCannotCreateFile); return; }

            WriteLine($"Created {path}");
        }

        private void CmdDeleteFile(string[] args)
        {
            if (args.Length < 2) { WriteLine(MsgFileNameMissing); return; }

            string path = ShellUserPath(args[1], null);
            if (!File.Exists(path)) { WriteLine(MsgNoSuchFileName); return; }

            try
            {
                File.Delete(path);
            }
            catch (IOException) { WriteLine(MsgNoSuchFileName); return; }
            catch (UnauthorizedAccessException) { WriteLine(MsgNoSuchFileName); return; }

            WriteLine($"Deleted {args[1]}");
        }

        /// <summary>
        /// TYPE - copy a file's contents to the terminal (SINTRAN COPY-TERMINAL, shortened).
        /// </summary>
        /// <param name="args">Command line; args[1] is the file.</param>
        /// <remarks>
        /// SINTRAN text files terminate lines with CR (0x0D), so CR and CRLF are both translated to
        /// LF for the host terminal, and NUL padding is dropped.
        /// </remarks>
        private void CmdType(string[] args)
        {
            if (args.Length < 2) { WriteLine(MsgFileNameMissing); return; }

            if (!ShellResolveFile(args[1], out string path)) { WriteLine(MsgNoSuchFileName); return; }

            byte[] data;
            try
            {
                data = File.ReadAllBytes(path);
            }
            catch (IOException) { WriteLine(MsgNoSuchFileName); return; }
            catch (UnauthorizedAccessException) { WriteLine(MsgNoSuchFileName); return; }

            var sb = new StringBuilder(data.Length);
            for (int i = 0; i < data.Length; i++)
            {
                byte c = data[i];
                if (c == (byte)'\r')
                {
                    sb.Append('\n');
                    if (i + 1 < data.Length && data[i + 1] == (byte)'\n') i++;   // collapse CRLF
                }
                else if (c == 0)
                {
                    continue;                                                    // skip NUL padding
                }
                else
                {
                    sb.Append((char)c);
                }
            }

            WriteLine(sb.ToString());
        }

        private void CmdRenameFile(string[] args)
        {
            if (args.Length < 3) { WriteLine("USAGE: RENAME-FILE <old>,<new>"); return; }

            string oldPath = ShellUserPath(args[1], null);
            string newPath = ShellUserPath(args[2], null);

            if (!File.Exists(oldPath)) { WriteLine(MsgNoSuchFileName); return; }

            try
            {
                File.Move(oldPath, newPath);
            }
            catch (IOException) { WriteLine(MsgNoSuchFileName); return; }
            catch (UnauthorizedAccessException) { WriteLine(MsgNoSuchFileName); return; }

            WriteLine($"Renamed {args[1]} -> {args[2]}");
        }

        /// <summary>
        /// COPY-FILE - note the SINTRAN argument order: DESTINATION first, then SOURCE
        /// (Reference Manual line 2031).
        /// </summary>
        /// <param name="args">Command line; args[1] is the destination, args[2] the source.</param>
        private void CmdCopyFile(string[] args)
        {
            if (args.Length < 3) { WriteLine("USAGE: COPY-FILE <destination>,<source>"); return; }

            string destPath = ShellUserPath(args[1], null);
            string sourcePath = ShellUserPath(args[2], null);

            if (!File.Exists(sourcePath)) { WriteLine(MsgNoSuchFileName); return; }

            try
            {
                string dir = Path.GetDirectoryName(destPath);
                if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                File.Copy(sourcePath, destPath, true);
            }
            catch (IOException) { WriteLine(MsgCannotCreateFile); return; }
            catch (UnauthorizedAccessException) { WriteLine(MsgCannotCreateFile); return; }

            WriteLine($"Copied {args[2]} -> {args[1]}");
        }

        private void CmdListUsers(string[] args)
        {
            if (!Directory.Exists(SintranRoot)) { WriteLine("NO SUCH DIRECTORY"); return; }

            WriteLine($"Users (directories under {SintranRoot}):");

            string[] dirs = Directory.GetDirectories(SintranRoot);
            int n = 0;
            for (int i = 0; i < dirs.Length; i++)
            {
                string name = Path.GetFileName(dirs[i]);
                if (name.Length == 0 || name[0] == '.') continue;
                WriteLine("    " + name);
                n++;
            }

            if (n == 0) WriteLine("    (none)");
        }

        private void CmdCreateUser(string[] args)
        {
            if (args.Length < 2) { WriteLine("USER NAME MISSING"); return; }

            string user = args[1].ToUpperInvariant();
            string path = Path.Combine(SintranRoot, user);

            if (Directory.Exists(path)) { WriteLine("USER ALREADY EXISTS OR CANNOT CREATE"); return; }

            try
            {
                Directory.CreateDirectory(path);
            }
            catch (IOException) { WriteLine("USER ALREADY EXISTS OR CANNOT CREATE"); return; }
            catch (UnauthorizedAccessException) { WriteLine("USER ALREADY EXISTS OR CANNOT CREATE"); return; }

            WriteLine($"Created user {user}");
        }
    }
}
