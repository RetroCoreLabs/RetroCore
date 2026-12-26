//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

// Desktop-only — part of the shared serial server.
#if !BROWSER
using System;

namespace RetroCore.Transports.Tcp
{
    /// <summary>
    /// Reads a telnet terminal type (RFC 1091) as the shared serial server needs it: is it a 3270
    /// terminal, which model, extended or not, and which station or group it asks for.
    /// </summary>
    /// <remarks>
    /// <para>The 3270 forms are those RFC 1576 section 4 names: <c>IBM-3278-n</c> and
    /// <c>IBM-3279-n</c>, n = 2 to 5, with an optional <c>-E</c>. A form with no model number
    /// (<c>IBM-3278</c>, <c>IBM-3279</c>) is taken as the server's default model; that is a choice
    /// of ours, not from the RFC.</para>
    /// <para>The selector after <c>@</c> (<c>IBM-3278-2@0C0</c>, <c>IBM-3278-2@TSO</c>) is our own
    /// form, chosen by Ronny 2026-12-02 for the shared server: a TN3270 client lets the user type any
    /// terminal type (x3270 and wc3270 have a terminal-name setting for it). It is not from an RFC.</para>
    /// <para>"Is a 3270" is decided by the prefix alone (<c>IBM-3278</c>, <c>IBM-3279</c> or
    /// <c>IBM-3287</c>, any case), so a 3270 client asking for something we cannot give (model 9, a
    /// broken selector) is still treated as a 3270 client and refused, never dropped into the
    /// character menu, which it could not show.</para>
    /// <para>Printers (2026-12-02): <c>IBM-3287-1</c> is the one printer type of RFC 2355 section
    /// 7.1, and the only <c>IBM-3287</c> form taken; it is read as kind <c>3287</c>, model 1, and
    /// may carry a selector like a display type (<c>IBM-3287-1@0C7</c>). Plain TN3270 (RFC 1576)
    /// names no printer type; a printer client such as pr3287 sends this one as its telnet
    /// terminal type.</para>
    /// </remarks>
    internal readonly struct Tn3270TerminalType
    {
        /// <summary>The kind of a display type (IBM-3278, IBM-3279), as the block terminal endpoints report it.</summary>
        internal const string KindDisplay = "3270";

        /// <summary>The kind of the printer type IBM-3287-1, as the block terminal endpoints report it.</summary>
        internal const string KindPrinter = "3287";

        private Tn3270TerminalType(bool is3270, bool valid, string baseType, int model, bool extended, string selector, string problem)
            : this(is3270, valid, baseType, model, extended, selector, problem, KindDisplay)
        {
        }

        private Tn3270TerminalType(bool is3270, bool valid, string baseType, int model, bool extended, string selector, string problem, string kind)
        {
            Kind = kind;
            Is3270 = is3270;
            Valid = valid;
            BaseType = baseType;
            Model = model;
            Extended = extended;
            Selector = selector;
            Problem = problem;
        }

        /// <summary>Gets the kind of endpoint the type asks for: <see cref="KindDisplay"/> or <see cref="KindPrinter"/>.</summary>
        internal string Kind { get; }

        /// <summary>Gets a value indicating whether the type is a 3270-family type, display or printer (by its prefix).</summary>
        internal bool Is3270 { get; }

        /// <summary>Gets a value indicating whether the whole type could be read.</summary>
        internal bool Valid { get; }

        /// <summary>Gets the type without the selector.</summary>
        internal string BaseType { get; }

        /// <summary>Gets the model: 2 to 5 for a display, 1 for the printer.</summary>
        internal int Model { get; }

        /// <summary>Gets a value indicating whether the type ends in <c>-E</c>.</summary>
        internal bool Extended { get; }

        /// <summary>Gets the selector after <c>@</c>, upper case, or empty.</summary>
        internal string Selector { get; }

        /// <summary>Gets why the type could not be read, when <see cref="Valid"/> is false.</summary>
        internal string Problem { get; }

        /// <summary>Reads a terminal type.</summary>
        /// <param name="type">The type as the client sent it.</param>
        /// <param name="defaultModel">The model for a type that names none.</param>
        /// <returns>What it says.</returns>
        internal static Tn3270TerminalType Parse(string type, int defaultModel)
        {
            string upper = (type ?? string.Empty).Trim().ToUpperInvariant();
            bool printer = upper.StartsWith("IBM-3287", StringComparison.Ordinal);
            if (!printer && !upper.StartsWith("IBM-3278", StringComparison.Ordinal) && !upper.StartsWith("IBM-3279", StringComparison.Ordinal))
            {
                return new Tn3270TerminalType(false, false, upper, 0, false, string.Empty, "not a 3270 terminal type");
            }

            string selector = string.Empty;
            string baseType = upper;
            int at = upper.IndexOf('@');
            if (at >= 0)
            {
                baseType = upper.Substring(0, at);
                selector = upper.Substring(at + 1);
                if (!IsSelector(selector))
                {
                    return new Tn3270TerminalType(true, false, baseType, 0, false, selector,
                        "'@" + selector + "' is not a device address or group name (1 to 8 letters and digits).", printer ? KindPrinter : KindDisplay);
                }
            }

            if (printer)
            {
                // RFC 2355 section 7.1 lists one printer type, IBM-3287-1; no other form is taken.
                if (baseType != "IBM-3287-1")
                {
                    return new Tn3270TerminalType(true, false, baseType, 0, false, selector,
                        "'" + baseType + "' is not the printer type IBM-3287-1 (RFC 2355 section 7.1).", KindPrinter);
                }

                return new Tn3270TerminalType(true, true, baseType, 1, false, selector, string.Empty, KindPrinter);
            }

            // IBM-3278 / IBM-3279: no model number.
            if (baseType.Length == 8)
            {
                return new Tn3270TerminalType(true, true, baseType, defaultModel, false, selector, string.Empty);
            }

            // IBM-3278-n or IBM-3278-n-E.
            if (baseType.Length < 10 || baseType[8] != '-' || baseType[9] < '2' || baseType[9] > '5')
            {
                return new Tn3270TerminalType(true, false, baseType, 0, false, selector,
                    "'" + baseType + "' is not IBM-3278-n or IBM-3279-n with n from 2 to 5 (RFC 1576 section 4).");
            }

            string rest = baseType.Substring(10);
            if (rest.Length != 0 && rest != "-E")
            {
                return new Tn3270TerminalType(true, false, baseType, 0, false, selector,
                    "'" + baseType + "' has '" + rest + "' after the model; only -E may follow it.");
            }

            return new Tn3270TerminalType(true, true, baseType, baseType[9] - '0', rest.Length != 0, selector, string.Empty);
        }

        // 1 to 8 letters and digits: a three-digit hex address fits, and so does a group name.
        private static bool IsSelector(string text)
        {
            if (text.Length == 0 || text.Length > 8) return false;
            for (int i = 0; i < text.Length; i++)
            {
                char c = text[i];
                if (!((c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9'))) return false;
            }
            return true;
        }
    }
}
#endif
