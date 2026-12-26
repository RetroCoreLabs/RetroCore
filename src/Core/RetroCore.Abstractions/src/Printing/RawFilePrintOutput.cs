//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.IO;

namespace RetroCore.Abstractions.Printing
{
    /// <summary>
    /// A print output that keeps the exact bytes the guest sent, appended to one file job by job.
    /// </summary>
    /// <remarks>
    /// The bytes of a job are held until the job ends and then appended to the file in one write,
    /// so a file never holds half a job. Nothing is added or taken away: the file is what a real
    /// printer would have received on its cable, for reading against a printer manual or for
    /// feeding to a printer model again. The folder is made when it does not exist.
    /// </remarks>
    public sealed class RawFilePrintOutput : IPrintOutput
    {
        // ── Fields ──

        private readonly List<byte> _job = new List<byte>();

        // ── Constructors ──

        /// <summary>
        /// Builds the output.
        /// </summary>
        /// <param name="path">
        /// The file the bytes are appended to (a full path).
        /// </param>
        /// <exception cref="ArgumentException">
        /// Thrown when <paramref name="path"/> is empty.
        /// </exception>
        public RawFilePrintOutput(string path)
        {
            if (string.IsNullOrWhiteSpace(path)) throw new ArgumentException("A raw printer file needs a path.", nameof(path));
            Path = path;
        }

        // ── Properties ──

        /// <summary>
        /// Gets the file the bytes are appended to.
        /// </summary>
        public string Path { get; }

        /// <inheritdoc/>
        public string Description => "Raw file " + Path;

        // ── Public methods ──

        /// <inheritdoc/>
        public void JobStarted(PrintJob job)
        {
            _job.Clear();
        }

        /// <inheritdoc/>
        public void ByteReceived(byte value)
        {
            _job.Add(value);
        }

        /// <inheritdoc/>
        public void PageDone(PrinterPage page)
        {
            // The raw file keeps bytes, not pages.
        }

        /// <inheritdoc/>
        /// <exception cref="IOException">
        /// Thrown when the file cannot be written.
        /// </exception>
        public void JobDone(PrintJob job)
        {
            if (_job.Count == 0)
            {
                return;
            }
            string? folder = System.IO.Path.GetDirectoryName(Path);
            if (!string.IsNullOrEmpty(folder))
            {
                Directory.CreateDirectory(folder);
            }
            byte[] bytes = _job.ToArray();
            _job.Clear();
            using (FileStream file = new FileStream(Path, FileMode.Append, FileAccess.Write, FileShare.Read))
            {
                file.Write(bytes, 0, bytes.Length);
            }
        }
    }
}
