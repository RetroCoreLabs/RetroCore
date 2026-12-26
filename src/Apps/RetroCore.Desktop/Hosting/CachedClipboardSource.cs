//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Hosting.Abstractions;

namespace RetroCore.Desktop.Hosting
{
    /// <summary>
    /// A synchronous clipboard source backed by a cached string.
    /// </summary>
    /// <remarks>
    /// The <c>kb.paste</c> command needs a synchronous <see cref="IClipboardSource"/>, but the
    /// Avalonia clipboard API is asynchronous and would deadlock if awaited on the UI thread (where
    /// console commands run). The shell therefore reads the OS clipboard asynchronously at a safe
    /// time (when the console is opened) and pushes the text here via <see cref="SetText"/>; the
    /// command then reads it synchronously.
    /// </remarks>
    public sealed class CachedClipboardSource : IClipboardSource
    {
        /// <summary>The cached clipboard text.</summary>
        private string _text = string.Empty;

        /// <summary>
        /// Gets a value indicating whether cached clipboard text is available.
        /// </summary>
        /// <value>
        /// <c>true</c> when the cache holds non-empty text.
        /// </value>
        public bool HasText
        {
            get { return _text.Length > 0; }
        }

        /// <summary>
        /// Returns the cached clipboard text.
        /// </summary>
        /// <returns>
        /// The cached text, or an empty string.
        /// </returns>
        public string GetText()
        {
            return _text;
        }

        /// <summary>
        /// Updates the cached clipboard text.
        /// </summary>
        /// <param name="text">
        /// The text to cache.
        /// </param>
        public void SetText(string text)
        {
            _text = text ?? string.Empty;
        }
    }
}
