//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

namespace RetroCore.Commands.Abstractions.Models
{
    /// <summary>
    /// Default implementation of <see cref="IProgressModel"/>. Immutable value
    /// — emit a new instance per update rather than mutating an existing one.
    /// </summary>
    public sealed class ProgressModel : IProgressModel
    {
        /// <summary>Construct a determinate progress record.</summary>
        /// <param name="title">Operation title.</param>
        /// <param name="percentage">Completion in <c>0.0</c>..<c>1.0</c>.</param>
        /// <param name="detail">Optional detail line (for example &quot;Track 12 of 80&quot;).</param>
        public ProgressModel(string title, double percentage, string detail = "")
        {
            if (title == null) throw new ArgumentNullException(nameof(title));
            if (detail == null) throw new ArgumentNullException(nameof(detail));
            Title = title;
            Percentage = percentage < 0.0 ? 0.0 : percentage > 1.0 ? 1.0 : percentage;
            Detail = detail;
            IsIndeterminate = false;
        }

        private ProgressModel(string title, string detail, bool indeterminate)
        {
            Title = title;
            Detail = detail;
            IsIndeterminate = indeterminate;
            Percentage = 0.0;
        }

        /// <inheritdoc/>
        public string Title { get; }

        /// <inheritdoc/>
        public double Percentage { get; }

        /// <inheritdoc/>
        public bool IsIndeterminate { get; }

        /// <inheritdoc/>
        public string Detail { get; }

        /// <summary>Create an indeterminate (no percentage known) progress record.</summary>
        /// <param name="title">Operation title.</param>
        /// <param name="detail">Optional detail line.</param>
        public static ProgressModel Indeterminate(string title, string detail = "")
        {
            if (title == null) throw new ArgumentNullException(nameof(title));
            if (detail == null) throw new ArgumentNullException(nameof(detail));
            return new ProgressModel(title, detail, true);
        }
    }
}
