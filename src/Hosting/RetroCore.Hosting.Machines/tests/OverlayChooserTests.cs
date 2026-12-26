//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using RetroCore.Hosting.Machines.Console;
using RetroCore.Abstractions.Input;
using NUnit.Framework;

namespace RetroCore.Hosting.Machines.Tests
{
    /// <summary>
    /// The window's script menu: asked from a script's own thread, drawn in the command line's
    /// text and answered key by key as the old RetroCore menu was (arrows, a choice's key, Enter).
    /// </summary>
    [TestFixture]
    public sealed class OverlayChooserTests
    {
        private static readonly string[] s_options = new[] { "1. First thing", "2. Second thing" };

        [Test]
        [Timeout(10000)]
        public void Arrow_down_then_Enter_takes_the_second_choice_and_the_menu_is_drawn_again_in_place()
        {
            Lines text = new Lines();
            int opened = 0;
            OverlayChooser chooser = new OverlayChooser(() => Interlocked.Increment(ref opened), text.Add, text.Replace);

            Task<int?> asked = Task.Run(() => chooser.Prompter.Choose("Pick", s_options, 0, null));
            WaitForTheMenu(chooser);
            Assert.That(text.Count(" > 1  First thing"), Is.EqualTo(1), "the default is highlighted first");
            Assert.That(text.Highlighted(), Is.EqualTo(" > 1  First thing"), "and drawn in reverse");

            Assert.That(chooser.TryKey(HostKey.Down), Is.True);
            WaitForTheMenu(chooser);
            Assert.That(chooser.TryKey(HostKey.Return), Is.True);

            Assert.That(asked.Result, Is.EqualTo(1));
            Assert.That(opened, Is.GreaterThan(0), "the command line is opened for the menu");
            Assert.That(text.Count("Second thing"), Is.EqualTo(1), "drawn again over its own lines, not added below");
            Assert.That(text.Count(" > 2  Second thing"), Is.EqualTo(1));
            Assert.That(text.Highlighted(), Is.EqualTo(" > 2  Second thing"), "the reverse moved with the highlight");
            Assert.That(text.Count("First thing"), Is.EqualTo(1));
            Assert.That(text.Count("Esc = back"), Is.EqualTo(1), "the bottom line is drawn over too, not added again");
            Assert.That(text.Count("===="), Is.EqualTo(1), "the title underline (one = per letter of Pick) stays as it is");
        }

        [Test]
        [Timeout(10000)]
        public void A_choice_key_typed_takes_it_at_once()
        {
            Lines text = new Lines();
            OverlayChooser chooser = new OverlayChooser(() => { }, text.Add, text.Replace);

            Task<int?> asked = Task.Run(() => chooser.Prompter.Choose("Pick", s_options, 0, null));
            WaitForTheMenu(chooser);
            Assert.That(chooser.TryText("2"), Is.True);

            Assert.That(asked.Result, Is.EqualTo(1));
        }

        [Test]
        public void Keys_with_no_question_waiting_are_left_for_the_command_line()
        {
            OverlayChooser chooser = new OverlayChooser(() => { }, (t, h) => { }, (n, t, h) => { });
            Assert.That(chooser.TryKey(HostKey.Down), Is.False);
            Assert.That(chooser.TryText("m"), Is.False);
        }

        // The script's thread waits for a key once the menu is drawn: poll for that (with the
        // test's time limit), never sleep a fixed time.
        private static void WaitForTheMenu(OverlayChooser chooser)
        {
            while (!chooser.Waiting) Thread.Sleep(1);
        }

        private sealed class Lines
        {
            private readonly List<string> _lines = new List<string>();

            private readonly List<bool> _reverse = new List<bool>();

            public void Add(string line, bool highlighted)
            {
                lock (_lines)
                {
                    _lines.Add(line);
                    _reverse.Add(highlighted);
                }
            }

            public void Replace(int linesFromEnd, string line, bool highlighted)
            {
                lock (_lines)
                {
                    _lines[_lines.Count - 1 - linesFromEnd] = line;
                    _reverse[_reverse.Count - 1 - linesFromEnd] = highlighted;
                }
            }

            // The one line marked to be drawn in reverse, or null.
            public string? Highlighted()
            {
                lock (_lines)
                {
                    string? found = null;
                    for (int i = 0; i < _lines.Count; i++)
                    {
                        if (!_reverse[i]) continue;
                        if (found != null) return "more than one: " + found + " / " + _lines[i];
                        found = _lines[i];
                    }

                    return found;
                }
            }

            public int Count(string part)
            {
                lock (_lines)
                {
                    int n = 0;
                    for (int i = 0; i < _lines.Count; i++)
                    {
                        if (_lines[i].Contains(part)) n++;
                    }

                    return n;
                }
            }
        }
    }
}
