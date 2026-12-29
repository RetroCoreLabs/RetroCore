//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using RetroCore.Commands.Abstractions;
using RetroCore.Commands.Abstractions.Models;
using RetroCore.Commands.Binding;
using RetroCore.Commands.Completion;
using RetroCore.Commands.Help;
using RetroCore.Commands.Parsing;
using RetroCore.Commands.Registry;

namespace RetroCore.Commands.Dispatch
{
    /// <summary>
    /// Reference implementation of <see cref="ICommandDispatcher"/>. Produced
    /// by the runtime; UIs depend on the abstraction interface only.
    /// </summary>
    public sealed class CommandDispatcher : ICommandDispatcher
    {
        private readonly CommandRegistry _registry;
        private readonly CommandTextParser _parser;
        private readonly CommandBinder _binder;

        // Dynamically-registered per-parameter completion providers, keyed by
        // "<command-path>\0<parameter-name>" (case-insensitive). Hosts register these
        // at bootstrap for values that are only known at runtime — the attached
        // machine's IEC device kinds, the live machine catalogue, the set of active
        // command paths — which a compile-time [Arg] attribute cannot express. A
        // registered provider takes precedence over reflected/enum/path completion for
        // that parameter.
        private readonly Dictionary<string, CompletionProvider> _paramProviders =
            new Dictionary<string, CompletionProvider>(StringComparer.OrdinalIgnoreCase);

        /// <summary>Construct a dispatcher.</summary>
        /// <param name="registry">The populated command registry.</param>
        /// <param name="parser">The text parser (defaults to a new <see cref="CommandTextParser"/>).</param>
        /// <param name="binder">The binder (defaults to one using <see cref="DefaultNumericParser"/>).</param>
        public CommandDispatcher(
            CommandRegistry registry,
            CommandTextParser? parser = null,
            CommandBinder? binder = null)
        {
            _registry = registry ?? throw new ArgumentNullException(nameof(registry));
            _parser = parser ?? new CommandTextParser();
            _binder = binder ?? new CommandBinder(DefaultNumericParser.Instance);
        }

        /// <summary>
        /// Register a runtime completion provider for one positional parameter of one
        /// command. Consulted by <see cref="GetCompletions"/> and takes precedence over
        /// the parameter's reflected provider, enum names, or path completion.
        /// </summary>
        /// <param name="commandPath">The exact command path (for example <c>machine.iec.attach</c>).</param>
        /// <param name="parameterName">The parameter name as declared by its <c>[Arg(Name = ...)]</c>.</param>
        /// <param name="provider">The provider; receives the live context and the partial text, returns prefix-matched candidates.</param>
        /// <exception cref="ArgumentException">Thrown when <paramref name="commandPath"/> or <paramref name="parameterName"/> is null or blank.</exception>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="provider"/> is null.</exception>
        public void RegisterCompletion(string commandPath, string parameterName, CompletionProvider provider)
        {
            if (string.IsNullOrWhiteSpace(commandPath)) throw new ArgumentException("commandPath is required", nameof(commandPath));
            if (string.IsNullOrWhiteSpace(parameterName)) throw new ArgumentException("parameterName is required", nameof(parameterName));
            if (provider == null) throw new ArgumentNullException(nameof(provider));
            _paramProviders[commandPath + "\0" + parameterName] = provider;
        }

        /// <inheritdoc/>
        public ICommandResult Invoke(ICommandInvocation invocation, ICommandContext ctx)
        {
            if (invocation == null) throw new ArgumentNullException(nameof(invocation));
            if (ctx == null) throw new ArgumentNullException(nameof(ctx));

            CompiledCommand? cmd = _registry.FindCommand(invocation.CommandPath);
            if (cmd == null)
            {
                return CommandResult.NotFound(invocation.CommandPath);
            }

            BindResult bind = _binder.Bind(cmd.Descriptor, invocation, ctx, cmd.ExpectsContext);
            if (!bind.Success)
            {
                return CommandResult.BadInvocation(bind.Error!);
            }

            return GuardedHandler.Invoke(cmd, bind.Arguments!, ctx);
        }

        /// <inheritdoc/>
        public ICommandResult InvokeText(string line, ICommandContext ctx)
        {
            if (line == null) throw new ArgumentNullException(nameof(line));
            if (ctx == null) throw new ArgumentNullException(nameof(ctx));

            ParsedLine parsed = _parser.Parse(line);
            if (!parsed.IsValid) return CommandResult.BadInvocation(parsed.ParseError!);
            if (parsed.Tokens.Count == 0) return CommandResult.Ok();

            TokenResolution tr = ResolveCommandPath(parsed);
            if (tr.Command == null)
            {
                List<string> suggestions = _registry.SuggestCommandNames(tr.FailedPath, 5);
                if (suggestions.Count > 0)
                {
                    return CommandResult.NotFound(
                        tr.FailedPath + " — did you mean: " + string.Join(", ", suggestions) + "?");
                }
                return CommandResult.NotFound(tr.FailedPath);
            }

            // Inline help sentinel: "<command> ?"  (also "<command> --help" / "-h")
            // prints the command's help instead of running it. Handled centrally so
            // EVERY command supports it with no per-handler flag. The word form
            // "help <command>" is the equivalent, and both render the same detail.
            // A quoted "?" is left alone so a command that genuinely takes "?" as a
            // value can still receive it.
            for (int i = tr.RemainingStart; i < parsed.Tokens.Count; i++)
            {
                Token t = parsed.Tokens[i];
                bool isHelpToken =
                    (t.Kind == TokenKind.Word && !t.IsQuoted && t.Text == "?")
                    || (t.Kind == TokenKind.OptionLong && string.Equals(t.Text, "help", StringComparison.OrdinalIgnoreCase))
                    || (t.Kind == TokenKind.OptionShort && string.Equals(t.Text, "h", StringComparison.OrdinalIgnoreCase));
                if (isHelpToken)
                {
                    HelpRenderer renderer = new HelpRenderer(new HelpIndex(_registry));
                    ctx.Output.WriteText(renderer.RenderCommand(tr.Command.Descriptor));
                    return CommandResult.Ok();
                }
            }

            ICommandInvocation invocation = BuildInvocationFromTokens(
                tr.Command.Descriptor,
                parsed.Tokens,
                tr.RemainingStart,
                line);

            return Invoke(invocation, ctx);
        }

        /// <inheritdoc/>
        public IReadOnlyList<CompletionItem> GetCompletions(string line, int caret, ICommandContext ctx)
        {
            if (line == null) line = string.Empty;
            if (caret < 0) caret = 0;
            if (caret > line.Length) caret = line.Length;

            string prefixLine = line.Substring(0, caret);
            ParsedLine parsed = _parser.Parse(prefixLine);

            // Determine the partial word under the caret.
            string partial = ExtractTrailingPartial(prefixLine);

            // No tokens yet — suggest active command paths that START with the partial.
            // Tab completion is prefix-only; substring / fuzzy matching is the job
            // of the dispatch-failure "did you mean...?" hint, not the Tab key.
            if (parsed.Tokens.Count == 0 || (parsed.Tokens.Count == 1 && !prefixLine.EndsWith(" ", StringComparison.Ordinal)))
            {
                List<string> names = _registry.SuggestCommandNamesByPrefix(partial, 20);
                List<CompletionItem> items = new List<CompletionItem>(names.Count);
                for (int i = 0; i < names.Count; i++) items.Add(new CompletionItem(names[i]));
                return items;
            }

            TokenResolution tr = ResolveCommandPath(parsed);
            if (tr.Command == null)
            {
                // Still in the command-name region — prefix-only completion here too.
                string joined = JoinWords(parsed.Tokens, 0, parsed.Tokens.Count);
                List<string> names = _registry.SuggestCommandNamesByPrefix(joined, 20);
                List<CompletionItem> items = new List<CompletionItem>(names.Count);
                for (int i = 0; i < names.Count; i++) items.Add(new CompletionItem(names[i]));
                return items;
            }

            // Past the command name — suggest based on the current parameter slot.
            // When the caret sits on an in-progress word (no trailing space) that word
            // IS the partial for the CURRENT slot, so it must NOT push the slot index
            // forward — otherwise typing the first character of an argument would jump
            // completion to the NEXT parameter (the long-standing "params never
            // complete" bug). Only a COMPLETED word (followed by a space) advances the
            // slot. An option partial ("-x") is handled by the option region below and
            // was never counted as a Word, so it needs no adjustment.
            int wordsAfter = CountWordsAfter(parsed.Tokens, tr.RemainingStart);
            bool typingWordPartial =
                partial.Length > 0
                && partial[0] != '-'
                && !prefixLine.EndsWith(" ", StringComparison.Ordinal)
                && !prefixLine.EndsWith("\t", StringComparison.Ordinal);
            int positionalIndex = typingWordPartial ? wordsAfter - 1 : wordsAfter;
            if (positionalIndex < 0) positionalIndex = 0;
            ICommandDescriptor d = tr.Command.Descriptor;
            if (positionalIndex < d.Parameters.Count)
            {
                IParameterDescriptor p = d.Parameters[positionalIndex];
                // Runtime-registered provider (host-supplied) wins — it can see the
                // attached machine / catalogue that a compile-time attribute cannot.
                if (_paramProviders.TryGetValue(d.Path + "\0" + p.Name, out CompletionProvider? dyn) && dyn != null)
                {
                    IReadOnlyList<string> list = dyn(ctx, partial);
                    List<CompletionItem> items = new List<CompletionItem>(list.Count);
                    for (int i = 0; i < list.Count; i++) items.Add(new CompletionItem(list[i], p.Description));
                    return items;
                }
                if (p.Completions != null)
                {
                    // The provider owns prefix filtering (it receives the partial).
                    IReadOnlyList<string> list = p.Completions(ctx, partial);
                    List<CompletionItem> items = new List<CompletionItem>(list.Count);
                    for (int i = 0; i < list.Count; i++) items.Add(new CompletionItem(list[i], p.Description));
                    return items;
                }
                // Built-in enum completion. Filter by the partial: TryComplete replaces
                // the typed partial with these candidates (via their longest common
                // prefix), so every candidate MUST start with what the user has typed —
                // an unfiltered list would corrupt the edit line or show everything.
                if (p.ClrType.IsEnum)
                {
                    string[] names = Enum.GetNames(p.ClrType);
                    List<CompletionItem> items = new List<CompletionItem>(names.Length);
                    for (int i = 0; i < names.Length; i++)
                    {
                        if (partial.Length == 0 || names[i].StartsWith(partial, StringComparison.OrdinalIgnoreCase))
                        {
                            items.Add(new CompletionItem(names[i], p.Description));
                        }
                    }
                    return items;
                }
                // Built-in path completion driven by the parameter's SEMANTIC type.
                // A path arg is usually a plain string on the handler, so ClrType is
                // no help — ParameterType.File / .Directory is what advertises "this is
                // a path", and the enum's own docs promise Tab lists files/dirs here.
                if (p.Type == ParameterType.File || p.Type == ParameterType.Directory)
                {
                    IReadOnlyList<string> paths = p.Type == ParameterType.File
                        ? BuiltInCompletionProviders.Files(ctx, partial)
                        : BuiltInCompletionProviders.Directories(ctx, partial);
                    List<CompletionItem> items = new List<CompletionItem>(paths.Count);
                    for (int i = 0; i < paths.Count; i++) items.Add(new CompletionItem(paths[i], p.Description));
                    return items;
                }
            }

            // Option-name region: if partial starts with '-', list options.
            if (partial.Length > 0 && partial[0] == '-')
            {
                List<CompletionItem> items = new List<CompletionItem>(d.Options.Count);
                for (int i = 0; i < d.Options.Count; i++)
                {
                    IOptionDescriptor o = d.Options[i];
                    items.Add(new CompletionItem("--" + o.Name, o.Description));
                }
                return items;
            }

            return Array.Empty<CompletionItem>();
        }

        /// <inheritdoc/>
        public ICommandResolution Resolve(string commandPath, ICommandContext ctx)
        {
            if (commandPath == null) throw new ArgumentNullException(nameof(commandPath));
            if (ctx == null) throw new ArgumentNullException(nameof(ctx));

            CompiledCommand? cmd = _registry.FindCommand(commandPath);
            if (cmd == null)
            {
                List<string> suggestions = _registry.SuggestCommandNames(commandPath, 5);
                return CommandResolution.NotFound(suggestions);
            }

            if (cmd.Module.Active) return CommandResolution.Active(cmd.Descriptor);

            string reason = cmd.Module.InactiveReason(ctx) ?? "Module inactive";
            return CommandResolution.Inactive(cmd.Descriptor, reason);
        }

        /// <inheritdoc/>
        public IReadOnlyList<ICommandDescriptor> GetActiveCommands(ICommandContext ctx)
            => _registry.GetActiveCommands();

        private TokenResolution ResolveCommandPath(ParsedLine parsed)
        {
            // Longest-match: try dotted-join of words 0..n, 0..n-1, ..., 0..1.
            int wordCount = 0;
            for (int i = 0; i < parsed.Tokens.Count; i++)
            {
                if (parsed.Tokens[i].Kind == TokenKind.Word) wordCount++;
                else break;
            }

            // A first word that already has a dot is the whole command name, written out: the
            // words after it are its arguments and are never joined onto it. Without this,
            // "console.mux 3270" (open the shared server on port 3270) ran the different
            // command console.mux.3270. Joining stays for the spaced form ("console mux 3270").
            if (wordCount > 1 && parsed.Tokens[0].Text.IndexOf('.') > 0
                && _registry.FindCommand(parsed.Tokens[0].Text) != null)
            {
                wordCount = 1;
            }

            for (int take = wordCount; take >= 1; take--)
            {
                string candidate = JoinWords(parsed.Tokens, 0, take);
                CompiledCommand? cc = _registry.FindCommand(candidate);
                if (cc != null) return new TokenResolution(cc, take);

                // Also try dotted form: maybe user typed "mount.list" as a single word.
                if (take == 1 && candidate.IndexOf('.') > 0)
                {
                    cc = _registry.FindCommand(candidate);
                    if (cc != null) return new TokenResolution(cc, 1);
                }
            }

            string failed = wordCount > 0 ? JoinWords(parsed.Tokens, 0, 1) : string.Empty;
            return new TokenResolution(null, 0) { FailedPath = failed };
        }

        private static string JoinWords(IReadOnlyList<Token> tokens, int start, int count)
        {
            if (count <= 0) return string.Empty;
            if (count == 1) return tokens[start].Text;
            System.Text.StringBuilder sb = new System.Text.StringBuilder();
            sb.Append(tokens[start].Text);
            for (int i = 1; i < count; i++)
            {
                sb.Append('.');
                sb.Append(tokens[start + i].Text);
            }
            return sb.ToString();
        }

        private static ICommandInvocation BuildInvocationFromTokens(
            ICommandDescriptor desc,
            IReadOnlyList<Token> tokens,
            int remainingStart,
            string line)
        {
            List<object?> positional = new List<object?>();
            Dictionary<string, object?> options = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase);

            int i = remainingStart;
            while (i < tokens.Count)
            {
                Token t = tokens[i];
                bool isOption = t.Kind == TokenKind.OptionLong || t.Kind == TokenKind.OptionShort;

                // A word that starts with "-" or "--" is an option only when the command has an
                // option of that name. Any other such word is an argument and reaches the command as
                // it was typed. Before 2026-12-04 it was kept as an option nobody asked for, it took
                // the next word as its value, and the binder (which reads only the command's own
                // options) threw both away: "machine.import --replace <file>" lost the word AND the file.
                IOptionDescriptor? optDesc = isOption ? FindOption(desc, t.Text) : null;
                if (isOption && optDesc == null)
                {
                    isOption = false;
                }

                // If the next positional parameter captures the rest of the line, take the verbatim
                // remainder from this token's source offset to end of line — spaces AND quote
                // characters intact, exactly as the user typed it (so kb.queue PRINT "HI" sends the
                // quotes too). No tokenization / unquoting is applied to a rest parameter.
                if (!isOption
                    && positional.Count < desc.Parameters.Count
                    && desc.Parameters[positional.Count].IsRest)
                {
                    positional.Add(line.Substring(t.Start));
                    break;
                }

                if (isOption)
                {
                    // optDesc is not null here: an option the command does not have was made an
                    // argument above.
                    if (optDesc!.IsFlag)
                    {
                        // "--name=value", or "--name true" and "--name false". Any other word after it
                        // is an argument of the command: "--replace <file>".
                        if (i + 1 < tokens.Count && IsFlagValue(tokens[i + 1]))
                        {
                            options[optDesc.Name] = tokens[i + 1].Text;
                            i += 2;
                            continue;
                        }
                        options[optDesc.Name] = true;
                        i++;
                        continue;
                    }

                    // Consume the next token as the value.
                    if (i + 1 < tokens.Count)
                    {
                        Token next = tokens[i + 1];
                        if (next.Kind == TokenKind.Assignment || next.Kind == TokenKind.Word)
                        {
                            options[optDesc.Name] = next.Text;
                            i += 2;
                            continue;
                        }
                    }
                    // No value available — treat as flag.
                    options[optDesc.Name] = null;
                    i++;
                    continue;
                }

                if (t.Kind == TokenKind.OptionLong || t.Kind == TokenKind.OptionShort)
                {
                    // Not one of the command's options: the word as it was typed, "--name" or
                    // "-n", with "=value" put back when the parser split one off.
                    string word = (t.Kind == TokenKind.OptionLong ? "--" : "-") + t.Text;
                    if (i + 1 < tokens.Count && tokens[i + 1].Kind == TokenKind.Assignment)
                    {
                        word += "=" + tokens[i + 1].Text;
                        i++;
                    }
                    positional.Add(word);
                    i++;
                    continue;
                }

                if (t.Kind == TokenKind.Assignment)
                {
                    // Orphan assignment (not preceded by an option) — treat as positional.
                    positional.Add(t.Text);
                    i++;
                    continue;
                }

                positional.Add(t.Text);
                i++;
            }

            return new CommandInvocation(desc.Path, positional.ToArray(), options, CommandInvocationSource.Text);
        }

        // True when a word after a yes/no option is its value and not an argument of the command.
        private static bool IsFlagValue(Token next)
        {
            if (next.Kind == TokenKind.Assignment) return true;
            return next.Kind == TokenKind.Word
                && (string.Equals(next.Text, "true", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(next.Text, "false", StringComparison.OrdinalIgnoreCase));
        }

        private static IOptionDescriptor? FindOption(ICommandDescriptor desc, string name)
        {
            for (int i = 0; i < desc.Options.Count; i++)
            {
                IOptionDescriptor o = desc.Options[i];
                if (string.Equals(o.Name, name, StringComparison.OrdinalIgnoreCase)) return o;
                for (int a = 0; a < o.Aliases.Count; a++)
                {
                    if (string.Equals(o.Aliases[a], name, StringComparison.OrdinalIgnoreCase)) return o;
                }
            }
            return null;
        }

        private static int CountWordsAfter(IReadOnlyList<Token> tokens, int start)
        {
            int count = 0;
            for (int i = start; i < tokens.Count; i++)
            {
                if (tokens[i].Kind == TokenKind.Word) count++;
            }
            return count;
        }

        private static string ExtractTrailingPartial(string prefixLine)
        {
            if (prefixLine.Length == 0) return string.Empty;
            int end = prefixLine.Length;
            int start = end;
            while (start > 0)
            {
                char c = prefixLine[start - 1];
                if (c == ' ' || c == '\t') break;
                start--;
            }
            return prefixLine.Substring(start, end - start);
        }

        private struct TokenResolution
        {
            public CompiledCommand? Command;
            public int RemainingStart;     // index of first non-command-name token
            public string FailedPath;

            public TokenResolution(CompiledCommand? command, int remainingStart)
            {
                Command = command;
                RemainingStart = remainingStart;
                FailedPath = string.Empty;
            }
        }
    }
}
