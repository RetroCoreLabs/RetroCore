//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Text;

namespace RetroCore.UI.TextOverlay.Selection
{
    /// <summary>
    /// Character-level mouse selection inside a <see cref="ScrollbackBuffer"/>.
    /// Anchor position recorded on mouse-down, lead position updated on
    /// mouse-motion, range frozen on mouse-up.
    /// <see cref="TryNormalised"/> returns (start, end) in document order
    /// regardless of drag direction so callers can render the highlight
    /// without checking direction themselves.
    /// </summary>
    /// <remarks>
    /// <para>Pure overlay data model — no host-toolkit references. The
    /// host wires its native mouse events to <see cref="Start"/> /
    /// <see cref="Drag"/> / <see cref="EndDrag"/> after translating
    /// pixel coords to <see cref="TextPosition"/> via
    /// <see cref="LayoutState.PositionAtXY"/>.</para>
    /// <para>Zero-length selections (mouse-down + mouse-up on the same
    /// position with no drag in between) are treated as "no selection"
    /// so the right-click handler can fall through to paste.</para>
    /// </remarks>
    public sealed class SelectionState
    {
        private TextPosition _anchor;
        private TextPosition _lead;
        private bool _hasSelection;

        /// <summary><see langword="true"/> while the user is mid-drag (mouse button down, not yet released).</summary>
        public bool Dragging { get; private set; }

        /// <summary>Begin a new selection at <paramref name="pos"/>. Drops any previous selection.</summary>
        /// <param name="pos">Anchor position — usually where the mouse-down event landed.</param>
        public void Start(TextPosition pos)
        {
            _anchor = pos;
            _lead = pos;
            _hasSelection = true;
            Dragging = true;
        }

        /// <summary>Update the lead end of the active drag. No-op when not currently dragging.</summary>
        /// <param name="pos">Current lead position.</param>
        public void Drag(TextPosition pos)
        {
            if (!Dragging) return;
            _lead = pos;
        }

        /// <summary>
        /// End the active drag. The selection persists (so right-click can
        /// copy it) until <see cref="Clear"/> is called or a new
        /// <see cref="Start"/> begins a fresh drag. Zero-length drags
        /// (mouse down + up on the same spot) clear the selection so
        /// right-click falls through to paste.
        /// </summary>
        public void EndDrag()
        {
            Dragging = false;
            if (_anchor.CompareTo(_lead) == 0) _hasSelection = false;
        }

        /// <summary>Drop any active selection.</summary>
        public void Clear()
        {
            _hasSelection = false;
            Dragging = false;
        }

        /// <summary>
        /// Get (start, end) in document order. Swaps the internal
        /// anchor/lead when needed so callers don't have to think about
        /// drag direction.
        /// </summary>
        /// <param name="start">Out — earliest position in document order.</param>
        /// <param name="end">Out — latest position in document order.</param>
        /// <returns><see langword="true"/> when there is a non-empty selection; <see langword="false"/> when there is none.</returns>
        public bool TryNormalised(out TextPosition start, out TextPosition end)
        {
            if (!_hasSelection) { start = end = default; return false; }
            if (_anchor.CompareTo(_lead) <= 0) { start = _anchor; end = _lead; }
            else { start = _lead; end = _anchor; }
            return true;
        }

        /// <summary>
        /// Extract the selected text from <paramref name="scrollback"/>.
        /// Crosses row boundaries with <c>\n</c>. Returns <see langword="null"/>
        /// when there is no selection or the selection is empty.
        /// </summary>
        /// <param name="scrollback">Scrollback buffer the selection refers to.</param>
        /// <returns>The selected text, or <see langword="null"/> on empty / no selection.</returns>
        public string? GetText(ScrollbackBuffer scrollback)
        {
            if (!TryNormalised(out TextPosition start, out TextPosition end)) return null;
            if (start.Row == end.Row)
            {
                if (start.Row < 0 || start.Row >= scrollback.Count) return null;
                string line = scrollback[start.Row].Text;
                int s = Math.Clamp(start.Col, 0, line.Length);
                int e = Math.Clamp(end.Col, 0, line.Length);
                if (e <= s) return null;
                return line.Substring(s, e - s);
            }

            StringBuilder sb = new StringBuilder();
            for (int row = start.Row; row <= end.Row; row++)
            {
                if (row < 0 || row >= scrollback.Count) continue;
                string line = scrollback[row].Text;
                if (row == start.Row)
                {
                    int s = Math.Clamp(start.Col, 0, line.Length);
                    sb.Append(line.Substring(s));
                }
                else if (row == end.Row)
                {
                    sb.Append('\n');
                    int e = Math.Clamp(end.Col, 0, line.Length);
                    sb.Append(line.Substring(0, e));
                }
                else
                {
                    sb.Append('\n');
                    sb.Append(line);
                }
            }
            return sb.Length == 0 ? null : sb.ToString();
        }
    }
}
