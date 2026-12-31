//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.UI.TextOverlay;
using RetroCore.Abstractions.Input;

namespace RetroCore.UI.Sdl3
{
    /// <summary>
    /// Delegate raised by <see cref="Sdl3OverlayState"/> when the user
    /// presses Enter in overlay mode. The runner subscribes and forwards
    /// <paramref name="line"/> to <c>ICommandDispatcher.InvokeText</c>.
    /// </summary>
    /// <param name="line">The submitted line (empty lines are still delivered for uniformity).</param>
    public delegate void OverlayLineSubmitted(string line);

    /// <summary>
    /// Result of <see cref="Sdl3OverlayState.HandleKey"/>. The runner uses
    /// this to decide whether to forward the original SDL key to the machine.
    /// </summary>
    public enum OverlayKeyResult
    {
        /// <summary>The overlay is closed and is not interested in this key — runner should pass it to the machine.</summary>
        PassToMachine = 0,

        /// <summary>The overlay consumed the key (either to edit the line or to toggle) — runner must NOT forward it.</summary>
        ConsumedByOverlay = 1,
    }

    /// <summary>
    /// Composes a <see cref="ScrollbackBuffer"/> with a <see cref="LineEditorState"/>
    /// and exposes an F12-style toggle so the runner can feed SDL key events
    /// through a single entry point. When <see cref="IsOpen"/> is
    /// <see langword="false"/>, all non-toggle keys pass through to the
    /// machine; when <see langword="true"/>, they route into the line editor.
    /// </summary>
    /// <remarks>
    /// <para>
    /// This class is "stateful logic" — it does no rendering and no actual SDL
    /// event pumping. The runner owns <c>SDL_PollEvent</c>, calls
    /// <see cref="HandleKey"/> for key-downs and <see cref="HandleTextInput"/>
    /// for text-input events, renders <see cref="Scrollback"/> and
    /// <see cref="Editor"/> however it wants, and listens to
    /// <see cref="OnLineSubmitted"/>.
    /// </para>
    /// <para>
    /// Completion is wired via the optional constructor parameter; when
    /// supplied, Tab triggers <see cref="LineEditorState.TryComplete"/>
    /// against it and the result is handed back through
    /// <see cref="LastCompletion"/> so the renderer can draw the candidate
    /// list if needed.
    /// </para>
    /// </remarks>
    public sealed class Sdl3OverlayState
    {
        /// <summary>Default <see cref="HostKey"/> the overlay toggles on. F12 — safer than backquote across keyboard layouts.</summary>
        public const HostKey DefaultToggleKey = HostKey.F12;

        private readonly OverlayCompleter? _completer;

        /// <summary>Construct a fresh overlay state.</summary>
        /// <param name="scrollbackCapacity">How many lines the scrollback retains (default 500).</param>
        /// <param name="completer">Optional tab-completion callback. When <see langword="null"/>, Tab is a no-op.</param>
        /// <param name="historyCapacity">How many submitted lines the history retains (default 200).</param>
        public Sdl3OverlayState(int scrollbackCapacity = 500, OverlayCompleter? completer = null, int historyCapacity = 200)
        {
            Scrollback = new ScrollbackBuffer(scrollbackCapacity);
            Editor = new LineEditorState();
            History = new CommandHistoryBuffer(historyCapacity);
            _completer = completer;
        }

        /// <summary>Scrollback buffer — pair with <c>Sdl3ScrollbackSink</c> so command output lands here.</summary>
        public ScrollbackBuffer Scrollback { get; }

        /// <summary>Line editor state — expose to the renderer.</summary>
        public LineEditorState Editor { get; }

        /// <summary>Command history buffer — Up/Down navigate, Enter appends.</summary>
        public CommandHistoryBuffer History { get; }

        /// <summary><see langword="true"/> when the overlay is accepting input. Toggled by the key whose code is <see cref="ToggleKey"/>.</summary>
        public bool IsOpen { get; private set; }

        /// <summary><see cref="HostKey"/> that toggles the overlay. Defaults to <see cref="DefaultToggleKey"/> (F12).</summary>
        public HostKey ToggleKey { get; set; } = DefaultToggleKey;

        /// <summary>
        /// How many scrollback lines the viewport is scrolled back from the
        /// newest. <c>0</c> means the tail (newest lines) is shown. The
        /// renderer subtracts this from its normal tail-anchored layout to
        /// display older lines.
        /// </summary>
        public int ScrollOffset { get; private set; }

        /// <summary>
        /// Result of the last Tab completion. <see cref="CompletionActionKind.None"/>
        /// when no completion has been attempted or when the last attempt
        /// returned no candidates. <see cref="CompletionActionKind.ShowList"/>
        /// tells the renderer to draw the candidate list.
        /// </summary>
        public CompletionAction LastCompletion { get; private set; } = CompletionAction.NoneResult;

        /// <summary>Raised when the user presses Enter in overlay mode.</summary>
        public event OverlayLineSubmitted? OnLineSubmitted;

        /// <summary>
        /// Scroll the viewport UP (toward older lines) by <paramref name="lines"/>.
        /// Clamped to the scrollback count — never scrolls past the oldest
        /// retained line.
        /// </summary>
        /// <param name="lines">Number of lines to scroll. Must be at least 0.</param>
        public void ScrollUp(int lines)
        {
            if (lines <= 0) return;
            int max = Scrollback.Count > 0 ? Scrollback.Count - 1 : 0;
            int next = ScrollOffset + lines;
            if (next > max) next = max;
            ScrollOffset = next;
        }

        /// <summary>
        /// Scroll the viewport DOWN (toward the newest line) by
        /// <paramref name="lines"/>. Clamped at 0 (tail).
        /// </summary>
        /// <param name="lines">Number of lines to scroll. Must be at least 0.</param>
        public void ScrollDown(int lines)
        {
            if (lines <= 0) return;
            int next = ScrollOffset - lines;
            if (next < 0) next = 0;
            ScrollOffset = next;
        }

        /// <summary>Jump the viewport straight to the tail.</summary>
        public void ScrollToBottom() { ScrollOffset = 0; }

        /// <summary>Force-close the overlay (e.g. on machine shutdown).</summary>
        public void Close()
        {
            IsOpen = false;
            Editor.Clear();
            History.ResetCursor();
            ScrollOffset = 0;
            LastCompletion = CompletionAction.NoneResult;
        }

        /// <summary>Force-open the overlay (used for <c>--cli-on-start</c> runners).</summary>
        public void Open()
        {
            IsOpen = true;
        }

        /// <summary>
        /// Route a key-down event. Returns <see cref="OverlayKeyResult.ConsumedByOverlay"/>
        /// when the key was handled here (either to toggle the overlay or
        /// to edit the line) and the host must NOT forward it to the
        /// attached machine.
        /// </summary>
        /// <param name="key">Generic <see cref="HostKey"/>. The host translates its native key event (SDL_Keycode, Avalonia.Input.Key, etc.) before calling.</param>
        /// <returns>Whether the overlay consumed the key.</returns>
        public OverlayKeyResult HandleKey(HostKey key)
        {
            if (key == ToggleKey)
            {
                IsOpen = !IsOpen;
                if (!IsOpen)
                {
                    Editor.Clear();
                    LastCompletion = CompletionAction.NoneResult;
                }
                return OverlayKeyResult.ConsumedByOverlay;
            }

            if (!IsOpen) return OverlayKeyResult.PassToMachine;

            switch (key)
            {
                case HostKey.Return:
                case HostKey.NumPadEnter:
                {
                    string line = Editor.Submit();
                    LastCompletion = CompletionAction.NoneResult;
                    History.Append(line);
                    History.ResetCursor();
                    // Snap the view back to the newest lines so the user
                    // sees their command + its output immediately.
                    ScrollOffset = 0;
                    OverlayLineSubmitted? h = OnLineSubmitted;
                    if (h != null) h(line);
                    return OverlayKeyResult.ConsumedByOverlay;
                }

                case HostKey.Up:
                    Editor.ReplaceLine(History.Up());
                    LastCompletion = CompletionAction.NoneResult;
                    return OverlayKeyResult.ConsumedByOverlay;

                case HostKey.Down:
                    Editor.ReplaceLine(History.Down());
                    LastCompletion = CompletionAction.NoneResult;
                    return OverlayKeyResult.ConsumedByOverlay;

                case HostKey.Back:
                    Editor.Backspace();
                    LastCompletion = CompletionAction.NoneResult;
                    return OverlayKeyResult.ConsumedByOverlay;

                case HostKey.Delete:
                    Editor.Delete();
                    LastCompletion = CompletionAction.NoneResult;
                    return OverlayKeyResult.ConsumedByOverlay;

                case HostKey.Left:
                    Editor.MoveLeft();
                    LastCompletion = CompletionAction.NoneResult;
                    return OverlayKeyResult.ConsumedByOverlay;

                case HostKey.Right:
                    Editor.MoveRight();
                    LastCompletion = CompletionAction.NoneResult;
                    return OverlayKeyResult.ConsumedByOverlay;

                case HostKey.Home:
                    Editor.Home();
                    LastCompletion = CompletionAction.NoneResult;
                    return OverlayKeyResult.ConsumedByOverlay;

                case HostKey.End:
                    Editor.End();
                    LastCompletion = CompletionAction.NoneResult;
                    return OverlayKeyResult.ConsumedByOverlay;

                case HostKey.Escape:
                    Editor.Clear();
                    LastCompletion = CompletionAction.NoneResult;
                    return OverlayKeyResult.ConsumedByOverlay;

                case HostKey.Tab:
                    if (_completer != null)
                    {
                        LastCompletion = Editor.TryComplete(_completer);
                    }
                    return OverlayKeyResult.ConsumedByOverlay;
            }

            // F-keys (F1..F24) other than the configured ToggleKey are
            // machine-bound -- Sun L1-A abort (F11), debugger panels, etc.
            // Pressing them while the overlay is open is unambiguously a
            // signal to the guest, NOT a keystroke the user is typing AT
            // the overlay (no F-key inserts text or edits the line). Let
            // them flow through so e.g. Sun-3 Stop-A still aborts even
            // when the CLI is up.
            if (key >= HostKey.F1 && key <= HostKey.F24)
            {
                return OverlayKeyResult.PassToMachine;
            }

            // Printable characters arrive via HandleTextInput, not HandleKey.
            // Any other key pressed while the overlay is open is consumed (the
            // machine shouldn't see the keystrokes the user is typing AT the
            // overlay).
            return OverlayKeyResult.ConsumedByOverlay;
        }

        /// <summary>
        /// Route SDL text-input events (<c>SDL_TEXTINPUT</c>) — the user typed
        /// printable characters. When the overlay is open, the string is
        /// inserted into the line editor; when closed, the runner should
        /// forward to the machine's own text-input handler.
        /// </summary>
        /// <param name="text">UTF-8 text from <c>e.text.text</c>.</param>
        /// <returns>Whether the overlay consumed the text.</returns>
        public OverlayKeyResult HandleTextInput(string text)
        {
            if (!IsOpen) return OverlayKeyResult.PassToMachine;
            if (!string.IsNullOrEmpty(text))
            {
                Editor.InsertString(text);
                LastCompletion = CompletionAction.NoneResult;
            }
            return OverlayKeyResult.ConsumedByOverlay;
        }
    }
}
