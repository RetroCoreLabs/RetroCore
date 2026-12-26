//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using RetroCore.UI.TextOverlay;
using NUnit.Framework;
using SDL2;

namespace RetroCore.UI.Sdl2.Tests
{
    [TestFixture]
    public sealed class Sdl2OverlayStateTests
    {
        // After the HandleKey(int) → HandleKey(HostKey) refactor, tests
        // exercise the same surface the SDL host uses: translate the SDL
        // keycode through Sdl2KeyTranslation and feed the resulting
        // HostKey to the overlay.
        private static RetroCore.Abstractions.Input.HostKey Key(SDL.SDL_Keycode k)
            => Sdl2KeyTranslation.Translate(k);

        [Test]
        public void Overlay_Starts_Closed_By_Default()
        {
            Sdl2OverlayState s = new Sdl2OverlayState();

            Assert.That(s.IsOpen, Is.False);
            Assert.That(s.ToggleKey, Is.EqualTo(RetroCore.Abstractions.Input.HostKey.F12));
        }

        [Test]
        public void ToggleKey_Flips_IsOpen_And_Consumes_The_Key()
        {
            Sdl2OverlayState s = new Sdl2OverlayState();

            OverlayKeyResult r1 = s.HandleKey(Key(SDL.SDL_Keycode.SDLK_F12));
            Assert.That(r1, Is.EqualTo(OverlayKeyResult.ConsumedByOverlay));
            Assert.That(s.IsOpen, Is.True);

            OverlayKeyResult r2 = s.HandleKey(Key(SDL.SDL_Keycode.SDLK_F12));
            Assert.That(r2, Is.EqualTo(OverlayKeyResult.ConsumedByOverlay));
            Assert.That(s.IsOpen, Is.False);
        }

        [Test]
        public void Closing_Toggle_Clears_Editor_Buffer()
        {
            Sdl2OverlayState s = new Sdl2OverlayState();
            s.Open();
            s.Editor.InsertString("partial text");

            s.HandleKey(Key(SDL.SDL_Keycode.SDLK_F12));

            Assert.That(s.Editor.Text, Is.EqualTo(string.Empty),
                "Closing the overlay wipes any in-progress edit so it doesn't reappear next time");
        }

        [Test]
        public void Keys_Pass_To_Machine_When_Overlay_Is_Closed()
        {
            Sdl2OverlayState s = new Sdl2OverlayState();

            OverlayKeyResult r = s.HandleKey(Key(SDL.SDL_Keycode.SDLK_a));

            Assert.That(r, Is.EqualTo(OverlayKeyResult.PassToMachine));
        }

        [Test]
        public void TextInput_Passes_To_Machine_When_Overlay_Is_Closed()
        {
            Sdl2OverlayState s = new Sdl2OverlayState();

            OverlayKeyResult r = s.HandleTextInput("hello");

            Assert.That(r, Is.EqualTo(OverlayKeyResult.PassToMachine));
            Assert.That(s.Editor.Text, Is.EqualTo(string.Empty),
                "Text input must not leak into the editor when the overlay is closed");
        }

        [Test]
        public void TextInput_Inserts_Into_Editor_When_Overlay_Is_Open()
        {
            Sdl2OverlayState s = new Sdl2OverlayState();
            s.Open();

            s.HandleTextInput("hello");

            Assert.That(s.Editor.Text, Is.EqualTo("hello"));
            Assert.That(s.Editor.Caret, Is.EqualTo(5));
        }

        [Test]
        public void Enter_Submits_Line_And_Fires_Event()
        {
            Sdl2OverlayState s = new Sdl2OverlayState();
            s.Open();
            s.Editor.InsertString("machine.list");

            List<string> submitted = new List<string>();
            s.OnLineSubmitted += line => submitted.Add(line);

            OverlayKeyResult r = s.HandleKey(Key(SDL.SDL_Keycode.SDLK_RETURN));

            Assert.That(r, Is.EqualTo(OverlayKeyResult.ConsumedByOverlay));
            Assert.That(submitted, Is.EquivalentTo(new[] { "machine.list" }));
            Assert.That(s.Editor.Text, Is.EqualTo(string.Empty),
                "Submit clears the editor so the next line starts fresh");
        }

        [Test]
        public void Backspace_Removes_Last_Char()
        {
            Sdl2OverlayState s = new Sdl2OverlayState();
            s.Open();
            s.HandleTextInput("hello");

            s.HandleKey(Key(SDL.SDL_Keycode.SDLK_BACKSPACE));

            Assert.That(s.Editor.Text, Is.EqualTo("hell"));
        }

        [Test]
        public void ArrowKeys_Move_Caret_Without_Modifying_Buffer()
        {
            Sdl2OverlayState s = new Sdl2OverlayState();
            s.Open();
            s.HandleTextInput("ab");   // caret at 2

            s.HandleKey(Key(SDL.SDL_Keycode.SDLK_LEFT));
            Assert.That(s.Editor.Caret, Is.EqualTo(1));
            s.HandleKey(Key(SDL.SDL_Keycode.SDLK_LEFT));
            Assert.That(s.Editor.Caret, Is.EqualTo(0));
            s.HandleKey(Key(SDL.SDL_Keycode.SDLK_HOME));
            Assert.That(s.Editor.Caret, Is.EqualTo(0));
            s.HandleKey(Key(SDL.SDL_Keycode.SDLK_END));
            Assert.That(s.Editor.Caret, Is.EqualTo(2));
            Assert.That(s.Editor.Text, Is.EqualTo("ab"));
        }

        [Test]
        public void Up_Arrow_Walks_History_Backward()
        {
            Sdl2OverlayState s = new Sdl2OverlayState();
            s.Open();

            s.Editor.InsertString("first");
            s.HandleKey(Key(SDL.SDL_Keycode.SDLK_RETURN));
            s.Editor.InsertString("second");
            s.HandleKey(Key(SDL.SDL_Keycode.SDLK_RETURN));
            s.Editor.InsertString("third");
            s.HandleKey(Key(SDL.SDL_Keycode.SDLK_RETURN));

            s.HandleKey(Key(SDL.SDL_Keycode.SDLK_UP));
            Assert.That(s.Editor.Text, Is.EqualTo("third"));
            s.HandleKey(Key(SDL.SDL_Keycode.SDLK_UP));
            Assert.That(s.Editor.Text, Is.EqualTo("second"));
            s.HandleKey(Key(SDL.SDL_Keycode.SDLK_UP));
            Assert.That(s.Editor.Text, Is.EqualTo("first"));
        }

        [Test]
        public void Down_Arrow_Returns_To_Prompt_When_Past_Newest()
        {
            Sdl2OverlayState s = new Sdl2OverlayState();
            s.Open();

            s.Editor.InsertString("only");
            s.HandleKey(Key(SDL.SDL_Keycode.SDLK_RETURN));

            s.HandleKey(Key(SDL.SDL_Keycode.SDLK_UP));
            Assert.That(s.Editor.Text, Is.EqualTo("only"));
            s.HandleKey(Key(SDL.SDL_Keycode.SDLK_DOWN));
            Assert.That(s.Editor.Text, Is.EqualTo(string.Empty),
                "Down past the newest entry clears the editor line");
        }

        [Test]
        public void History_Skips_Consecutive_Duplicates_On_Submit()
        {
            Sdl2OverlayState s = new Sdl2OverlayState();
            s.Open();

            s.Editor.InsertString("help");
            s.HandleKey(Key(SDL.SDL_Keycode.SDLK_RETURN));
            s.Editor.InsertString("help");
            s.HandleKey(Key(SDL.SDL_Keycode.SDLK_RETURN));

            Assert.That(s.History.Count, Is.EqualTo(1));
        }

        [Test]
        public void ScrollOffset_Starts_At_Tail()
        {
            Sdl2OverlayState s = new Sdl2OverlayState();
            Assert.That(s.ScrollOffset, Is.EqualTo(0));
        }

        [Test]
        public void ScrollUp_Clamps_At_Scrollback_Count()
        {
            Sdl2OverlayState s = new Sdl2OverlayState(scrollbackCapacity: 10);
            for (int i = 0; i < 5; i++) s.Scrollback.Append("line " + i, ScrollbackLineKind.CommandOutput);

            s.ScrollUp(100);

            Assert.That(s.ScrollOffset, Is.EqualTo(4),
                "max offset = Count - 1 so the oldest line still anchors the view");
        }

        [Test]
        public void ScrollDown_Clamps_At_Tail()
        {
            Sdl2OverlayState s = new Sdl2OverlayState(scrollbackCapacity: 10);
            for (int i = 0; i < 5; i++) s.Scrollback.Append("line " + i, ScrollbackLineKind.CommandOutput);
            s.ScrollUp(3);

            s.ScrollDown(100);

            Assert.That(s.ScrollOffset, Is.EqualTo(0));
        }

        [Test]
        public void Enter_Snaps_ScrollOffset_Back_To_Bottom()
        {
            Sdl2OverlayState s = new Sdl2OverlayState(scrollbackCapacity: 10);
            for (int i = 0; i < 8; i++) s.Scrollback.Append("line " + i, ScrollbackLineKind.CommandOutput);
            s.Open();
            s.ScrollUp(5);
            Assume.That(s.ScrollOffset, Is.EqualTo(5));

            s.Editor.InsertString("cmd");
            s.HandleKey(Key(SDL.SDL_Keycode.SDLK_RETURN));

            Assert.That(s.ScrollOffset, Is.EqualTo(0),
                "Submitting a line snaps the viewport to the newest output");
        }

        [Test]
        public void Close_Resets_ScrollOffset()
        {
            Sdl2OverlayState s = new Sdl2OverlayState(scrollbackCapacity: 10);
            for (int i = 0; i < 5; i++) s.Scrollback.Append("line " + i, ScrollbackLineKind.CommandOutput);
            s.Open();
            s.ScrollUp(3);

            s.Close();

            Assert.That(s.ScrollOffset, Is.EqualTo(0));
        }

        [Test]
        public void Escape_Clears_Editor()
        {
            Sdl2OverlayState s = new Sdl2OverlayState();
            s.Open();
            s.HandleTextInput("mistake");

            s.HandleKey(Key(SDL.SDL_Keycode.SDLK_ESCAPE));

            Assert.That(s.Editor.Text, Is.EqualTo(string.Empty));
        }

        [Test]
        public void Tab_With_Completer_Extends_To_Common_Prefix()
        {
            bool completerInvoked = false;
            OverlayCompleter completer = (text, caret) =>
            {
                completerInvoked = true;
                return new[] { "machine.list", "machine.info", "machine.start" };
            };

            Sdl2OverlayState s = new Sdl2OverlayState(500, completer);
            s.Open();
            s.HandleTextInput("mac");

            s.HandleKey(Key(SDL.SDL_Keycode.SDLK_TAB));

            Assert.That(completerInvoked, Is.True);
            Assert.That(s.Editor.Text, Is.EqualTo("machine."),
                "Tab should extend to the longest common prefix");
        }

        [Test]
        public void Tab_With_Ambiguous_Candidates_Records_ShowList_For_Renderer()
        {
            OverlayCompleter completer = (_, _) => new[] { "machine.list", "machine.info" };

            Sdl2OverlayState s = new Sdl2OverlayState(500, completer);
            s.Open();
            s.HandleTextInput("machine.");

            s.HandleKey(Key(SDL.SDL_Keycode.SDLK_TAB));

            Assert.That(s.LastCompletion.Kind, Is.EqualTo(CompletionActionKind.ShowList));
            Assert.That(s.LastCompletion.Candidates.Count, Is.EqualTo(2));
        }

        [Test]
        public void Tab_Without_Completer_Is_Noop()
        {
            Sdl2OverlayState s = new Sdl2OverlayState();
            s.Open();
            s.HandleTextInput("machine.");

            Assert.DoesNotThrow(() => s.HandleKey(Key(SDL.SDL_Keycode.SDLK_TAB)));
            Assert.That(s.Editor.Text, Is.EqualTo("machine."));
        }

        [Test]
        public void FKeys_PassThrough_To_Machine_Even_When_Overlay_Open()
        {
            // F-keys are machine-bound (Sun L1-A abort on F11, debugger
            // panels on others). When the overlay is open the user typing
            // F11 is unambiguously addressing the guest, not the line
            // editor -- no F-key inserts text or edits the line. Locks in
            // the fix for "F11 felt the same as F12" / can't Stop-A while
            // the CLI is up.
            Sdl2OverlayState s = new Sdl2OverlayState();
            s.Open();
            Assert.That(s.IsOpen, Is.True);

            // F11 (Sun L1) -- the canonical motivating case.
            OverlayKeyResult r11 = s.HandleKey(Key(SDL.SDL_Keycode.SDLK_F11));
            Assert.That(r11, Is.EqualTo(OverlayKeyResult.PassToMachine),
                "F11 must reach the guest so Sun-3 Stop-A still aborts.");
            Assert.That(s.IsOpen, Is.True, "F11 must not close the overlay.");

            // F1..F10 also pass through (used by other machines).
            for (SDL.SDL_Keycode k = SDL.SDL_Keycode.SDLK_F1; k <= SDL.SDL_Keycode.SDLK_F10; k++)
            {
                OverlayKeyResult r = s.HandleKey(Key(k));
                Assert.That(r, Is.EqualTo(OverlayKeyResult.PassToMachine),
                    $"{k} must pass through to the machine while overlay is open.");
            }

            // The configured ToggleKey (F12 by default) is still consumed,
            // not passed through -- it owns the overlay's open/close.
            OverlayKeyResult r12 = s.HandleKey(Key(SDL.SDL_Keycode.SDLK_F12));
            Assert.That(r12, Is.EqualTo(OverlayKeyResult.ConsumedByOverlay),
                "ToggleKey (F12) is owned by the overlay, not passed through.");
            Assert.That(s.IsOpen, Is.False, "F12 closes the overlay as before.");
        }

        [Test]
        public void Configurable_Toggle_Key_Works()
        {
            Sdl2OverlayState s = new Sdl2OverlayState
            {
                ToggleKey = RetroCore.Abstractions.Input.HostKey.F1,
            };

            s.HandleKey(Key(SDL.SDL_Keycode.SDLK_F12));
            Assert.That(s.IsOpen, Is.False, "Default F12 should not toggle when remapped");

            s.HandleKey(Key(SDL.SDL_Keycode.SDLK_F1));
            Assert.That(s.IsOpen, Is.True);
        }

        [Test]
        public void Close_Method_Resets_State()
        {
            Sdl2OverlayState s = new Sdl2OverlayState();
            s.Open();
            s.Editor.InsertString("partial");

            s.Close();

            Assert.That(s.IsOpen, Is.False);
            Assert.That(s.Editor.Text, Is.EqualTo(string.Empty));
            Assert.That(s.LastCompletion.Kind, Is.EqualTo(CompletionActionKind.None));
        }
    }
}
