//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using RetroCore.Common;
using RetroCore.CPU.Base;
using RetroCore.Debugger.Dap.Protocol.Constants;
using RetroCore.Debugger.Dap.Protocol.Messages;

namespace RetroCore.Debugger.Dap.Server
{
    /// <content>
    /// How numbers are read and shown: sixteen-based, ten-based or eight-based (Ronny, 2026-12-28).
    /// </content>
    /// <remarks>
    /// <para>The base of what is shown can be switched in three ways, the same as in nd100x's debugger:
    /// the <c>radix</c> argument of <c>launch</c> and <c>attach</c>, the custom request
    /// <c>setRadix</c>, and <c>radix octal|decimal|hex</c> typed in the debug console. A request that
    /// asks for hex itself (<c>format.hex</c>, "View as hex" in VS Code) is answered in hex.</para>
    /// <para>It changes the text a person reads: values, results, log lines and frame names. References
    /// that a client sends back, and the addresses of a disassembly, stay sixteen-based.</para>
    /// </remarks>
    public sealed partial class DapDebugSession
    {
        private const string RadixWord = "radix";
        private const string RadixChoices = "radix is octal, decimal or hex, not '";

        private NumberBase _shownBase = NumberBase.Hex;

        /// <summary>
        /// True when the machine's own tools count in eights, so that a zero in front of a number
        /// makes it eight-based.
        /// </summary>
        private bool CountsInEights => CpuCountsInEights(DebugCpu);

        private static bool CpuCountsInEights(CpuBase? cpu)
        {
            return string.Equals(cpu?.Description?.NumericPresentation, "Octal", StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>The base for the answer to one request: hex when the request asks for it, otherwise the one switched to.</summary>
        private NumberBase BaseFor(Protocol.Types.ValueFormat? format) => format?.Hex == true ? NumberBase.Hex : _shownBase;

        /// <summary>A worked-out value as text. A negative one is ten-based in every base, as a sum below zero has no width.</summary>
        private static string ShowSigned(long value, NumberBase shown)
        {
            return value < 0
                ? value.ToString(System.Globalization.CultureInfo.InvariantCulture)
                : NumberText.Format((ulong)value, shown);
        }

        /// <summary>Takes the <c>radix</c> argument of <c>launch</c> or <c>attach</c>.</summary>
        /// <param name="word">The word sent, or null when there was none.</param>
        /// <param name="resp">The answer; refused for a word that is not a base.</param>
        /// <returns><see langword="false"/> when the request was refused.</returns>
        private bool TryTakeRadixArgument(string? word, DapResponse resp)
        {
            if (string.IsNullOrEmpty(word)) return true;
            if (!NumberText.TryParseBaseName(word, out NumberBase shown))
            {
                resp.Success = false;
                resp.Message = RadixChoices + word + "'";
                return false;
            }
            _shownBase = shown;
            return true;
        }

        private void HandleSetRadix(DapRequest req, DapResponse resp)
        {
            Protocol.Requests.SetRadixRequest? args = DeserialiseArgs<Protocol.Requests.SetRadixRequest>(req.Arguments);
            if (string.IsNullOrEmpty(args?.Radix))
            {
                resp.Success = false;
                resp.Message = "setRadix needs \"radix\": \"octal\", \"decimal\" or \"hex\"";
                return;
            }
            if (!TryTakeRadixArgument(args.Radix, resp)) return;
            resp.Success = true;
            EmitShownTextChanged();
        }

        /// <summary>The console command <c>radix</c> (tells) and <c>radix octal|decimal|hex</c> (switches).</summary>
        /// <param name="args">The evaluate request.</param>
        /// <param name="resp">The answer, filled in when it was the command.</param>
        /// <returns><see langword="false"/> when the text is not this command.</returns>
        /// <remarks>Only from the debug console, so that a variable with that name can still be watched.</remarks>
        private bool TryRadixConsoleCommand(Protocol.Requests.EvaluateRequest args, DapResponse resp)
        {
            if (args.Context != Protocol.Enums.DapEvaluationContext.Repl) return false;
            string text = args.Expression.Trim();
            if (!text.StartsWith(RadixWord, StringComparison.OrdinalIgnoreCase)) return false;
            string word = text.Substring(RadixWord.Length);
            if (word.Length > 0 && word[0] != ' ') return false;

            word = word.Trim();
            if (word.Length > 0)
            {
                if (!TryTakeRadixArgument(word, resp)) return true;
                EmitShownTextChanged();
            }
            resp.Success = true;
            resp.Body = new Protocol.Responses.EvaluateResponseBody
            {
                Result = RadixWord + " " + _shownBase.ToString().ToLowerInvariant(),
                Type = "string",
                VariablesReference = 0,
            };
            return true;
        }

        // The client asks again for what it shows.
        private void EmitShownTextChanged()
        {
            EmitEvent(new DapEvent
            {
                Event = DapEventNames.Invalidated,
                Body = new Protocol.Events.InvalidatedEventBody
                {
                    Areas = new List<Protocol.Enums.DapInvalidatedArea>
                    {
                        Protocol.Enums.DapInvalidatedArea.Variables,
                        Protocol.Enums.DapInvalidatedArea.Stacks,
                    },
                    ThreadId = 1,
                }
            });
        }
    }
}
