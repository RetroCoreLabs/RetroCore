//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs - https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;
using RetroCore.CPU.ND500.Sintran.FileSystem;

namespace RetroCore.Machines.ND500.Shell
{
    /// <summary>
    /// MODE - run a script of shell commands from a mode file (SINTRAN @MODE).
    /// </summary>
    /// <remarks>
    /// <para>
    /// A MODE file is a script of shell command lines, optionally INTERLEAVED with input consumed
    /// by programs the script starts (e.g. NC-A06 followed by its own CHECK / GENERATE-CODE / EXIT
    /// lines) - exactly like piping the lines to stdin.
    /// </para>
    /// <para>
    /// The whole file is fed through ONE console so that the mode line-reader AND any program
    /// started mid-script draw from the SAME stream. That is what makes real SINTRAN @MODE work
    /// (ND-60.128.5 p200, ND-60.050.06 section 3.3.8); giving the script and the program separate
    /// streams would strand the program's input in the script reader.
    /// </para>
    /// <para>
    /// Faithful to real SINTRAN @MODE: NO parameters (one literal file per task, e.g.
    /// COMPILE-HELLO:MODE), @CC comment lines, a leading @ herald is tolerated, EOF ends the mode,
    /// nesting to depth 10. Default file type :MODE, then :SYMB (the real SINTRAN default).
    /// </para>
    /// <para>Ported from nd500x src/frontend/nd500x/nd500x_shell.c (cmd_mode + g_mode_console).</para>
    /// </remarks>
    public partial class Nd500MachineShell
    {
        /// <summary>Reported when MODE is given no file name.</summary>
        public new const string MsgFileNameMissing = "FILE NAME MISSING";

        /// <summary>Reported when the named script does not exist.</summary>
        public new const string MsgNoSuchFileName = "NO SUCH FILE NAME";

        /// <summary>Reported when the script exists but cannot be read.</summary>
        public const string MsgCannotReadFile = "CANNOT READ FILE";

        /// <summary>Reported when MODE files nest deeper than SINTRAN allows.</summary>
        public const string MsgModeNestingTooDeep = "MODE NESTING TOO DEEP (max 10)";

        /// <summary>SINTRAN's limit on nested mode files.</summary>
        private const int ModeMaxDepth = 10;

        /// <summary>Largest script we will read.</summary>
        private const long ModeMaxFileSize = 4L * 1024 * 1024;

        /// <summary>Current nesting depth.</summary>
        private int _modeDepth;

        /// <summary>True while a MODE script is running.</summary>
        /// <remarks>
        /// Exposed so a caller can tell a scripted run from an interactive one - and so a future
        /// change that reinstalls the console around a domain run knows to leave the mode stream
        /// alone (the C guards on g_mode_active for exactly that).
        /// </remarks>
        public bool ModeActive => _modeDepth > 0;

        /// <summary>Run a script of shell commands from a mode file.</summary>
        /// <param name="args">Tokenised command line; args[1] is the script name.</param>
        private void CmdMode(string[] args)
        {
            if (args.Length < 2) { WriteLine(MsgFileNameMissing); return; }
            if (_modeDepth >= ModeMaxDepth) { WriteLine(MsgModeNestingTooDeep); return; }

            if (!ResolveModeFile(args[1], out string path))
            {
                WriteLine(MsgNoSuchFileName);
                return;
            }

            string text;
            try
            {
                FileInfo info = new FileInfo(path);
                if (info.Length > ModeMaxFileSize) { WriteLine(MsgCannotReadFile); return; }
                text = File.ReadAllText(path);
            }
            catch (IOException)
            {
                WriteLine(MsgCannotReadFile);
                return;
            }
            catch (UnauthorizedAccessException)
            {
                WriteLine(MsgCannotReadFile);
                return;
            }

            if (_cpu.SintranEmulation == null)
            {
                WriteLine(MsgCannotReadFile);
                return;
            }

            // Save the outer input state so mode files can nest, and install this script VERBATIM -
            // real SINTRAN mode files take no parameters.
            //
            // There may be NO console yet (a shell driven straight from a test or a script runner
            // never installed one). That is fine - the script supplies its own input and its output
            // pass-through simply has nowhere to go - but ConsoleIO throws rather than returning
            // null, so ask first.
            IConsoleIO previousConsole = _cpu.SintranEmulation.HasConsoleIO
                ? _cpu.SintranEmulation.ConsoleIO
                : null;
            Nd500ModeConsole modeConsole = new Nd500ModeConsole(text, previousConsole);

            _cpu.SintranEmulation.ConsoleIO = modeConsole;
            _modeDepth++;

            try
            {
                // Read shell command lines from the script and dispatch them. A line that starts a
                // program lets THAT program consume the following lines from the same stream.
                while (IsRunning)
                {
                    string line = modeConsole.ReadLine();
                    if (line == null) break;                       // end of script

                    string s = line.TrimStart(' ', '\t');
                    if (s.Length == 0) continue;                   // blank line
                    if (s[0] == '@') s = s.Substring(1);           // tolerate the @ herald
                    if (s.Length == 0) continue;

                    // Comments: @CC <text> (SINTRAN), or a leading % / ; (convenience).
                    if (s[0] == '%' || s[0] == ';') continue;
                    if (s.Length >= 2 && (s[0] == 'C' || s[0] == 'c') && (s[1] == 'C' || s[1] == 'c') &&
                        (s.Length == 2 || s[2] == ' ' || s[2] == '\t')) continue;

                    WriteLine("@" + s);                            // echo like SINTRAN does
                    Dispatch(s);
                }
            }
            finally
            {
                // Restore the outer input state no matter how the script ended.
                _modeDepth--;
                _cpu.SintranEmulation.ConsoleIO = previousConsole;
            }
        }

        /// <summary>
        /// Resolve a mode script: an explicit :type wins, else try :MODE then :SYMB.
        /// </summary>
        /// <param name="name">Script name as typed.</param>
        /// <param name="path">Receives the resolved host path.</param>
        /// <returns>True when the script was found.</returns>
        private bool ResolveModeFile(string name, out string path)
        {
            if (name.IndexOf(':') >= 0)
            {
                return ShellResolveFile(name, out path);
            }

            if (ShellResolveFile(name + ":MODE", out path)) return true;
            return ShellResolveFile(name + ":SYMB", out path);
        }
    }
}
