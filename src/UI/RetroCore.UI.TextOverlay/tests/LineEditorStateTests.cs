//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using NUnit.Framework;

namespace RetroCore.UI.TextOverlay.Tests
{
    [TestFixture]
    public sealed class LineEditorStateTests
    {
        [Test]
        public void Empty_Editor_Has_Blank_Text_And_Zero_Caret()
        {
            LineEditorState e = new LineEditorState();

            Assert.That(e.Text, Is.EqualTo(string.Empty));
            Assert.That(e.Caret, Is.EqualTo(0));
            Assert.That(e.Length, Is.EqualTo(0));
        }

        [Test]
        public void InsertChar_Advances_Caret()
        {
            LineEditorState e = new LineEditorState();

            e.InsertChar('h');
            e.InsertChar('i');

            Assert.That(e.Text, Is.EqualTo("hi"));
            Assert.That(e.Caret, Is.EqualTo(2));
        }

        [Test]
        public void InsertString_Advances_Caret_By_String_Length()
        {
            LineEditorState e = new LineEditorState();
            e.InsertString("hello");
            Assert.That(e.Caret, Is.EqualTo(5));
            Assert.That(e.Text, Is.EqualTo("hello"));
        }

        [Test]
        public void InsertString_Null_Is_Noop()
        {
            LineEditorState e = new LineEditorState();
            e.InsertString(null!);
            Assert.That(e.Text, Is.EqualTo(string.Empty));
            Assert.That(e.Caret, Is.EqualTo(0));
        }

        [Test]
        public void Backspace_At_Column_Zero_Is_Noop()
        {
            LineEditorState e = new LineEditorState();
            e.Backspace();
            Assert.That(e.Text, Is.EqualTo(string.Empty));
            Assert.That(e.Caret, Is.EqualTo(0));
        }

        [Test]
        public void Backspace_Removes_Char_Before_Caret()
        {
            LineEditorState e = new LineEditorState();
            e.InsertString("abc");
            e.Backspace();
            Assert.That(e.Text, Is.EqualTo("ab"));
            Assert.That(e.Caret, Is.EqualTo(2));
        }

        [Test]
        public void Backspace_In_Middle_Removes_Correct_Char()
        {
            LineEditorState e = new LineEditorState();
            e.InsertString("hello");
            e.Home();
            e.MoveRight();
            e.MoveRight();   // caret at 2, between 'e' and 'l'
            e.Backspace();
            Assert.That(e.Text, Is.EqualTo("hllo"));
            Assert.That(e.Caret, Is.EqualTo(1));
        }

        [Test]
        public void Delete_At_End_Is_Noop()
        {
            LineEditorState e = new LineEditorState();
            e.InsertString("abc");
            e.Delete();   // caret already at end
            Assert.That(e.Text, Is.EqualTo("abc"));
        }

        [Test]
        public void Delete_Removes_Char_At_Caret()
        {
            LineEditorState e = new LineEditorState();
            e.InsertString("hello");
            e.Home();
            e.MoveRight();   // caret at 1
            e.Delete();
            Assert.That(e.Text, Is.EqualTo("hllo"));
            Assert.That(e.Caret, Is.EqualTo(1));
        }

        [Test]
        public void MoveLeft_And_MoveRight_Clamp_To_Range()
        {
            LineEditorState e = new LineEditorState();
            e.InsertString("abc");

            e.MoveRight();   // clamp at end
            Assert.That(e.Caret, Is.EqualTo(3));

            e.Home();
            e.MoveLeft();    // clamp at start
            Assert.That(e.Caret, Is.EqualTo(0));
        }

        [Test]
        public void Home_And_End_Jump_To_Ends()
        {
            LineEditorState e = new LineEditorState();
            e.InsertString("hello");

            e.Home();
            Assert.That(e.Caret, Is.EqualTo(0));
            e.End();
            Assert.That(e.Caret, Is.EqualTo(5));
        }

        [Test]
        public void Clear_Resets_Everything()
        {
            LineEditorState e = new LineEditorState();
            e.InsertString("abc");
            e.Clear();
            Assert.That(e.Text, Is.EqualTo(string.Empty));
            Assert.That(e.Caret, Is.EqualTo(0));
        }

        [Test]
        public void ReplaceLine_Replaces_And_Moves_Caret_To_End()
        {
            LineEditorState e = new LineEditorState();
            e.InsertString("old");
            e.Home();
            e.ReplaceLine("new-history-entry");
            Assert.That(e.Text, Is.EqualTo("new-history-entry"));
            Assert.That(e.Caret, Is.EqualTo("new-history-entry".Length));
        }

        [Test]
        public void ReplaceLine_Null_Clears_Buffer()
        {
            LineEditorState e = new LineEditorState();
            e.InsertString("text");
            e.ReplaceLine(null);
            Assert.That(e.Text, Is.EqualTo(string.Empty));
            Assert.That(e.Caret, Is.EqualTo(0));
        }

        [Test]
        public void Submit_Returns_Text_And_Resets_Editor()
        {
            LineEditorState e = new LineEditorState();
            e.InsertString("do stuff");

            string submitted = e.Submit();

            Assert.That(submitted, Is.EqualTo("do stuff"));
            Assert.That(e.Text, Is.EqualTo(string.Empty));
            Assert.That(e.Caret, Is.EqualTo(0));
        }

        // ── TryComplete ───────────────────────────────────────────────────

        [Test]
        public void TryComplete_Empty_Candidates_Returns_None()
        {
            LineEditorState e = new LineEditorState();
            e.InsertString("anything");

            CompletionAction action = e.TryComplete((_, _) => Array.Empty<string>());

            Assert.That(action.Kind, Is.EqualTo(CompletionActionKind.None));
        }

        [Test]
        public void TryComplete_Single_Candidate_Replaces_In_Place()
        {
            LineEditorState e = new LineEditorState();
            e.InsertString("ec");

            CompletionAction action = e.TryComplete((_, _) => new[] { "echo" });

            Assert.That(action.Kind, Is.EqualTo(CompletionActionKind.Replaced));
            Assert.That(e.Text, Is.EqualTo("echo"));
            Assert.That(e.Caret, Is.EqualTo(4));
        }

        [Test]
        public void TryComplete_Extends_To_Longest_Common_Prefix()
        {
            LineEditorState e = new LineEditorState();
            e.InsertString("mach");

            CompletionAction action = e.TryComplete((_, _) => new[]
            {
                "machine.list",
                "machine.info",
                "machine.start",
            });

            // LCP is "machine." (8 chars) — longer than "mach" (4) so we extend.
            Assert.That(action.Kind, Is.EqualTo(CompletionActionKind.Replaced));
            Assert.That(e.Text, Is.EqualTo("machine."));
            Assert.That(e.Caret, Is.EqualTo(8));
        }

        [Test]
        public void TryComplete_Ambiguous_Returns_ShowList_Without_Changing_Buffer()
        {
            LineEditorState e = new LineEditorState();
            e.InsertString("machine.");

            string[] items = new[] { "machine.list", "machine.info", "machine.start" };
            CompletionAction action = e.TryComplete((_, _) => items);

            Assert.That(action.Kind, Is.EqualTo(CompletionActionKind.ShowList));
            Assert.That(action.Candidates, Is.EquivalentTo(items));
            Assert.That(e.Text, Is.EqualTo("machine."), "Buffer unchanged when the list is ambiguous");
            Assert.That(e.Caret, Is.EqualTo(8));
        }

        [Test]
        public void TryComplete_Completes_Only_The_Token_Under_Caret()
        {
            // Completion applies to the word at the caret — leading tokens stay intact.
            LineEditorState e = new LineEditorState();
            e.InsertString("machine.info cpm");   // caret at end

            CompletionAction action = e.TryComplete((text, caret) =>
            {
                // Verify the completer gets the full text + caret, not a pre-extracted slice.
                Assert.That(text, Is.EqualTo("machine.info cpm"));
                Assert.That(caret, Is.EqualTo(16));
                return new[] { "cpm80" };
            });

            Assert.That(action.Kind, Is.EqualTo(CompletionActionKind.Replaced));
            Assert.That(e.Text, Is.EqualTo("machine.info cpm80"));
            Assert.That(e.Caret, Is.EqualTo(18));
        }

        [Test]
        public void TryComplete_Respects_Tab_As_Word_Break()
        {
            LineEditorState e = new LineEditorState();
            e.InsertString("foo\tba");

            CompletionAction action = e.TryComplete((_, _) => new[] { "bar" });

            Assert.That(e.Text, Is.EqualTo("foo\tbar"));
        }

        [Test]
        public void TryComplete_Null_Completer_Throws()
        {
            LineEditorState e = new LineEditorState();
            Assert.Throws<ArgumentNullException>(() => e.TryComplete(null!));
        }

        [Test]
        public void TryComplete_LCP_Uses_CaseInsensitive_Match()
        {
            // "MACHine.list" and "machine.info" still share "machine." under
            // case-insensitive comparison — matches the existing ConsoleLineReader
            // behaviour.
            LineEditorState e = new LineEditorState();
            e.InsertString("mac");

            CompletionAction action = e.TryComplete((_, _) => new[] { "MACHine.list", "machine.info" });

            Assert.That(action.Kind, Is.EqualTo(CompletionActionKind.Replaced));
            Assert.That(e.Text.ToLowerInvariant(), Does.StartWith("machine."),
                "Case-insensitive LCP should extend through the shared 'machine.' prefix");
        }
    }
}
