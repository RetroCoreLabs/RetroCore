//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Text;

namespace RetroCore.Machines.ND500.Shell
{
    /// <summary>
    /// SINTRAN-flavoured interactive shell for the emulated ND-500.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Ported from nd500x src/frontend/nd500x/nd500x_shell.c. It is a HOST-side REPL, not guest
    /// code: it owns the machine, resolves a typed name to a domain, runs it, and pipes the
    /// console. The SINTRAN services the running program calls are provided separately by
    /// SintranEmulation's monitor-call layer.
    /// </para>
    /// <para>Faithful behaviour reproduced here, sourced from the ND manuals:</para>
    /// <list type="bullet">
    /// <item><description>the "@" command prompt (ND-60.128.5 line 158);</description></item>
    /// <item><description>command abbreviation to a unique prefix PER HYPHEN-WORD: LIST-FILES may
    /// be written L-FIL or LI-FI, and an abbreviation matching more than one command is
    /// AMBIGUOUS COMMAND (ND-60.132.03 lines 1044-1052);</description></item>
    /// <item><description>plain-text errors - NO SUCH FILE NAME, AMBIGUOUS COMMAND,
    /// NO SUCH COMMAND OR DOMAIN (ND-60.132.03 lines 1204-1258);</description></item>
    /// <item><description>a typed name that is not a command is treated as a domain to run.</description></item>
    /// </list>
    /// <para>
    /// LOGIN is explicitly NOT authentic: it stands in for the real ESC-driven "User Name" prompt
    /// with a hidden password, which is deferred. It is flagged as an emulator convenience in the
    /// nd500x spec and is flagged here for the same reason.
    /// </para>
    /// </remarks>
    public partial class Nd500Shell
    {
        /// <summary>Error text for an abbreviation that matches more than one command.</summary>
        public const string MsgAmbiguousCommand = "AMBIGUOUS COMMAND";

        /// <summary>Error text for a verb that is neither a command nor a loadable domain.</summary>
        public const string MsgNoSuchCommandOrDomain = "NO SUCH COMMAND OR DOMAIN";

        /// <summary>Text shown when a command that needs a session is used before LOGIN.</summary>
        public const string MsgNotLoggedIn = "NOT LOGGED IN - use LOGIN <user>";

        /// <summary>The SINTRAN command prompt.</summary>
        public const string Prompt = "@";

        private readonly INd500ShellTerminal _terminal;
        private readonly List<ShellCommand> _commands = new List<ShellCommand>();
        private bool _loggedIn;
        private bool _running = true;
        private string _currentUser = "SYSTEM";

        /// <summary>
        /// Handler for one shell command.
        /// </summary>
        /// <param name="args">
        /// The tokenised command line; args[0] is the verb as the user typed it.
        /// </param>
        public delegate void ShellCommandHandler(string[] args);

        /// <summary>
        /// Create a shell bound to a terminal.
        /// </summary>
        /// <param name="terminal">Where the shell reads command lines and writes text.</param>
        /// <param name="sintranRoot">
        /// Host directory holding the SINTRAN user directories - the root of
        /// "&lt;root&gt;/&lt;USER&gt;/&lt;NAME&gt;.&lt;TYPE&gt;". Defaults to the current directory.
        /// </param>
        public Nd500Shell(INd500ShellTerminal terminal, string sintranRoot = ".")
        {
            _terminal = terminal ?? throw new ArgumentNullException(nameof(terminal));
            SintranRoot = string.IsNullOrEmpty(sintranRoot) ? "." : sintranRoot;
            RegisterBuiltinCommands();
            RegisterFileCommands();
        }

        /// <summary>
        /// Host directory holding the SINTRAN user directories.
        /// </summary>
        /// <remarks>
        /// Every file the shell touches resolves as
        /// "&lt;SintranRoot&gt;/&lt;CurrentUser&gt;/&lt;NAME&gt;.&lt;TYPE&gt;", with a fallback to
        /// the SYSTEM directory for reads - the same own-user-then-SYSTEM order SINTRAN uses.
        /// </remarks>
        public string SintranRoot { get; set; }

        /// <summary>True while the REPL should keep reading commands.</summary>
        public bool IsRunning => _running;

        /// <summary>True once LOGIN has been used.</summary>
        public bool IsLoggedIn => _loggedIn;

        /// <summary>
        /// The logged-in user, upper-cased as SINTRAN does. "SYSTEM" before any LOGIN.
        /// </summary>
        public string CurrentUser => _currentUser;

        /// <summary>
        /// Run the read-eval-print loop until EXIT, or until the terminal reports end of input.
        /// </summary>
        public void Run()
        {
            while (_running)
            {
                _terminal.Write(Prompt);

                string line = _terminal.ReadLine();
                if (line == null)
                {
                    // End of input - a closed telnet session or an exhausted script. Ends the
                    // session exactly like EXIT, rather than spinning on an empty read.
                    _running = false;
                    break;
                }

                Dispatch(line);
            }
        }

        /// <summary>
        /// Execute one command line, exactly as the REPL would.
        /// </summary>
        /// <param name="line">The raw command line as typed.</param>
        /// <remarks>
        /// Public so a MODE script - and the tests - can drive the shell one line at a time without
        /// owning the read loop.
        /// </remarks>
        public void Dispatch(string line)
        {
            if (line == null) return;

            string[] args = Tokenise(line);
            if (args.Length == 0) return;

            string verb = args[0].ToUpperInvariant();

            // Match against the command table under the abbreviation rule, counting every hit: two
            // or more is AMBIGUOUS, and the shell never guesses which was meant.
            int match = -1;
            int matches = 0;
            for (int i = 0; i < _commands.Count; i++)
            {
                if (CommandMatches(verb, _commands[i].Name))
                {
                    match = i;
                    matches++;
                }
            }

            if (matches > 1)
            {
                _terminal.WriteLine(MsgAmbiguousCommand);
                return;
            }

            if (matches == 1)
            {
                if (_commands[match].NeedsLogin && !_loggedIn)
                {
                    _terminal.WriteLine(MsgNotLoggedIn);
                    return;
                }
                _commands[match].Handler(args);
                return;
            }

            // No command matched: the verb is a domain name to run (SINTRAN's RECOVER default).
            if (!_loggedIn)
            {
                _terminal.WriteLine(MsgNotLoggedIn);
                return;
            }

            RunDomain(args[0], TailAfterFirstToken(line));
        }

        /// <summary>
        /// Split a command line into tokens on spaces, tabs and commas.
        /// </summary>
        /// <param name="line">Line to split.</param>
        /// <returns>The tokens; empty when the line holds none.</returns>
        /// <remarks>
        /// SINTRAN treats the comma as a separator just like whitespace, which is why
        /// "SET-TERMINAL-TYPE TERM,6" and "SET-TERMINAL-TYPE TERM 6" are the same command.
        /// </remarks>
        public static string[] Tokenise(string line)
        {
            var tokens = new List<string>();
            if (string.IsNullOrEmpty(line)) return tokens.ToArray();

            int p = 0;
            while (p < line.Length)
            {
                while (p < line.Length && IsSeparator(line[p])) p++;
                if (p >= line.Length) break;

                int start = p;
                while (p < line.Length && !IsSeparator(line[p])) p++;
                tokens.Add(line.Substring(start, p - start));
            }

            return tokens.ToArray();
        }

        /// <summary>
        /// True if <paramref name="abbrev"/> matches <paramref name="name"/> under the SINTRAN
        /// hyphen-word prefix rule.
        /// </summary>
        /// <param name="abbrev">The abbreviation the user typed, upper-cased.</param>
        /// <param name="name">The full command name.</param>
        /// <returns>True when the abbreviation identifies this command.</returns>
        /// <remarks>
        /// Both sides are walked as sequences of '-'-separated words. EVERY abbreviation word must
        /// be a non-empty prefix of the corresponding name word, and the abbreviation may have
        /// FEWER words than the name but never more. So for LIST-FILES: "L-FIL" and "LI-FI" match,
        /// "LIST" matches (fewer words is allowed), and "LIST-FILES-X" does not. Whether a given
        /// abbreviation is usable also depends on the rest of the table - matching two commands is
        /// AMBIGUOUS COMMAND, which the caller decides by counting.
        /// </remarks>
        public static bool CommandMatches(string abbrev, string name)
        {
            if (string.IsNullOrEmpty(abbrev) || string.IsNullOrEmpty(name)) return false;

            int a = 0;
            int c = 0;

            for (; ; )
            {
                // An empty abbreviation word (a leading or doubled '-') never matches.
                if (a >= abbrev.Length) return false;

                while (a < abbrev.Length && abbrev[a] != '-'
                    && c < name.Length && name[c] != '-')
                {
                    if (char.ToUpperInvariant(abbrev[a]) != char.ToUpperInvariant(name[c])) return false;
                    a++;
                    c++;
                }

                // Abbreviation word longer than the name word it is meant to abbreviate.
                if (a < abbrev.Length && abbrev[a] != '-') return false;

                // Advance past the rest of the name's current word.
                while (c < name.Length && name[c] != '-') c++;

                // Abbreviation exhausted: it was a prefix of the words matched so far.
                if (a >= abbrev.Length) return true;

                // Otherwise both sides must have a further '-' word.
                if (abbrev[a] == '-' && c < name.Length && name[c] == '-')
                {
                    a++;
                    c++;
                    continue;
                }

                return false;
            }
        }

        /// <summary>
        /// Add a command to the table.
        /// </summary>
        /// <param name="name">Full command name, upper-case, hyphen-separated.</param>
        /// <param name="handler">Implementation.</param>
        /// <param name="needsLogin">True if the command requires a logged-in session.</param>
        /// <param name="help">One-line help text shown by HELP.</param>
        protected void RegisterCommand(string name, ShellCommandHandler handler, bool needsLogin, string help)
        {
            _commands.Add(new ShellCommand(name, handler, needsLogin, help));
        }

        /// <summary>
        /// Run a domain by name - SINTRAN's RECOVER default for a verb that is not a command.
        /// </summary>
        /// <param name="name">Domain name as typed.</param>
        /// <param name="arguments">The rest of the command line, passed to the program.</param>
        /// <remarks>
        /// Phase 1 has no domain runner yet, so this reports NO SUCH COMMAND OR DOMAIN - which is
        /// also the correct answer for a name that does not resolve. Overridden once the machine is
        /// wired in.
        /// </remarks>
        protected virtual void RunDomain(string name, string arguments)
        {
            _terminal.WriteLine(MsgNoSuchCommandOrDomain);
        }

        /// <summary>Write one line to the shell's terminal.</summary>
        /// <param name="text">Text to write.</param>
        protected void WriteLine(string text)
        {
            _terminal.WriteLine(text);
        }

        /// <summary>
        /// The remainder of a command line after its first token, with separators trimmed.
        /// </summary>
        /// <param name="line">The raw command line.</param>
        /// <returns>The argument tail, SINTRAN-style spacing preserved; empty when there is none.</returns>
        private static string TailAfterFirstToken(string line)
        {
            int p = 0;
            while (p < line.Length && !IsSeparator(line[p])) p++;   // skip the name
            while (p < line.Length && IsSeparator(line[p])) p++;    // skip the separators
            return p >= line.Length ? string.Empty : line.Substring(p);
        }

        /// <summary>True for the characters SINTRAN treats as token separators.</summary>
        private static bool IsSeparator(char ch)
        {
            return ch == ' ' || ch == '\t' || ch == ',';
        }

        private void RegisterBuiltinCommands()
        {
            RegisterCommand("HELP", CmdHelp, false, "HELP [<command>] - list commands");
            RegisterCommand("LOGIN", CmdLogin, false, "LOGIN <user> - log in (emulator convenience)");
            RegisterCommand("LOGOUT", CmdLogout, true, "LOGOUT - end the session");
            RegisterCommand("EXIT", CmdExit, false, "EXIT - leave the emulator");
        }

        private void CmdHelp(string[] args)
        {
            if (args.Length >= 2)
            {
                // HELP <command>: list matching entries, abbreviation allowed.
                string up = args[1].ToUpperInvariant();
                bool found = false;
                for (int i = 0; i < _commands.Count; i++)
                {
                    if (CommandMatches(up, _commands[i].Name))
                    {
                        _terminal.WriteLine("  " + _commands[i].Help);
                        found = true;
                    }
                }
                if (!found) _terminal.WriteLine(MsgNoSuchCommandOrDomain);
                return;
            }

            _terminal.WriteLine("SINTRAN-flavoured shell (RetroCore ND-500). Commands:");
            for (int i = 0; i < _commands.Count; i++)
            {
                _terminal.WriteLine("  " + _commands[i].Help);
            }
            _terminal.WriteLine("Type a domain name to run it. Commands may be abbreviated.");
        }

        /// <summary>
        /// Called when a login or a logout changed <see cref="CurrentUser"/>. This shell runs no
        /// programs, so there is nobody to tell.
        /// </summary>
        protected virtual void OnUserChanged() { }

        private void CmdLogin(string[] args)
        {
            string user = args.Length >= 2 ? args[1] : "SYSTEM";
            _currentUser = user.ToUpperInvariant();   // SINTRAN upper-cases user names
            _loggedIn = true;

            // Keep the monitor-call layer's notion of the current user in step: it is what
            // resolves (USER)NAME for every file call the running program makes.
            OnUserChanged();

            // The terminal-type table is looked up in the CURRENT user's directory first, so a
            // login can legitimately change which VTM applies. Drop the cache.
            VtmInvalidate();

            _terminal.WriteLine($"User {_currentUser} logged in.");
        }

        private void CmdLogout(string[] args)
        {
            _loggedIn = false;
            _currentUser = "SYSTEM";
            OnUserChanged();
            VtmInvalidate();   // see CmdLogin - the searched directory changes with the user
            _terminal.WriteLine("-- EXIT --");
        }

        private void CmdExit(string[] args)
        {
            _running = false;
        }

        /// <summary>One entry in the shell's command table.</summary>
        private sealed class ShellCommand
        {
            /// <summary>Full command name, upper-case and hyphen-separated.</summary>
            public string Name { get; }

            /// <summary>Implementation invoked with the tokenised line.</summary>
            public ShellCommandHandler Handler { get; }

            /// <summary>True if the command requires a logged-in session.</summary>
            public bool NeedsLogin { get; }

            /// <summary>One-line help text.</summary>
            public string Help { get; }

            public ShellCommand(string name, ShellCommandHandler handler, bool needsLogin, string help)
            {
                Name = name;
                Handler = handler;
                NeedsLogin = needsLogin;
                Help = help;
            }
        }
    }
}
