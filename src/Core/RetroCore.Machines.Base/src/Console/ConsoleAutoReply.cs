//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Threading;
using RetroCore.Abstractions.Machines.Console;
using RetroCore.Common;

namespace RetroCore.Machines.Base.Console
{
    /// <summary>
    /// Console auto-reply: watches what a machine's consoles print and, when a rule's text
    /// appears, types the rule's reply into that console, as an operator at the console would.
    /// </summary>
    /// <remarks>
    /// <para><b>Shared by every machine.</b> Every <see cref="MachineBase"/> owns one
    /// (<see cref="MachineBase.AutoReplies"/>); the host's <c>console.auto-reply</c> command adds
    /// and removes the rules, so a machine supplies nothing but its consoles. Nothing happens
    /// until a rule is added: there are no built-in rules.</para>
    /// <para><b>Watching.</b> A rule's console must announce what it prints through
    /// <see cref="IConsoleOutputActivity"/> (both <see cref="MachineConsole"/> and
    /// <see cref="HistoryBufferedConsole"/> do). That event only observes, so a rule takes no
    /// bytes away from a renderer or transport on the same console.</para>
    /// <para><b>Typing.</b> The machine is one thread. A sighting only queues the reply; the reply
    /// is typed by <see cref="Deliver"/>, which <see cref="MachineBase.DrainConsoleInput"/> calls
    /// on the machine thread at the top of every run slice, before the queued input of the
    /// consoles is handed to their chips. So a reply never reaches a chip from inside that chip's
    /// own write, and arrives the same way typed input from a terminal does. A reply the console
    /// cannot take yet (its input queue full) stays queued for the next slice.</para>
    /// <para><b>Delay.</b> A rule may wait a stretch of machine time (the machine's
    /// <see cref="MachineBase.DeviceScheduler"/> clock) before its reply is typed. A machine
    /// without that clock cannot take a delayed rule: <see cref="Add"/> refuses it.</para>
    /// <para><b>Threads.</b> Rules are added, listed and removed from the command thread while
    /// the machine thread matches and types; one lock covers the rule list and the queue. The
    /// chip is never called while the lock is held.</para>
    /// </remarks>
    public sealed class ConsoleAutoReply
    {
        // Covers _rules, _watches and _pending.
        private readonly object _lock = new object();

        // The rules in the order they were added.
        private readonly List<ConsoleAutoReplyRule> _rules = new List<ConsoleAutoReplyRule>();

        // One output subscription per watched console.
        private readonly List<Watch> _watches = new List<Watch>();

        // Replies seen and not typed yet, in the order their texts appeared.
        private readonly List<PendingReply> _pending = new List<PendingReply>();

        // Reused by Deliver for the replies taken off the queue in one call. Machine thread only.
        private readonly List<PendingReply> _ready = new List<PendingReply>();

        // The machine's clock, in nanoseconds of machine time.
        private readonly MachineClock _clock;

        // The number the next rule gets.
        private int _nextId = 1;

        // _pending.Count, readable without the lock so Deliver costs nothing when nothing waits.
        private int _pendingCount;

        /// <summary>
        /// What a <see cref="MachineClock"/> returns when the machine has no machine-time clock.
        /// </summary>
        public const long NoClock = -1;

        /// <summary>
        /// Gives the machine's time now.
        /// </summary>
        /// <returns>
        /// Nanoseconds of machine time, or <see cref="NoClock"/> when the machine has no clock.
        /// </returns>
        public delegate long MachineClock();

        /// <summary>
        /// Initializes a new instance of the <see cref="ConsoleAutoReply"/> class.
        /// </summary>
        /// <param name="clock">
        /// The machine's clock; used only by rules with a delay.
        /// </param>
        public ConsoleAutoReply(MachineClock clock)
        {
            _clock = clock ?? throw new ArgumentNullException(nameof(clock));
        }

        /// <summary>
        /// Gets the number of rules, once-rules that have fired included.
        /// </summary>
        public int Count
        {
            get
            {
                lock (_lock)
                {
                    return _rules.Count;
                }
            }
        }

        /// <summary>
        /// Gets the number of replies seen and not typed yet.
        /// </summary>
        public int PendingCount => Volatile.Read(ref _pendingCount);

        /// <summary>
        /// Adds a rule: when <paramref name="console"/> prints <paramref name="waitFor"/>, type
        /// <paramref name="reply"/> and the line end into it.
        /// </summary>
        /// <param name="console">
        /// The console to watch and type into.
        /// </param>
        /// <param name="waitFor">
        /// The text to wait for; not empty. Matched exactly, case included.
        /// </param>
        /// <param name="reply">
        /// The text to type; may be empty, which types only the line end (an empty reply).
        /// </param>
        /// <param name="always">
        /// True to fire every time the text appears; false to fire only the first time.
        /// </param>
        /// <param name="delayNanoseconds">
        /// Machine time between seeing the text and typing the reply; 0 for none.
        /// </param>
        /// <param name="lineEnd">
        /// What is typed after the reply.
        /// </param>
        /// <returns>
        /// The new rule.
        /// </returns>
        /// <exception cref="ArgumentException">
        /// Thrown when <paramref name="waitFor"/> is empty, <paramref name="delayNanoseconds"/> is
        /// negative, the console does not announce its output, or a delay is asked of a machine
        /// without a clock. The message says which, in words for the user.
        /// </exception>
        public ConsoleAutoReplyRule Add(IMachineConsole console, string waitFor, string reply, bool always, long delayNanoseconds, ConsoleAutoReplyLineEnd lineEnd)
        {
            if (console == null) throw new ArgumentNullException(nameof(console));
            if (string.IsNullOrEmpty(waitFor))
            {
                throw new ArgumentException("The text to wait for is empty.", nameof(waitFor));
            }
            if (delayNanoseconds < 0)
            {
                throw new ArgumentException("The delay is negative.", nameof(delayNanoseconds));
            }
            if (console is not IConsoleOutputActivity output)
            {
                throw new ArgumentException("Console '" + console.Name + "' does not announce what it prints, so it cannot be watched.", nameof(console));
            }
            if (delayNanoseconds > 0 && _clock() == NoClock)
            {
                throw new ArgumentException("This machine has no machine-time clock, so a reply cannot be delayed. Leave the delay out.", nameof(delayNanoseconds));
            }

            lock (_lock)
            {
                ConsoleAutoReplyRule rule = new ConsoleAutoReplyRule(_nextId++, console, waitFor, reply ?? string.Empty, always, delayNanoseconds, lineEnd);
                _rules.Add(rule);
                if (FindWatch(console) < 0)
                {
                    Watch watch = new Watch(this, console, output);
                    _watches.Add(watch);
                    watch.Subscribe();
                }
                Logger.Log($"[AutoReply] Rule {rule.Id} on '{console.Name}': wait for \"{waitFor}\", reply \"{rule.Reply}\"", Logger.LogLevel.Machine);
                return rule;
            }
        }

        /// <summary>
        /// Gives a copy of the rules, in the order they were added.
        /// </summary>
        /// <returns>
        /// The rules; empty when there are none.
        /// </returns>
        public ConsoleAutoReplyRule[] Snapshot()
        {
            lock (_lock)
            {
                return _rules.ToArray();
            }
        }

        /// <summary>
        /// Removes one rule, and its reply when that is still waiting to be typed.
        /// </summary>
        /// <param name="id">
        /// The rule's number.
        /// </param>
        /// <returns>
        /// True when there was such a rule.
        /// </returns>
        public bool Remove(int id)
        {
            lock (_lock)
            {
                for (int i = 0; i < _rules.Count; i++)
                {
                    if (_rules[i].Id != id) continue;
                    ConsoleAutoReplyRule rule = _rules[i];
                    _rules.RemoveAt(i);
                    DropPending(rule);
                    UnwatchIfUnused(rule.Console);
                    return true;
                }
            }
            return false;
        }

        /// <summary>
        /// Removes every rule and every reply still waiting to be typed.
        /// </summary>
        /// <returns>
        /// The number of rules removed.
        /// </returns>
        public int Clear()
        {
            lock (_lock)
            {
                int removed = _rules.Count;
                _rules.Clear();
                _pending.Clear();
                Volatile.Write(ref _pendingCount, 0);
                for (int i = 0; i < _watches.Count; i++)
                {
                    _watches[i].Unsubscribe();
                }
                _watches.Clear();
                return removed;
            }
        }

        /// <summary>
        /// Types the replies whose time has come into their consoles. Call on the machine thread,
        /// between run slices (<see cref="MachineBase.DrainConsoleInput"/> does).
        /// </summary>
        /// <returns>
        /// The number of replies typed.
        /// </returns>
        public int Deliver()
        {
            if (Volatile.Read(ref _pendingCount) == 0) return 0;

            _ready.Clear();
            long now = _clock();
            lock (_lock)
            {
                for (int i = 0; i < _pending.Count; i++)
                {
                    PendingReply p = _pending[i];
                    if (p.DueNanoseconds > 0 && (now == NoClock || now < p.DueNanoseconds)) continue;
                    _ready.Add(p);
                    _pending.RemoveAt(i);
                    i--;
                }
                Volatile.Write(ref _pendingCount, _pending.Count);
            }

            // Typed outside the lock: the chip may print while it takes the bytes (a console
            // printer echoes each key), and that output comes back into OnEmitted on this thread.
            int typed = 0;
            int putBack = 0;
            for (int i = 0; i < _ready.Count; i++)
            {
                PendingReply p = _ready[i];
                if (TypeReply(p.Rule))
                {
                    typed++;
                    Logger.Log($"[AutoReply] Rule {p.Rule.Id} typed \"{p.Rule.Reply}\" into '{p.Rule.ConsoleName}'", Logger.LogLevel.Machine);
                    continue;
                }

                // The console's input queue is full: try again next slice, ahead of later replies,
                // unless the rule was removed in the meantime.
                lock (_lock)
                {
                    if (_rules.Contains(p.Rule))
                    {
                        _pending.Insert(putBack++, p);
                        Volatile.Write(ref _pendingCount, _pending.Count);
                    }
                }
            }
            _ready.Clear();
            return typed;
        }

        // Types a rule's reply as a terminal of the console's line format would: on a 7-bit line
        // (ConsoleLineFormat) every byte carries the parity bit.
        private static bool TypeReply(ConsoleAutoReplyRule rule)
        {
            ConsoleLineFormat line = ConsoleLineFormats.Of(rule.Console);
            byte[] reply = rule.ReplyBytes;
            if (!line.IsSevenBit) return rule.Console.TryWriteBytes(reply);
            byte[] typed = System.Buffers.ArrayPool<byte>.Shared.Rent(reply.Length);
            try
            {
                for (int i = 0; i < reply.Length; i++) typed[i] = line.FromTerminal(reply[i]);
                return rule.Console.TryWriteBytes(typed.AsSpan(0, reply.Length));
            }
            finally
            {
                System.Buffers.ArrayPool<byte>.Shared.Return(typed);
            }
        }

        // Output from one watched console: run it through that console's rules. Machine thread.
        // The text is matched as a terminal of the line's format shows it: on a 7-bit line the
        // parity bit is dropped first, so 'login:' sent as 7E1 by SunOS still matches.
        private void OnEmitted(IMachineConsole console, ReadOnlySpan<byte> data)
        {
            ConsoleLineFormat line = ConsoleLineFormats.Of(console);
            if (line.IsSevenBit)
            {
                byte[] shown = System.Buffers.ArrayPool<byte>.Shared.Rent(data.Length);
                try
                {
                    for (int i = 0; i < data.Length; i++) shown[i] = line.ToTerminal(data[i]);
                    FeedRules(console, shown.AsSpan(0, data.Length));
                }
                finally
                {
                    System.Buffers.ArrayPool<byte>.Shared.Return(shown);
                }
                return;
            }
            FeedRules(console, data);
        }

        // Runs output through the rules that watch its console. Machine thread.
        private void FeedRules(IMachineConsole console, ReadOnlySpan<byte> data)
        {
            lock (_lock)
            {
                for (int i = 0; i < _rules.Count; i++)
                {
                    ConsoleAutoReplyRule rule = _rules[i];
                    if (!ReferenceEquals(rule.Console, console) || rule.Done) continue;
                    int hits = rule.Feed(data);
                    for (int h = 0; h < hits; h++)
                    {
                        long due = 0;
                        if (rule.DelayNanoseconds > 0)
                        {
                            long now = _clock();
                            due = now == NoClock ? 0 : now + rule.DelayNanoseconds;
                        }
                        _pending.Add(new PendingReply(rule, due));
                        Logger.Log($"[AutoReply] Rule {rule.Id} saw \"{rule.WaitFor}\" on '{console.Name}'", Logger.LogLevel.Machine);
                    }
                }
                Volatile.Write(ref _pendingCount, _pending.Count);
            }
        }

        // Index of the watch on a console, or -1. Caller holds the lock.
        private int FindWatch(IMachineConsole console)
        {
            for (int i = 0; i < _watches.Count; i++)
            {
                if (ReferenceEquals(_watches[i].Console, console)) return i;
            }
            return -1;
        }

        // Stops watching a console no rule names any more. Caller holds the lock.
        private void UnwatchIfUnused(IMachineConsole console)
        {
            for (int i = 0; i < _rules.Count; i++)
            {
                if (ReferenceEquals(_rules[i].Console, console)) return;
            }
            int at = FindWatch(console);
            if (at < 0) return;
            _watches[at].Unsubscribe();
            _watches.RemoveAt(at);
        }

        // Takes a removed rule's replies off the queue. Caller holds the lock.
        private void DropPending(ConsoleAutoReplyRule rule)
        {
            for (int i = _pending.Count - 1; i >= 0; i--)
            {
                if (ReferenceEquals(_pending[i].Rule, rule)) _pending.RemoveAt(i);
            }
            Volatile.Write(ref _pendingCount, _pending.Count);
        }

        /// <summary>
        /// A reply seen and not typed yet.
        /// </summary>
        private readonly struct PendingReply
        {
            /// <summary>
            /// The rule that fired.
            /// </summary>
            public readonly ConsoleAutoReplyRule Rule;

            /// <summary>
            /// Machine time at which the reply may be typed; 0 for at once.
            /// </summary>
            public readonly long DueNanoseconds;

            /// <summary>
            /// Initializes a new instance of the <see cref="PendingReply"/> struct.
            /// </summary>
            /// <param name="rule">
            /// The rule that fired.
            /// </param>
            /// <param name="dueNanoseconds">
            /// Machine time at which the reply may be typed; 0 for at once.
            /// </param>
            public PendingReply(ConsoleAutoReplyRule rule, long dueNanoseconds)
            {
                Rule = rule;
                DueNanoseconds = dueNanoseconds;
            }
        }

        /// <summary>
        /// The output subscription on one console.
        /// </summary>
        private sealed class Watch
        {
            private readonly ConsoleAutoReply _owner;
            private readonly IConsoleOutputActivity _output;
            private readonly ConsoleBytesOutput _handler;

            /// <summary>
            /// Initializes a new instance of the <see cref="Watch"/> class.
            /// </summary>
            /// <param name="owner">
            /// The auto-reply that gets the output.
            /// </param>
            /// <param name="console">
            /// The console watched.
            /// </param>
            /// <param name="output">
            /// The same console's output announcement.
            /// </param>
            public Watch(ConsoleAutoReply owner, IMachineConsole console, IConsoleOutputActivity output)
            {
                _owner = owner;
                _output = output;
                Console = console;
                _handler = OnEmitted;
            }

            /// <summary>
            /// Gets the console watched.
            /// </summary>
            public IMachineConsole Console { get; }

            /// <summary>
            /// Starts receiving the console's output.
            /// </summary>
            public void Subscribe()
            {
                _output.OnBytesEmitted += _handler;
            }

            /// <summary>
            /// Stops receiving the console's output.
            /// </summary>
            public void Unsubscribe()
            {
                _output.OnBytesEmitted -= _handler;
            }

            private void OnEmitted(ReadOnlySpan<byte> data)
            {
                _owner.OnEmitted(Console, data);
            }
        }
    }
}
