//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

namespace RetroCore.Media.DiskFiles
{
    /// <summary>
    /// A disk image operation that was refused, with the reason by name in <see cref="Problem"/>
    /// and in plain words in the message.
    /// </summary>
    public sealed class DiskImageFilesException : Exception
    {
        /// <summary>
        /// Creates the exception.
        /// </summary>
        /// <param name="problem">
        /// Why the operation was refused.
        /// </param>
        /// <param name="message">
        /// The reason in plain words, naming the image, partition, file or folder.
        /// </param>
        public DiskImageFilesException(DiskImageProblem problem, string message)
            : base(message)
        {
            Problem = problem;
        }

        /// <summary>
        /// Creates the exception with the error that caused it.
        /// </summary>
        /// <param name="problem">
        /// Why the operation was refused.
        /// </param>
        /// <param name="message">
        /// The reason in plain words.
        /// </param>
        /// <param name="inner">
        /// The error from the file system or the operating system.
        /// </param>
        public DiskImageFilesException(DiskImageProblem problem, string message, Exception inner)
            : base(message, inner)
        {
            Problem = problem;
        }

        /// <summary>
        /// Gets why the operation was refused.
        /// </summary>
        public DiskImageProblem Problem { get; }
    }
}
