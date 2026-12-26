//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Text;
using System.Threading;
using RetroCore.Abstractions.Machines.Console;

namespace RetroCore.Machines.Base.Console
{
    /// <summary>
    /// What an auto-reply types after its reply text: the byte or bytes of the Enter key.
    /// </summary>
    public enum ConsoleAutoReplyLineEnd
    {
        /// <summary>
        /// CR (0x0D), what the Enter or Return key of a terminal sends. The default.
        /// </summary>
        CarriageReturn,

        /// <summary>
        /// LF (0x0A).
        /// </summary>
        LineFeed,

        /// <summary>
        /// CR then LF.
        /// </summary>
        CarriageReturnLineFeed,

        /// <summary>
        /// Nothing: the reply is typed as it is written.
        /// </summary>
        None,
    }

    /// <summary>
    /// One auto-reply rule: when a console prints the text, type the reply into it.
    /// </summary>
    /// <remarks>
    /// Made and owned by <see cref="ConsoleAutoReply"/>. The text is matched byte by byte on the
    /// console's output, with the bytes the console's own <see cref="IMachineConsole.Encoding"/>
    /// gives for it, so text split across several writes still matches. The match state is kept
    /// per rule (a prefix table, so a partial match that fails can still be the start of the
    /// next one).
    /// </remarks>
    public sealed class ConsoleAutoReplyRule
    {
        // The text to wait for, in the console's encoding.
        private readonly byte[] _pattern;

        // For each length of matched prefix, the length of the longest proper prefix that is also
        // a suffix of it: where the match goes on when the next byte does not fit.
        private readonly int[] _fallback;

        // The bytes typed when the rule fires: the reply in the console's encoding, then the line end.
        private readonly byte[] _replyBytes;

        // How many bytes of the pattern the output has matched so far. Machine thread only.
        private int _matched;

        // How many times the text was seen. Written on the machine thread, read by commands.
        private int _firedCount;

        /// <summary>
        /// Initializes a new instance of the <see cref="ConsoleAutoReplyRule"/> class.
        /// </summary>
        /// <param name="id">
        /// The rule's number, as <c>console.auto-reply list</c> shows it.
        /// </param>
        /// <param name="console">
        /// The console watched and typed into.
        /// </param>
        /// <param name="waitFor">
        /// The text to wait for; not empty.
        /// </param>
        /// <param name="reply">
        /// The text to type; may be empty (only the line end is typed).
        /// </param>
        /// <param name="always">
        /// True to fire every time the text appears; false to fire once.
        /// </param>
        /// <param name="delayNanoseconds">
        /// Machine time between seeing the text and typing the reply; 0 for none.
        /// </param>
        /// <param name="lineEnd">
        /// What is typed after the reply.
        /// </param>
        internal ConsoleAutoReplyRule(int id, IMachineConsole console, string waitFor, string reply, bool always, long delayNanoseconds, ConsoleAutoReplyLineEnd lineEnd)
        {
            Id = id;
            Console = console;
            WaitFor = waitFor;
            Reply = reply;
            Always = always;
            DelayNanoseconds = delayNanoseconds;
            LineEnd = lineEnd;

            Encoding encoding = console.Encoding;
            _pattern = encoding.GetBytes(waitFor);
            _fallback = BuildFallback(_pattern);

            byte[] replyText = encoding.GetBytes(reply);
            int endLength = lineEnd == ConsoleAutoReplyLineEnd.CarriageReturnLineFeed ? 2 : (lineEnd == ConsoleAutoReplyLineEnd.None ? 0 : 1);
            _replyBytes = new byte[replyText.Length + endLength];
            replyText.CopyTo(_replyBytes, 0);
            if (lineEnd == ConsoleAutoReplyLineEnd.CarriageReturn || lineEnd == ConsoleAutoReplyLineEnd.CarriageReturnLineFeed)
            {
                _replyBytes[replyText.Length] = 0x0D;
            }
            if (lineEnd == ConsoleAutoReplyLineEnd.LineFeed)
            {
                _replyBytes[replyText.Length] = 0x0A;
            }
            if (lineEnd == ConsoleAutoReplyLineEnd.CarriageReturnLineFeed)
            {
                _replyBytes[replyText.Length + 1] = 0x0A;
            }
        }

        /// <summary>
        /// Gets the rule's number, as <c>console.auto-reply list</c> shows it and
        /// <c>console.auto-reply remove</c> takes it.
        /// </summary>
        public int Id { get; }

        /// <summary>
        /// Gets the console the rule watches and types into.
        /// </summary>
        public IMachineConsole Console { get; }

        /// <summary>
        /// Gets the console's name, as <c>console.list</c> shows it.
        /// </summary>
        public string ConsoleName => Console.Name;

        /// <summary>
        /// Gets the text the rule waits for.
        /// </summary>
        public string WaitFor { get; }

        /// <summary>
        /// Gets the text the rule types, before its line end.
        /// </summary>
        public string Reply { get; }

        /// <summary>
        /// Gets a value indicating whether the rule fires every time the text appears (true) or
        /// only the first time (false).
        /// </summary>
        public bool Always { get; }

        /// <summary>
        /// Gets the machine time, in nanoseconds, between seeing the text and typing the reply.
        /// </summary>
        public long DelayNanoseconds { get; }

        /// <summary>
        /// Gets what is typed after the reply.
        /// </summary>
        public ConsoleAutoReplyLineEnd LineEnd { get; }

        /// <summary>
        /// Gets how many times the text has been seen since the rule was added.
        /// </summary>
        public int FiredCount => Volatile.Read(ref _firedCount);

        /// <summary>
        /// Gets a value indicating whether a once-rule has fired and watches no more.
        /// </summary>
        public bool Done => !Always && FiredCount > 0;

        /// <summary>
        /// Gets the bytes typed when the rule fires: the reply, then the line end.
        /// </summary>
        internal byte[] ReplyBytes => _replyBytes;

        /// <summary>
        /// Gives the short name of a line end, as the command line writes it.
        /// </summary>
        /// <param name="lineEnd">
        /// The line end.
        /// </param>
        /// <returns>
        /// <c>cr</c>, <c>lf</c>, <c>crlf</c> or <c>none</c>.
        /// </returns>
        public static string LineEndText(ConsoleAutoReplyLineEnd lineEnd)
        {
            switch (lineEnd)
            {
                case ConsoleAutoReplyLineEnd.LineFeed: return "lf";
                case ConsoleAutoReplyLineEnd.CarriageReturnLineFeed: return "crlf";
                case ConsoleAutoReplyLineEnd.None: return "none";
                default: return "cr";
            }
        }

        /// <summary>
        /// Reads a line end from its short name.
        /// </summary>
        /// <param name="text">
        /// <c>cr</c>, <c>lf</c>, <c>crlf</c> or <c>none</c>, in any case.
        /// </param>
        /// <param name="lineEnd">
        /// The line end read.
        /// </param>
        /// <returns>
        /// True when <paramref name="text"/> names a line end.
        /// </returns>
        public static bool TryParseLineEnd(string text, out ConsoleAutoReplyLineEnd lineEnd)
        {
            lineEnd = ConsoleAutoReplyLineEnd.CarriageReturn;
            if (string.Equals(text, "cr", StringComparison.OrdinalIgnoreCase)) return true;
            if (string.Equals(text, "lf", StringComparison.OrdinalIgnoreCase))
            {
                lineEnd = ConsoleAutoReplyLineEnd.LineFeed;
                return true;
            }
            if (string.Equals(text, "crlf", StringComparison.OrdinalIgnoreCase))
            {
                lineEnd = ConsoleAutoReplyLineEnd.CarriageReturnLineFeed;
                return true;
            }
            if (string.Equals(text, "none", StringComparison.OrdinalIgnoreCase))
            {
                lineEnd = ConsoleAutoReplyLineEnd.None;
                return true;
            }
            return false;
        }

        /// <summary>
        /// Feeds output bytes through the rule's match and counts each time the whole text is seen.
        /// </summary>
        /// <param name="data">
        /// Bytes the console printed, in order.
        /// </param>
        /// <returns>
        /// How many times the text was completed inside <paramref name="data"/>; at most 1 for a
        /// once-rule, which stops watching after its first match.
        /// </returns>
        internal int Feed(ReadOnlySpan<byte> data)
        {
            int hits = 0;
            for (int i = 0; i < data.Length; i++)
            {
                if (Done)
                {
                    break;
                }

                byte b = data[i];
                while (_matched > 0 && _pattern[_matched] != b)
                {
                    _matched = _fallback[_matched - 1];
                }
                if (_pattern[_matched] == b)
                {
                    _matched++;
                }
                if (_matched == _pattern.Length)
                {
                    // A new match starts after this one: matches do not overlap, so a reply that
                    // the console echoes is not taken as a second sighting of a text it contains.
                    _matched = 0;
                    Interlocked.Increment(ref _firedCount);
                    hits++;
                }
            }
            return hits;
        }

        // The prefix table of the pattern (the standard Knuth-Morris-Pratt one).
        private static int[] BuildFallback(byte[] pattern)
        {
            int[] fallback = new int[pattern.Length];
            int k = 0;
            for (int i = 1; i < pattern.Length; i++)
            {
                while (k > 0 && pattern[i] != pattern[k])
                {
                    k = fallback[k - 1];
                }
                if (pattern[i] == pattern[k])
                {
                    k++;
                }
                fallback[i] = k;
            }
            return fallback;
        }
    }
}
