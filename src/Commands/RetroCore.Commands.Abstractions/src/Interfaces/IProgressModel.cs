//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Commands.Abstractions
{
    /// <summary>
    /// Progress information emitted by long-running handlers. Sinks typically
    /// render a single updating line or a native progress control rather than
    /// appending one log entry per update.
    /// </summary>
    public interface IProgressModel
    {
        /// <summary>Human-readable title of the operation (e.g. &quot;Loading ROM&quot;).</summary>
        string Title { get; }

        /// <summary>
        /// Completion percentage in the range <c>0.0</c>..<c>1.0</c>. Ignored
        /// when <see cref="IsIndeterminate"/> is <see langword="true"/>.
        /// </summary>
        double Percentage { get; }

        /// <summary>
        /// When <see langword="true"/>, the operation's progress cannot be
        /// quantified — UIs render a spinner or pulsing bar.
        /// </summary>
        bool IsIndeterminate { get; }

        /// <summary>
        /// Optional detail line shown under the title (e.g. &quot;Track 12 of
        /// 80&quot;). May be empty.
        /// </summary>
        string Detail { get; }
    }
}
