//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Text;
using RetroCore.Abstractions.Machines.Console;
using RetroCore.Machines.Base.Console;
using NUnit.Framework;

namespace RetroCore.Machines.Base.Tests.Console
{
    /// <summary>
    /// <see cref="ConsoleAutoReply"/>: a rule waits for a text on one console's output and types
    /// its reply into that console, on the machine thread, once or every time.
    /// </summary>
    [TestFixture]
    public class ConsoleAutoReplyTests
    {
        // The fake machine clock the delayed rules read, in nanoseconds.
        private long _now;

        [SetUp]
        public void ResetClock()
        {
            _now = 0;
        }

        [Test]
        public void A_once_rule_types_its_reply_and_the_line_end_once()
        {
            ConsoleAutoReply replies = new ConsoleAutoReply(Clock);
            MachineConsole con = new MachineConsole("con");
            replies.Add(con, "IEA101A", "R 00,CMD=02", always: false, 0, ConsoleAutoReplyLineEnd.CarriageReturn);

            Print(con, "IEA101A SPECIFY SYSTEM PARAMETERS FOR RELEASE 03.8 .VS2\r\n");
            Assert.That(con.PendingInputCount, Is.EqualTo(0), "nothing is typed from inside the console's own write");
            Assert.That(replies.Deliver(), Is.EqualTo(1));
            Assert.That(Typed(con), Is.EqualTo("R 00,CMD=02\r"));

            Print(con, "IEA101A SPECIFY SYSTEM PARAMETERS FOR RELEASE 03.8 .VS2\r\n");
            Assert.That(replies.Deliver(), Is.EqualTo(0), "a once-rule fires once");
            Assert.That(con.PendingInputCount, Is.EqualTo(0));
            ConsoleAutoReplyRule[] rules = replies.Snapshot();
            Assert.That(rules.Length, Is.EqualTo(1), "a fired once-rule stays listed");
            Assert.That(rules[0].FiredCount, Is.EqualTo(1));
            Assert.That(rules[0].Done, Is.True);
        }

        [Test]
        public void An_always_rule_types_its_reply_every_time_the_text_appears()
        {
            ConsoleAutoReply replies = new ConsoleAutoReply(Clock);
            MachineConsole con = new MachineConsole("con");
            replies.Add(con, "PASSWORD:", "secret", always: true, 0, ConsoleAutoReplyLineEnd.CarriageReturn);

            Print(con, "PASSWORD: ");
            Print(con, "WRONG\r\nPASSWORD: ");
            Assert.That(replies.PendingCount, Is.EqualTo(2));
            Assert.That(replies.Deliver(), Is.EqualTo(2));
            Assert.That(Typed(con), Is.EqualTo("secret\rsecret\r"));
            Assert.That(replies.Snapshot()[0].Done, Is.False);
        }

        [Test]
        public void Text_split_across_writes_and_after_a_false_start_still_matches()
        {
            ConsoleAutoReply replies = new ConsoleAutoReply(Clock);
            MachineConsole con = new MachineConsole("con");
            replies.Add(con, "IEA101A", string.Empty, always: false, 0, ConsoleAutoReplyLineEnd.CarriageReturn);

            // One byte at a time, the way a console printer emits, with "IE" before the real start.
            string text = "XIEIEA101A SPECIFY";
            for (int i = 0; i < text.Length; i++)
            {
                con.EmitByteToHost((byte)text[i]);
            }

            Assert.That(replies.Deliver(), Is.EqualTo(1));
            Assert.That(Typed(con), Is.EqualTo("\r"), "an empty reply types only the line end");
        }

        [Test]
        public void A_text_that_repeats_its_own_start_matches_after_a_near_miss()
        {
            ConsoleAutoReply replies = new ConsoleAutoReply(Clock);
            MachineConsole con = new MachineConsole("con");
            replies.Add(con, "ABAB!", "x", always: false, 0, ConsoleAutoReplyLineEnd.CarriageReturn);

            // "ABAB" then "A" breaks the first try, but its last "AB" is the start of the real one.
            Print(con, "ABA");
            Print(con, "BAB!");
            Assert.That(replies.Deliver(), Is.EqualTo(1));
            Assert.That(Typed(con), Is.EqualTo("x\r"));
        }

        [Test]
        public void Text_cut_between_two_bursts_matches()
        {
            ConsoleAutoReply replies = new ConsoleAutoReply(Clock);
            MachineConsole con = new MachineConsole("con");
            replies.Add(con, "ENTER USER NAME:", "SYSTEM", always: false, 0, ConsoleAutoReplyLineEnd.CarriageReturn);

            Print(con, "08.12.40 SINTRAN III - VSX/500 L\r\nENTER US");
            Assert.That(replies.PendingCount, Is.EqualTo(0));
            Print(con, "ER NAME: ");
            Assert.That(replies.Deliver(), Is.EqualTo(1));
            Assert.That(Typed(con), Is.EqualTo("SYSTEM\r"));
        }

        [Test]
        public void Two_consoles_each_answer_only_their_own_text()
        {
            ConsoleAutoReply replies = new ConsoleAutoReply(Clock);
            MachineConsole a = new MachineConsole("a");
            MachineConsole b = new MachineConsole("b");
            replies.Add(a, "LOGIN:", "alice", always: true, 0, ConsoleAutoReplyLineEnd.CarriageReturn);
            replies.Add(b, "LOGIN:", "bob", always: true, 0, ConsoleAutoReplyLineEnd.LineFeed);

            Print(b, "LOGIN:");
            Assert.That(replies.Deliver(), Is.EqualTo(1));
            Assert.That(Typed(a), Is.EqualTo(string.Empty), "console a printed nothing");
            Assert.That(Typed(b), Is.EqualTo("bob\n"));

            Print(a, "LOGIN:");
            Assert.That(replies.Deliver(), Is.EqualTo(1));
            Assert.That(Typed(a), Is.EqualTo("alice\r"));
            Assert.That(Typed(b), Is.EqualTo(string.Empty));
        }

        [Test]
        public void Remove_and_clear_take_rules_and_their_waiting_replies_away()
        {
            ConsoleAutoReply replies = new ConsoleAutoReply(Clock);
            MachineConsole con = new MachineConsole("con");
            ConsoleAutoReplyRule first = replies.Add(con, "A>", "dir", always: true, 0, ConsoleAutoReplyLineEnd.CarriageReturn);
            ConsoleAutoReplyRule second = replies.Add(con, "B>", "type", always: true, 0, ConsoleAutoReplyLineEnd.CarriageReturnLineFeed);
            Assert.That(second.Id, Is.EqualTo(first.Id + 1));
            Assert.That(replies.Count, Is.EqualTo(2));

            Print(con, "A>");
            Assert.That(replies.Remove(first.Id), Is.True);
            Assert.That(replies.PendingCount, Is.EqualTo(0), "the removed rule's reply is not typed");
            Assert.That(replies.Remove(first.Id), Is.False);
            Assert.That(replies.Deliver(), Is.EqualTo(0));

            Print(con, "A>B>");
            Assert.That(replies.Deliver(), Is.EqualTo(1));
            Assert.That(Typed(con), Is.EqualTo("type\r\n"));

            Assert.That(replies.Clear(), Is.EqualTo(1));
            Print(con, "B>");
            Assert.That(replies.Deliver(), Is.EqualTo(0));
            Assert.That(replies.Snapshot().Length, Is.EqualTo(0));
        }

        [Test]
        public void A_delayed_reply_waits_for_machine_time()
        {
            ConsoleAutoReply replies = new ConsoleAutoReply(Clock);
            MachineConsole con = new MachineConsole("con");
            replies.Add(con, "READY", "go", always: false, 4_000_000_000L, ConsoleAutoReplyLineEnd.CarriageReturn);

            _now = 1_000_000_000L;
            Print(con, "READY");
            _now = 4_999_999_999L;
            Assert.That(replies.Deliver(), Is.EqualTo(0), "one nanosecond short of the delay");
            _now = 5_000_000_000L;
            Assert.That(replies.Deliver(), Is.EqualTo(1));
            Assert.That(Typed(con), Is.EqualTo("go\r"));
        }

        [Test]
        public void A_delay_on_a_machine_without_a_clock_is_refused()
        {
            ConsoleAutoReply replies = new ConsoleAutoReply(() => ConsoleAutoReply.NoClock);
            MachineConsole con = new MachineConsole("con");
            ArgumentException? ex = Assert.Throws<ArgumentException>(() =>
                replies.Add(con, "READY", "go", always: false, 1_000_000L, ConsoleAutoReplyLineEnd.CarriageReturn));
            Assert.That(ex!.Message, Does.Contain("no machine-time clock"));
            Assert.That(replies.Count, Is.EqualTo(0));

            Assert.Throws<ArgumentException>(() => replies.Add(con, string.Empty, "go", always: false, 0, ConsoleAutoReplyLineEnd.CarriageReturn));
        }

        [Test]
        public void A_console_that_does_not_announce_its_output_is_refused()
        {
            ConsoleAutoReply replies = new ConsoleAutoReply(Clock);
            ArgumentException? ex = Assert.Throws<ArgumentException>(() =>
                replies.Add(new SilentConsole(), "X", "Y", always: false, 0, ConsoleAutoReplyLineEnd.CarriageReturn));
            Assert.That(ex!.Message, Does.Contain("cannot be watched"));
        }

        [Test]
        public void A_reply_the_full_input_queue_cannot_take_is_typed_at_a_later_drain()
        {
            ConsoleAutoReply replies = new ConsoleAutoReply(Clock);
            MachineConsole con = new MachineConsole("con", ConsoleKind.Teletype, null, bufferSize: 16);
            replies.Add(con, "?", "0123456789", always: false, 0, ConsoleAutoReplyLineEnd.CarriageReturn);

            Assert.That(con.TryWriteBytes(Encoding.ASCII.GetBytes("ABCDEFGH")), Is.True);
            Print(con, "?");
            Assert.That(replies.Deliver(), Is.EqualTo(0), "11 bytes do not fit beside 8 in a 16-byte queue");
            Assert.That(replies.PendingCount, Is.EqualTo(1), "kept for the next drain");

            Assert.That(Typed(con), Is.EqualTo("ABCDEFGH"), "the chip reads what was there");
            Assert.That(replies.Deliver(), Is.EqualTo(1));
            Assert.That(Typed(con), Is.EqualTo("0123456789\r"));
        }

        [Test]
        public void DrainConsoleInput_types_the_replies_of_the_machines_rules()
        {
            ConsoleMachine machine = new ConsoleMachine();
            machine.CharacterDevices.RegisterDevice(machine.Port);
            machine.AutoReplies.Add(machine.Port, "login:", "root", always: false, 0, ConsoleAutoReplyLineEnd.CarriageReturn);

            Print(machine.Port, "\r\nlogin: ");
            Assert.That(machine.Port.PendingInputCount, Is.EqualTo(0));
            machine.DrainConsoleInput();
            Assert.That(Typed(machine.Port), Is.EqualTo("root\r"));
        }

        [Test]
        public void A_machine_without_a_device_scheduler_has_no_clock_for_delays()
        {
            ConsoleMachine machine = new ConsoleMachine();
            Assert.Throws<ArgumentException>(() =>
                machine.AutoReplies.Add(machine.Port, "x", "y", always: false, 1_000L, ConsoleAutoReplyLineEnd.CarriageReturn));
        }

        // The fake clock.
        private long Clock() => _now;

        // The console prints a text (one burst).
        private static void Print(MachineConsole con, string text)
        {
            con.EmitBytesToHost(Encoding.ASCII.GetBytes(text));
        }

        // Everything typed into the console since the last call, read the way the chip reads it.
        private static string Typed(MachineConsole con)
        {
            StringBuilder sb = new StringBuilder();
            while (con.TryDequeueInput(out byte b))
            {
                sb.Append((char)b);
            }
            return sb.ToString();
        }

        // ── A console without the output announcement. ──
        private sealed class SilentConsole : IMachineConsole
        {
            public event ConsoleByteOutput? OnByteOutput { add { } remove { } }
            public event ConsoleBytesOutput? OnBytesOutput { add { } remove { } }
            public string Name => "silent";
            public ConsoleKind Kind => ConsoleKind.Serial;
            public int? BaudRate => null;
            public Encoding Encoding => Encoding.ASCII;
            public bool CanAcceptInput => true;
            public int PendingInputCount => 0;
            public int PendingOutputCount => 0;
            public bool TryWriteByte(byte b) => true;
            public bool TryWriteBytes(ReadOnlySpan<byte> data) => true;
        }

        // ── A MachineBase with one plain console. ──
        private sealed class ConsoleMachine : MachineBase, IConsoleHost
        {
            private readonly IMachineConsole[] _ports;

            public ConsoleMachine() : base(new MachineBaseTests.NullBus(), new MachineBaseTests.CountingCpu(new MachineBaseTests.NullBus()))
            {
                Port = new MachineConsole("tty0", ConsoleKind.Serial);
                _ports = new IMachineConsole[] { Port };
            }

            public MachineConsole Port { get; }

            public IMachineConsole PrimaryConsole => Port;

            public IReadOnlyList<IMachineConsole> Consoles => _ports;

            public override void Reset() { }

            public override long Run(int maxInstructions) => 0;
        }
    }
}
