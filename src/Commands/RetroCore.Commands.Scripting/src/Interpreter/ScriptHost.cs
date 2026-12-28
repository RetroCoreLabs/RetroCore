//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.IO;
using RetroCore.Commands.Abstractions;

namespace RetroCore.Commands.Scripting.Interpreter
{
    /// <summary>
    /// Interpreter that executes scripts written in the RetroCore DSL.
    /// Non-directive lines are routed to <see cref="ICommandDispatcher"/>;
    /// menus use <see cref="ICommandPrompter"/>. Same script runs in any UI.
    /// </summary>
    public sealed class ScriptHost
    {
        /// <summary>Maximum GOSUB stack depth — prevents runaway recursion.</summary>
        public const int MaxGosubDepth = 16;

        /// <summary>Maximum INCLUDE nesting depth.</summary>
        public const int MaxIncludeDepth = 10;

        private readonly ICommandDispatcher _dispatcher;
        private readonly ICommandPrompter _prompter;
        private readonly Dictionary<string, string> _variables;
        private readonly Dictionary<string, Menu> _menus;
        private readonly Stack<ScriptFrame> _gosubStack;
        // Scripts running now (a script.run inside a script counts again) and whether they must stop.
        private int _running;
        private volatile bool _stopRequested;

        /// <summary>Construct a script host.</summary>
        /// <param name="dispatcher">Command dispatcher used for plain command lines.</param>
        /// <param name="prompter">Prompter used for menu rendering and interactive prompts.</param>
        public ScriptHost(ICommandDispatcher dispatcher, ICommandPrompter prompter)
        {
            _dispatcher = dispatcher ?? throw new ArgumentNullException(nameof(dispatcher));
            _prompter = prompter ?? throw new ArgumentNullException(nameof(prompter));
            _variables = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            _menus = new Dictionary<string, Menu>(StringComparer.OrdinalIgnoreCase);
            _gosubStack = new Stack<ScriptFrame>();
        }

        /// <summary>
        /// Stops every script running now before its next line: 'exit' inside a script ends the
        /// script there (Ronny, 2026-12-11), instead of running the lines after it first.
        /// </summary>
        /// <remarks>
        /// Asked when no script runs, it does nothing, so a later script runs normally. The scripts
        /// end as if they reached EOF.
        /// </remarks>
        public void StopRunningScripts()
        {
            if (System.Threading.Volatile.Read(ref _running) > 0) _stopRequested = true;
        }

        /// <summary>Script variables dictionary (case-insensitive). Pre-seed entries before executing.</summary>
        public IDictionary<string, string> Variables => _variables;

        /// <summary>Registered menus keyed by the label name they were attached to (case-insensitive).</summary>
        public IReadOnlyDictionary<string, Menu> Menus => _menus;

        /// <summary>
        /// Execute a script file from disk. Reads the file, runs INCLUDE /
        /// VAR / MENU preprocessing, then runs the interpreter loop.
        /// </summary>
        /// <param name="path">Path to the script file.</param>
        /// <param name="ctx">Command context to pass to handlers and prompter.</param>
        /// <returns><see langword="true"/> when the script ran to completion or hit <c>EOF</c> cleanly.</returns>
        public bool ExecuteFile(string path, ICommandContext ctx)
        {
            if (path == null) throw new ArgumentNullException(nameof(path));
            if (ctx == null) throw new ArgumentNullException(nameof(ctx));
            if (!File.Exists(path))
            {
                ctx.Output.WriteError("Script file not found: " + path);
                return false;
            }

            string absolute = Path.GetFullPath(path);
            string baseDir = Path.GetDirectoryName(absolute) ?? Directory.GetCurrentDirectory();

            HashSet<string> includedFiles = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            List<string> expanded = new List<string>();
            if (!PreprocessIncludes(absolute, baseDir, includedFiles, expanded, ctx, depth: 0))
            {
                return false;
            }

            ScriptLine[] lines = LexAll(expanded);
            PreprocessVariables(lines);
            PreprocessMenus(lines);
            return Run(lines, baseDir, ctx);
        }

        /// <summary>
        /// Execute script text supplied inline (no file I/O, no INCLUDE
        /// resolution). Useful for tests and for embedding scripts in config.
        /// </summary>
        /// <param name="source">Script source text.</param>
        /// <param name="ctx">Command context.</param>
        public bool ExecuteText(string source, ICommandContext ctx)
        {
            if (source == null) throw new ArgumentNullException(nameof(source));
            if (ctx == null) throw new ArgumentNullException(nameof(ctx));

            string[] rawLines = source.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');
            List<string> linesList = new List<string>(rawLines.Length);
            for (int i = 0; i < rawLines.Length; i++) linesList.Add(rawLines[i]);

            ScriptLine[] lines = LexAll(linesList);
            PreprocessVariables(lines);
            PreprocessMenus(lines);
            return Run(lines, Directory.GetCurrentDirectory(), ctx);
        }

        private bool Run(ScriptLine[] lines, string baseDir, ICommandContext ctx)
        {
            System.Threading.Interlocked.Increment(ref _running);
            try
            {
                return RunLines(lines, baseDir, ctx);
            }
            finally
            {
                if (System.Threading.Interlocked.Decrement(ref _running) == 0) _stopRequested = false;
            }
        }

        private bool RunLines(ScriptLine[] lines, string baseDir, ICommandContext ctx)
        {
            int i = 0;
            while (i < lines.Length)
            {
                if (_stopRequested) return true;
                ScriptLine line = lines[i];
                switch (line.Directive)
                {
                    case ScriptDirective.None:
                    case ScriptDirective.Label:
                    case ScriptDirective.MenuStart:
                    case ScriptDirective.MenuChoice:
                    case ScriptDirective.MenuVar:
                    case ScriptDirective.MenuEnd:
                        i++; continue;

                    case ScriptDirective.Eof:
                        return true;

                    case ScriptDirective.Echo:
                        ctx.Output.WriteLine(VariableExpander.Expand(line.Argument, _variables));
                        i++; continue;

                    case ScriptDirective.Var:
                        ApplyVar(line.Argument);
                        i++; continue;

                    case ScriptDirective.Unset:
                        _variables.Remove(line.Argument.Trim());
                        i++; continue;

                    case ScriptDirective.Goto:
                    {
                        // GOTO to a menu's label shows that menu, as in the old RetroCore; leaving
                        // it with Esc ends the script there (old: the script ended).
                        string gotoLabel = line.Argument;
                        if (_menus.ContainsKey(gotoLabel.Trim()))
                        {
                            string? chosenLabel = RunMenus(gotoLabel, ctx);
                            if (chosenLabel == null) return true;
                            gotoLabel = chosenLabel;
                        }

                        int target = FindLabel(lines, gotoLabel);
                        if (target < 0)
                        {
                            ctx.Output.WriteError("GOTO: label not found: " + gotoLabel + " (line " + line.LineNumber + ")");
                            return false;
                        }
                        i = target;
                        continue;
                    }

                    case ScriptDirective.Gosub:
                    {
                        if (_gosubStack.Count >= MaxGosubDepth)
                        {
                            ctx.Output.WriteError("GOSUB: stack overflow (line " + line.LineNumber + ")");
                            return false;
                        }
                        int target = FindLabel(lines, line.Argument);
                        if (target < 0)
                        {
                            ctx.Output.WriteError("GOSUB: label not found: " + line.Argument + " (line " + line.LineNumber + ")");
                            return false;
                        }
                        _gosubStack.Push(new ScriptFrame(lines, i + 1, baseDir));
                        i = target;
                        continue;
                    }

                    case ScriptDirective.Return:
                    {
                        if (_gosubStack.Count == 0)
                        {
                            ctx.Output.WriteError("RETURN: GOSUB stack empty (line " + line.LineNumber + ")");
                            return false;
                        }
                        ScriptFrame frame = _gosubStack.Pop();
                        lines = frame.Lines;
                        baseDir = frame.BaseDirectory;
                        i = frame.ReturnLineIndex;
                        continue;
                    }

                    case ScriptDirective.If:
                    {
                        bool evaluated;
                        string? ifError;
                        IfTail tail = EvaluateIf(line.Argument, out evaluated, out ifError);
                        if (ifError != null)
                        {
                            ctx.Output.WriteError("IF: " + ifError + " (line " + line.LineNumber + ")");
                            return false;
                        }
                        if (!evaluated)
                        {
                            i++; continue;   // condition false — skip the action
                        }
                        switch (tail.Action)
                        {
                            case IfAction.Skip:
                                i += 2;      // skip the next line
                                if (i > lines.Length) i = lines.Length;
                                continue;
                            case IfAction.Goto:
                            {
                                int target = FindLabel(lines, tail.Argument);
                                if (target < 0)
                                {
                                    ctx.Output.WriteError("IF GOTO: label not found: " + tail.Argument);
                                    return false;
                                }
                                i = target;
                                continue;
                            }
                            case IfAction.Gosub:
                            {
                                if (_gosubStack.Count >= MaxGosubDepth)
                                {
                                    ctx.Output.WriteError("IF GOSUB: stack overflow");
                                    return false;
                                }
                                int target = FindLabel(lines, tail.Argument);
                                if (target < 0)
                                {
                                    ctx.Output.WriteError("IF GOSUB: label not found: " + tail.Argument);
                                    return false;
                                }
                                _gosubStack.Push(new ScriptFrame(lines, i + 1, baseDir));
                                i = target;
                                continue;
                            }
                        }
                        i++; continue;
                    }

                    case ScriptDirective.ShowMenu:
                    {
                        string? targetLabel = RunMenus(line.Argument, ctx);
                        if (targetLabel == null)
                        {
                            // Esc on the first menu (or no input any more) ends the script, as in the
                            // old RetroCore (Ronny, 2026-12-11).
                            return true;
                        }
                        int target = FindLabel(lines, targetLabel);
                        if (target < 0)
                        {
                            ctx.Output.WriteError("SHOWMENU: label not found: " + targetLabel);
                            return false;
                        }
                        i = target;
                        continue;
                    }

                    case ScriptDirective.Include:
                        // INCLUDEs were resolved during preprocessing; the lexer should have
                        // dropped them. If we see one here, treat as comment.
                        i++; continue;

                    case ScriptDirective.Command:
                    {
                        string expanded = VariableExpander.Expand(line.Raw, _variables);
                        ICommandResult result = _dispatcher.InvokeText(expanded, ctx);
                        if (!result.Success)
                        {
                            // Report, but continue — historical scripts rely on non-fatal errors
                            // so later directives can react (for example via IF on an exit flag).
                            // A command that cannot run now (an ND-100 command with no ND-100) is
                            // reported too: a set-up file must not lose lines without a word.
                            if (!string.IsNullOrEmpty(result.ErrorMessage))
                            {
                                ctx.Output.WriteError(result.ErrorMessage!);
                            }
                        }
                        i++; continue;
                    }
                }
                i++;
            }
            return true;
        }

        // Shows a menu, and the menus its choices lead to, as the old RetroCore did: a choice whose
        // label names a menu shows that menu; Esc (a null from the chooser) goes back to the menu
        // before. Returns the label to go on at, or null when the first menu was left.
        private string? RunMenus(string menuName, ICommandContext ctx)
        {
            Stack<string> before = new Stack<string>();
            string current = menuName.Trim();
            while (true)
            {
                string? label = ShowMenu(current, ctx);
                if (label == null)
                {
                    if (before.Count == 0) return null;
                    current = before.Pop();
                    continue;
                }

                if (_menus.ContainsKey(label.Trim()))
                {
                    before.Push(current);
                    current = label.Trim();
                    continue;
                }

                return label;
            }
        }

        private string? ShowMenu(string menuName, ICommandContext ctx)
        {
            if (string.IsNullOrWhiteSpace(menuName))
            {
                ctx.Output.WriteError("SHOWMENU: no menu name supplied");
                return null;
            }

            if (!_menus.TryGetValue(menuName.Trim(), out Menu? menu))
            {
                ctx.Output.WriteError("SHOWMENU: menu not found: " + menuName);
                return null;
            }

            // Apply menu-scoped variables first so choices can reference them.
            for (int i = 0; i < menu.Choices.Count; i++) { /* touch to keep list accessor warm */ }
            foreach (KeyValuePair<string, string> kv in menu.Variables) _variables[kv.Key] = kv.Value;

            int defaultIndex = 0;
            for (int i = 0; i < menu.Choices.Count; i++)
            {
                if (string.Equals(menu.Choices[i].Key, menu.DefaultKey, StringComparison.OrdinalIgnoreCase))
                {
                    defaultIndex = i;
                    break;
                }
            }

            TimeSpan? timeout = menu.TimeoutSeconds > 0 ? (TimeSpan?)TimeSpan.FromSeconds(menu.TimeoutSeconds) : null;
            List<string> options = new List<string>(menu.Choices.Count);
            // Which lines step a value, so the chooser takes Space on them as the old menu did.
            bool[] cycling = new bool[menu.Choices.Count];
            for (int i = 0; i < cycling.Length; i++) cycling[i] = menu.Choices[i].IsCycling;
            while (true)
            {
                // A cycling choice shows its variable's current value after its caption.
                options.Clear();
                for (int i = 0; i < menu.Choices.Count; i++)
                {
                    MenuChoice c = menu.Choices[i];
                    options.Add(c.Key + ". " + (c.IsCycling ? c.Description + ": " + CycleLabel(c) : c.Description));
                }

                int? chosen = _prompter.ChooseWithValueLines(menu.Title, options, cycling, defaultIndex, timeout);
                if (chosen == null) return null;
                int idx = chosen.Value;
                if (idx < 0 || idx >= menu.Choices.Count) return null;
                MenuChoice taken = menu.Choices[idx];
                if (!taken.IsCycling) return taken.Label;

                // The old menu: the variable moves to its next value and the menu stays, the
                // highlight on that choice.
                _variables[taken.CycleVariable] = taken.CycleValues[(CycleIndex(taken) + 1) % taken.CycleValues.Length];
                defaultIndex = idx;
            }
        }

        // Where a cycling choice's variable stands now among its values (the first when it holds none of them).
        private int CycleIndex(MenuChoice choice)
        {
            _variables.TryGetValue(choice.CycleVariable, out string? now);
            for (int i = 0; i < choice.CycleValues.Length; i++)
            {
                if (string.Equals(choice.CycleValues[i], now, StringComparison.OrdinalIgnoreCase)) return i;
            }

            return 0;
        }

        private string CycleLabel(MenuChoice choice) => choice.CycleLabels[CycleIndex(choice)];

        private void ApplyVar(string arg)
        {
            int eq = arg.IndexOf('=');
            if (eq < 0)
            {
                _variables[arg.Trim()] = string.Empty;
                return;
            }
            string name = arg.Substring(0, eq).Trim();
            string value = arg.Substring(eq + 1).Trim();
            _variables[name] = VariableExpander.Expand(value, _variables);
        }

        private void PreprocessVariables(ScriptLine[] lines)
        {
            for (int i = 0; i < lines.Length; i++)
            {
                if (lines[i].Directive == ScriptDirective.Var) ApplyVar(lines[i].Argument);
            }
        }

        private void PreprocessMenus(ScriptLine[] lines)
        {
            Menu? current = null;
            string? currentLabel = null;
            string? lastLabel = null;

            for (int i = 0; i < lines.Length; i++)
            {
                ScriptLine line = lines[i];
                switch (line.Directive)
                {
                    case ScriptDirective.Label:
                        lastLabel = line.Argument;
                        break;

                    case ScriptDirective.MenuStart:
                    {
                        // Old form NAME;TITLE;DEFAULT;TIMEOUT names the menu; the short form
                        // TITLE;DEFAULT;TIMEOUT takes the name of the label above it.
                        string[] startParts = line.Argument.Split(';');
                        string name = startParts.Length >= 4 ? startParts[0].Trim() : lastLabel ?? "Menu_" + i;
                        current = new Menu(name);
                        currentLabel = name;
                        ParseMenuStart(current, startParts.Length >= 4 ? line.Argument.Substring(line.Argument.IndexOf(';') + 1) : line.Argument);
                        break;
                    }

                    case ScriptDirective.MenuChoice:
                    {
                        if (current != null) ParseMenuChoice(current, line.Argument);
                        break;
                    }

                    case ScriptDirective.MenuVar:
                    {
                        if (current != null) ParseMenuVar(current, line.Argument, _variables);
                        break;
                    }

                    case ScriptDirective.MenuEnd:
                    {
                        if (current != null && currentLabel != null)
                        {
                            _menus[currentLabel] = current;
                        }
                        current = null;
                        currentLabel = null;
                        break;
                    }
                }
            }
        }

        private static void ParseMenuStart(Menu menu, string args)
        {
            // Format: "title;defaultKey;timeoutSeconds"
            string[] parts = args.Split(';');
            if (parts.Length > 0) menu.Title = parts[0].Trim();
            if (parts.Length > 1) menu.DefaultKey = parts[1].Trim();
            if (parts.Length > 2)
            {
                if (int.TryParse(parts[2].Trim(), out int timeout)) menu.TimeoutSeconds = timeout;
            }
        }

        private static void ParseMenuChoice(Menu menu, string args)
        {
            // Format: "key;label;description"
            string[] parts = args.Split(';');
            string key = parts.Length > 0 ? parts[0].Trim() : string.Empty;
            string label = parts.Length > 1 ? parts[1].Trim() : string.Empty;
            string desc = parts.Length > 2 ? parts[2].Trim() : string.Empty;
            menu.Choices.Add(new MenuChoice(key, label, desc));
        }

        // Two forms. The old one, KEY;VARIABLE;CAPTION;value:label,value:label,..., adds a cycling
        // choice and sets the variable to its first value (as the old RetroCore did). The short one,
        // NAME=value, sets a variable when the menu is shown.
        private static void ParseMenuVar(Menu menu, string args, Dictionary<string, string> variables)
        {
            string[] parts = args.Split(';');
            if (parts.Length >= 4)
            {
                string[] pairs = parts[3].Split(',');
                string[] values = new string[pairs.Length];
                string[] labels = new string[pairs.Length];
                for (int p = 0; p < pairs.Length; p++)
                {
                    string pair = pairs[p].Trim();
                    int colon = pair.IndexOf(':');
                    values[p] = colon > 0 ? pair.Substring(0, colon) : pair;
                    labels[p] = colon > 0 ? pair.Substring(colon + 1) : pair;
                }

                string variable = parts[1].Trim();
                menu.Choices.Add(new MenuChoice(parts[0].Trim(), string.Empty, parts[2].Trim())
                {
                    CycleVariable = variable,
                    CycleValues = values,
                    CycleLabels = labels,
                });
                variables[variable] = values[0];
                return;
            }

            int eq = args.IndexOf('=');
            if (eq < 0) { menu.Variables[args.Trim()] = string.Empty; return; }
            menu.Variables[args.Substring(0, eq).Trim()] = args.Substring(eq + 1).Trim();
        }

        private static int FindLabel(ScriptLine[] lines, string name)
        {
            string needle = name.Trim();
            for (int i = 0; i < lines.Length; i++)
            {
                if (lines[i].Directive == ScriptDirective.Label
                    && string.Equals(lines[i].Argument, needle, StringComparison.OrdinalIgnoreCase))
                {
                    return i;
                }
            }
            return -1;
        }

        private bool PreprocessIncludes(
            string filePath,
            string baseDir,
            HashSet<string> seen,
            List<string> output,
            ICommandContext ctx,
            int depth)
        {
            if (depth > MaxIncludeDepth)
            {
                ctx.Output.WriteError("INCLUDE: maximum depth (" + MaxIncludeDepth + ") exceeded");
                return false;
            }
            string absolute = Path.GetFullPath(filePath);
            if (seen.Contains(absolute))
            {
                ctx.Output.WriteError("INCLUDE: circular include detected: " + filePath);
                return false;
            }
            seen.Add(absolute);
            string localBase = Path.GetDirectoryName(absolute) ?? baseDir;

            string[] rawLines;
            try { rawLines = File.ReadAllLines(absolute); }
            catch (IOException ex)
            {
                ctx.Output.WriteError("INCLUDE: cannot read " + filePath + ": " + ex.Message);
                return false;
            }

            // Legacy RetroCore DSL semantics: INCLUDE content is appended to the END
            // of the expanded script (reachable only via GOTO/GOSUB), never spliced
            // inline. Collect deferred includes while emitting main lines, then
            // recurse to append included content.
            List<(string Path, string BaseDir)> deferred = new List<(string Path, string BaseDir)>();

            for (int i = 0; i < rawLines.Length; i++)
            {
                string raw = rawLines[i];
                ScriptLine line = ScriptLexer.Classify(raw, i + 1);
                if (line.Directive == ScriptDirective.Include)
                {
                    string arg = line.Argument.Trim();
                    string resolved = Path.IsPathRooted(arg) ? arg : Path.Combine(localBase, arg);
                    deferred.Add((resolved, localBase));
                    continue;
                }
                output.Add(raw);
            }

            for (int i = 0; i < deferred.Count; i++)
            {
                (string Path, string BaseDir) entry = deferred[i];
                if (!PreprocessIncludes(entry.Path, entry.BaseDir, seen, output, ctx, depth + 1))
                {
                    seen.Remove(absolute);
                    return false;
                }
            }

            seen.Remove(absolute);
            return true;
        }

        private static ScriptLine[] LexAll(List<string> raw)
        {
            ScriptLine[] result = new ScriptLine[raw.Count];
            for (int i = 0; i < raw.Count; i++)
            {
                result[i] = ScriptLexer.Classify(raw[i], i + 1);
            }
            return result;
        }

        private IfTail EvaluateIf(string argument, out bool result, out string? error)
        {
            result = false;
            error = null;

            string expanded = VariableExpander.Expand(argument, _variables);

            // Split on the first THEN token (case-insensitive).
            int thenIdx = IndexOfWord(expanded, "THEN");
            string condition = thenIdx < 0 ? expanded : expanded.Substring(0, thenIdx);
            string tailText = thenIdx < 0 ? string.Empty : expanded.Substring(thenIdx + 4).Trim();

            // The older script files write the IF line without THEN:
            //   IF left = right SKIP|GOTO label|GOSUB label
            // with the words apart: left, the comparison, right, then the action as the fourth
            // word. Without this the action word is taken as part of the right-hand value, the
            // two are never equal, and the line does nothing.
            if (thenIdx < 0)
            {
                string[] words = expanded.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
                if (words.Length >= 4 && IsIfActionWord(words[3]))
                {
                    condition = words[0] + " " + words[1] + " " + words[2];
                    tailText = string.Join(" ", words, 3, words.Length - 3);
                }
            }

            if (!TryParseCondition(condition, out result, out error))
            {
                return new IfTail(IfAction.None, string.Empty);
            }

            if (tailText.Length == 0) return new IfTail(IfAction.None, string.Empty);

            int sp = FindWhitespace(tailText);
            string keyword = sp < 0 ? tailText : tailText.Substring(0, sp);
            string rest = sp < 0 ? string.Empty : tailText.Substring(sp + 1).Trim();
            string kw = keyword.ToUpperInvariant();
            switch (kw)
            {
                case "SKIP":  return new IfTail(IfAction.Skip, string.Empty);
                case "GOTO":  return new IfTail(IfAction.Goto, rest);
                case "GOSUB": return new IfTail(IfAction.Gosub, rest);
            }
            error = "Unrecognised IF action: " + keyword;
            return new IfTail(IfAction.None, string.Empty);
        }

        private static bool TryParseCondition(string condition, out bool result, out string? error)
        {
            result = false;
            error = null;
            string c = condition.Trim();
            // Try operators in order longest-first so '<=' / '>=' / '!=' win over single-char variants.
            // '<>' is "not equal" as the older script files write it; without it in the list
            // "a <> b" was read as "a is less than '> b'".
            string[] ops = new[] { "<=", ">=", "!=", "<>", "=", "<", ">" };
            for (int i = 0; i < ops.Length; i++)
            {
                int idx = c.IndexOf(ops[i], StringComparison.Ordinal);
                if (idx < 0) continue;
                string lhs = c.Substring(0, idx).Trim();
                string rhs = c.Substring(idx + ops[i].Length).Trim();
                bool numericLeft = long.TryParse(lhs, out long ln);
                bool numericRight = long.TryParse(rhs, out long rn);
                if (numericLeft && numericRight)
                {
                    result = ops[i] switch
                    {
                        "="  => ln == rn,
                        "!=" => ln != rn,
                        "<>" => ln != rn,
                        "<"  => ln <  rn,
                        "<=" => ln <= rn,
                        ">"  => ln >  rn,
                        ">=" => ln >= rn,
                        _    => false,
                    };
                    return true;
                }
                int cmp = string.Compare(lhs, rhs, StringComparison.OrdinalIgnoreCase);
                result = ops[i] switch
                {
                    "="  => cmp == 0,
                    "!=" => cmp != 0,
                    "<>" => cmp != 0,
                    "<"  => cmp <  0,
                    "<=" => cmp <= 0,
                    ">"  => cmp >  0,
                    ">=" => cmp >= 0,
                    _    => false,
                };
                return true;
            }
            error = "No comparison operator found in IF condition";
            return false;
        }

        private static bool IsIfActionWord(string word)
        {
            return word.Equals("SKIP", StringComparison.OrdinalIgnoreCase)
                || word.Equals("GOTO", StringComparison.OrdinalIgnoreCase)
                || word.Equals("GOSUB", StringComparison.OrdinalIgnoreCase);
        }

        private static int IndexOfWord(string haystack, string word)
        {
            int idx = 0;
            while (idx < haystack.Length)
            {
                int found = haystack.IndexOf(word, idx, StringComparison.OrdinalIgnoreCase);
                if (found < 0) return -1;
                bool leftOk = found == 0 || char.IsWhiteSpace(haystack[found - 1]);
                bool rightOk = found + word.Length >= haystack.Length
                    || char.IsWhiteSpace(haystack[found + word.Length]);
                if (leftOk && rightOk) return found;
                idx = found + 1;
            }
            return -1;
        }

        private static int FindWhitespace(string s)
        {
            for (int i = 0; i < s.Length; i++) if (s[i] == ' ' || s[i] == '\t') return i;
            return -1;
        }

        private enum IfAction { None, Skip, Goto, Gosub }

        private readonly struct IfTail
        {
            public IfTail(IfAction action, string argument) { Action = action; Argument = argument; }
            public IfAction Action { get; }
            public string Argument { get; }
        }
    }
}
