//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Text;
using RetroCore.Hosting.Machines.Console;
using NUnit.Framework;

namespace RetroCore.Hosting.Machines.Tests
{
    /// <summary>
    /// The terminal chooser for script menus: the old RetroCore menu's keys (Emulated.Debugger
    /// Menu.cs) - a highlighted line moved with the arrows, a choice's own key taking it at once,
    /// Enter taking the highlighted line, Esc going back, a time limit that starts again on a key.
    /// </summary>
    [TestFixture]
    public sealed class TextConsolePrompterTests
    {
        private static readonly string[] s_options = new[] { "1. Boot SunOS", "2. PROM only", "Q. Quit" };

        private static readonly ConsoleKeyInfo s_up = new ConsoleKeyInfo('\0', ConsoleKey.UpArrow, false, false, false);
        private static readonly ConsoleKeyInfo s_down = new ConsoleKeyInfo('\0', ConsoleKey.DownArrow, false, false, false);
        private static readonly ConsoleKeyInfo s_enter = new ConsoleKeyInfo('\r', ConsoleKey.Enter, false, false, false);
        private static readonly ConsoleKeyInfo s_escape = new ConsoleKeyInfo('\u001b', ConsoleKey.Escape, false, false, false);

        [Test]
        public void The_menu_is_drawn_like_the_old_one_with_the_default_highlighted()
        {
            StringBuilder screen = new StringBuilder();
            TextConsolePrompter prompter = new TextConsolePrompter(new Keys(s_enter).Next, t => screen.Append(t));

            Assert.That(prompter.Choose("Start", s_options, 1, null), Is.EqualTo(1));
            string text = screen.ToString();
            Assert.That(text, Does.Contain("Start").And.Contain("=====").And.Contain("   1  Boot SunOS").And.Contain(" > 2  PROM only").And.Contain("   Q  Quit"));
        }

        [Test]
        public void Space_takes_a_value_line_and_does_nothing_on_another_line()
        {
            // The old menu (Emulated.Debugger/Menu.cs): Space stepped a value line and did nothing
            // on any other line. Line 2 here is a value line.
            bool[] cycling = new[] { false, true, false };
            ConsoleKeyInfo space = new ConsoleKeyInfo(' ', ConsoleKey.Spacebar, false, false, false);

            Assert.That(new TextConsolePrompter(new Keys(s_down, space).Next, _ => { }).ChooseWithValueLines("Start", s_options, cycling, 0, null), Is.EqualTo(1),
                "Space on the value line chooses it, so the script steps the value.");
            Assert.That(new TextConsolePrompter(new Keys(space, s_down, s_down, s_enter).Next, _ => { }).ChooseWithValueLines("Start", s_options, cycling, 0, null), Is.EqualTo(2),
                "Space on a plain line does nothing; the menu stays until Enter.");
        }

        [Test]
        public void A_choice_key_takes_that_choice_at_once_case_ignored()
        {
            Assert.That(new TextConsolePrompter(new Keys(Typed('2')).Next, _ => { }).Choose("Start", s_options, 0, null), Is.EqualTo(1));
            Assert.That(new TextConsolePrompter(new Keys(Typed('q')).Next, _ => { }).Choose("Start", s_options, 0, null), Is.EqualTo(2));
        }

        [Test]
        public void Arrows_move_the_highlight_wrapping_round_and_Enter_takes_it()
        {
            // Down from the first: the second. Up from the first: the last (wraps round).
            Assert.That(new TextConsolePrompter(new Keys(s_down, s_enter).Next, _ => { }).Choose("Start", s_options, 0, null), Is.EqualTo(1));
            Assert.That(new TextConsolePrompter(new Keys(s_up, s_enter).Next, _ => { }).Choose("Start", s_options, 0, null), Is.EqualTo(2));
            Assert.That(new TextConsolePrompter(new Keys(s_down, s_down, s_down, s_enter).Next, _ => { }).Choose("Start", s_options, 0, null), Is.EqualTo(0));
        }

        [Test]
        public void A_key_that_names_no_choice_does_nothing()
        {
            Assert.That(new TextConsolePrompter(new Keys(Typed('x'), s_enter).Next, _ => { }).Choose("Start", s_options, 1, null), Is.EqualTo(1));
        }

        [Test]
        public void Escape_goes_back()
        {
            Assert.That(new TextConsolePrompter(new Keys(s_escape).Next, _ => { }).Choose("Start", s_options, 0, null), Is.Null);
            Assert.That(new TextConsolePrompter(new Keys(new ConsoleKeyInfo('\b', ConsoleKey.Backspace, false, false, false)).Next, _ => { }).Choose("Start", s_options, 0, null), Is.Null);
        }

        [Test]
        public void Raw_VT100_arrow_bytes_from_a_pipe_or_telnet_move_the_highlight()
        {
            ConsoleKeyInfo esc = new ConsoleKeyInfo('\u001b', (ConsoleKey)0, false, false, false);
            Assert.That(new TextConsolePrompter(new Keys(esc, Typed('['), Typed('B'), s_enter).Next, _ => { }).Choose("Start", s_options, 0, null), Is.EqualTo(1));

            // A raw ESC with nothing after it is the Esc key: back.
            Assert.That(new TextConsolePrompter(new Keys(esc).Next, _ => { }).Choose("Start", s_options, 0, null), Is.Null);
        }

        [Test]
        [Timeout(10000)]
        public void Time_running_out_takes_the_highlighted_choice_and_the_countdown_is_shown()
        {
            StringBuilder screen = new StringBuilder();
            // The arrow moves the highlight to the last choice; then no key comes until the time runs out.
            Keys keys = new Keys(s_up) { WaitOutTheTime = true };
            TextConsolePrompter prompter = new TextConsolePrompter(keys.Next, t => screen.Append(t));

            Assert.That(prompter.Choose("Start", s_options, 0, TimeSpan.FromSeconds(1)), Is.EqualTo(2));
            Assert.That(screen.ToString(), Does.Contain("Timeout in 1s"));
        }

        [Test]
        public void No_more_input_with_a_time_limit_takes_the_highlighted_choice_at_once()
        {
            StringBuilder screen = new StringBuilder();
            TextConsolePrompter prompter = new TextConsolePrompter(_ => null, t => screen.Append(t));

            Assert.That(prompter.Choose("Start", s_options, 1, TimeSpan.FromSeconds(30)), Is.EqualTo(1));
            Assert.That(screen.ToString(), Does.Contain("no input: 2"));
        }

        [Test]
        public void No_more_input_without_a_time_limit_leaves_the_menu()
        {
            StringBuilder screen = new StringBuilder();
            TextConsolePrompter prompter = new TextConsolePrompter(_ => null, t => screen.Append(t));

            Assert.That(prompter.Choose("Start", s_options, 0, null), Is.Null);
            Assert.That(screen.ToString(), Does.Contain("menu left"));
        }

        [Test]
        public void Confirm_reads_a_typed_line()
        {
            Assert.That(new TextConsolePrompter(new Keys(Typed('n'), s_enter).Next, _ => { }).Confirm("Go?", true), Is.False);
            Assert.That(new TextConsolePrompter(new Keys(s_enter).Next, _ => { }).Confirm("Go?", true), Is.True);
        }

        /// <summary>
        /// Through the real no-window session: a menu asked from a command that Pump is running
        /// gets the key typed after it, not the machine or the command line.
        /// </summary>
        [Test]
        public void Through_the_session_a_menu_asked_inside_a_command_gets_the_next_key()
        {
            System.IO.StringWriter terminal = new System.IO.StringWriter();
            TextConsoleSession? session = null;
            int? chosen = -1;
            session = new TextConsoleSession(
                terminal,
                () => null,
                (c, ch) => { },
                line =>
                {
                    TextConsolePrompter prompter = new TextConsolePrompter(session!.WaitForKey, session!.WriteText);
                    chosen = prompter.Choose("Start", s_options, 0, TimeSpan.FromSeconds(5));
                },
                lines => { });
            session.OpenCommandLine();
            session.KeyPressed(new ConsoleKeyInfo('x', ConsoleKey.X, false, false, false));
            session.KeyPressed(new ConsoleKeyInfo('\r', ConsoleKey.Enter, false, false, false));
            // Typed after the command line's Enter: the menu's answer, not a new command.
            session.KeyPressed(new ConsoleKeyInfo('2', ConsoleKey.D2, false, false, false));

            session.Pump();

            Assert.That(chosen, Is.EqualTo(1));
            Assert.That(terminal.ToString(), Does.Contain("2  PROM only"));
        }

        private static ConsoleKeyInfo Typed(char c) => new ConsoleKeyInfo(c, (ConsoleKey)0, false, false, false);

        // Keys handed out one per wait; when they run out, either at once nothing (input ended) or,
        // with WaitOutTheTime, nothing after the whole wait given (a person not typing).
        private sealed class Keys
        {
            private readonly Queue<ConsoleKeyInfo> _keys = new Queue<ConsoleKeyInfo>();

            public Keys(params ConsoleKeyInfo[] typed)
            {
                for (int i = 0; i < typed.Length; i++) _keys.Enqueue(typed[i]);
            }

            public bool WaitOutTheTime { get; set; }

            public ConsoleKeyInfo? Next(TimeSpan? timeout)
            {
                if (_keys.Count > 0) return _keys.Dequeue();
                if (WaitOutTheTime && timeout.HasValue) System.Threading.Thread.Sleep(timeout.Value);
                return null;
            }
        }
    }
}
