//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Common
{
    /// <summary>
    /// The licences and copyright notices one part of the program carries.
    /// </summary>
    public sealed class ThirdPartyNotice
    {
        /// <summary>
        /// Initializes a new instance of the <see cref="ThirdPartyNotice"/> class.
        /// </summary>
        /// <param name="title">The part of the program, such as <c>RetroCore.Buses.SCSI</c>.</param>
        /// <param name="text">The notices, whole.</param>
        public ThirdPartyNotice(string title, string text)
        {
            Title = title;
            Text = text;
        }

        /// <summary>Gets the part of the program, such as <c>RetroCore.Buses.SCSI</c>.</summary>
        public string Title { get; }

        /// <summary>Gets the notices, whole.</summary>
        public string Text { get; }
    }
}
