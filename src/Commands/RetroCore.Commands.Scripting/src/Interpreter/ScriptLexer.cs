//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

namespace RetroCore.Commands.Scripting.Interpreter
{
    /// <summary>
    /// Classifies raw script lines into <see cref="ScriptLine"/> records. Uses
    /// case-insensitive directive matching; the directive keyword is always
    /// the first whitespace-delimited token.
    /// </summary>
    public static class ScriptLexer
    {
        /// <summary>Classify a single line.</summary>
        /// <param name="raw">Source line (without trailing newline).</param>
        /// <param name="lineNumber">One-based line number.</param>
        public static ScriptLine Classify(string raw, int lineNumber)
        {
            if (raw == null) return new ScriptLine(ScriptDirective.None, string.Empty, string.Empty, lineNumber);

            // Strip trailing inline comment (outside quotes). Scripts historically do not
            // need quote-aware stripping here — directive lines don't quote their args.
            string trimmed = raw.Trim();
            if (trimmed.Length == 0) return new ScriptLine(ScriptDirective.None, string.Empty, trimmed, lineNumber);
            if (trimmed[0] == '#') return new ScriptLine(ScriptDirective.None, string.Empty, trimmed, lineNumber);

            // Inline '#' comment: keep only the portion before.
            int hash = trimmed.IndexOf('#');
            if (hash > 0)
            {
                string before = trimmed.Substring(0, hash).TrimEnd();
                if (before.Length == 0) return new ScriptLine(ScriptDirective.None, string.Empty, trimmed, lineNumber);
                trimmed = before;
            }

            // Echo directive: '@text'
            if (trimmed[0] == '@')
            {
                return new ScriptLine(ScriptDirective.Echo, trimmed.Substring(1), trimmed, lineNumber);
            }

            // Label: trailing ':' with no intervening whitespace that would indicate a command.
            // Accept forms: "NAME:" or "LABEL NAME:" — the historical DSL allows both.
            if (trimmed[trimmed.Length - 1] == ':')
            {
                string labelText = trimmed.Substring(0, trimmed.Length - 1).Trim();
                if (labelText.StartsWith("LABEL ", StringComparison.OrdinalIgnoreCase))
                {
                    labelText = labelText.Substring(6).Trim();
                }
                if (labelText.Length > 0 && IsLabelIdentifier(labelText))
                {
                    return new ScriptLine(ScriptDirective.Label, labelText, trimmed, lineNumber);
                }
            }

            // Keyword-based directives — first token uppercased.
            int spaceIdx = IndexOfWhitespace(trimmed);
            string keyword = spaceIdx < 0 ? trimmed : trimmed.Substring(0, spaceIdx);
            string rest = spaceIdx < 0 ? string.Empty : trimmed.Substring(spaceIdx + 1).Trim();
            string kw = keyword.ToUpperInvariant();

            switch (kw)
            {
                case "GOTO":      return new ScriptLine(ScriptDirective.Goto, rest, trimmed, lineNumber);
                case "GOSUB":     return new ScriptLine(ScriptDirective.Gosub, rest, trimmed, lineNumber);
                case "RETURN":    return new ScriptLine(ScriptDirective.Return, rest, trimmed, lineNumber);
                case "VAR":       return new ScriptLine(ScriptDirective.Var, rest, trimmed, lineNumber);
                case "UNSET":     return new ScriptLine(ScriptDirective.Unset, rest, trimmed, lineNumber);
                case "IF":        return new ScriptLine(ScriptDirective.If, rest, trimmed, lineNumber);
                case "INCLUDE":   return new ScriptLine(ScriptDirective.Include, rest, trimmed, lineNumber);
                case "MENUSTART": return new ScriptLine(ScriptDirective.MenuStart, rest, trimmed, lineNumber);
                case "MENUCHOICE":return new ScriptLine(ScriptDirective.MenuChoice, rest, trimmed, lineNumber);
                case "MENUVAR":   return new ScriptLine(ScriptDirective.MenuVar, rest, trimmed, lineNumber);
                case "MENUEND":   return new ScriptLine(ScriptDirective.MenuEnd, rest, trimmed, lineNumber);
                case "SHOWMENU":  return new ScriptLine(ScriptDirective.ShowMenu, rest, trimmed, lineNumber);
                case "MENU":      return new ScriptLine(ScriptDirective.ShowMenu, rest, trimmed, lineNumber);
                case "EOF":       return new ScriptLine(ScriptDirective.Eof, rest, trimmed, lineNumber);
            }

            return new ScriptLine(ScriptDirective.Command, string.Empty, trimmed, lineNumber);
        }

        private static int IndexOfWhitespace(string s)
        {
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                if (c == ' ' || c == '\t') return i;
            }
            return -1;
        }

        private static bool IsLabelIdentifier(string s)
        {
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                if (c == ' ' || c == '\t') return false;
                // Permissive: allow any non-whitespace, colon-free text (dashes, dots, etc.)
                if (c == ':') return false;
            }
            return true;
        }
    }
}
