//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

namespace RetroCore.Machines.ZXSpectrum.Snapshot
{
    /// <summary>
    /// Picks the reader or writer for a saved game file from the ending of its name, or from its content when there is
    /// no name.
    /// </summary>
    /// <remarks>
    /// The kinds <c>.sp</c> and <c>.zx</c> are not read: no published description of them was found when this was
    /// written.
    /// </remarks>
    public static class SnapshotFiles
    {
        /// <summary>
        /// Ending of a <c>.sna</c> file.
        /// </summary>
        public const string SnaExtension = ".sna";

        /// <summary>
        /// Ending of a <c>.z80</c> file.
        /// </summary>
        public const string Z80Extension = ".z80";

        /// <summary>
        /// Ending of a zx-state file.
        /// </summary>
        public const string SzxExtension = ".szx";

        /// <summary>
        /// Gets the endings of the saved game files that are read and written, each with its dot.
        /// </summary>
        public static string[] Extensions => new[] { SnaExtension, Z80Extension, SzxExtension };

        /// <summary>
        /// Says whether a file name has the ending of a saved game file.
        /// </summary>
        /// <param name="fileName">
        /// A file name or path.
        /// </param>
        /// <returns>
        /// True for <c>.sna</c>, <c>.z80</c> and <c>.szx</c>, in capitals or not.
        /// </returns>
        public static bool HasSnapshotExtension(string fileName)
        {
            ArgumentNullException.ThrowIfNull(fileName);
            return EndsWith(fileName, SnaExtension) || EndsWith(fileName, Z80Extension) || EndsWith(fileName, SzxExtension);
        }

        /// <summary>
        /// Says whether bytes can be one of the saved game files, by their content alone.
        /// </summary>
        /// <param name="data">
        /// The bytes of a file.
        /// </param>
        /// <returns>
        /// True when the bytes have the mark of a <c>.szx</c>, the length of a <c>.sna</c> or the lengths of a
        /// <c>.z80</c>.
        /// </returns>
        public static bool IsSnapshotContent(ReadOnlySpan<byte> data)
        {
            return SzxFile.HasSzxMark(data) || SnaFile.HasSnaLength(data) || Z80File.HasZ80Shape(data);
        }

        /// <summary>
        /// Reads a saved game file.
        /// </summary>
        /// <param name="fileName">
        /// The name of the file, whose ending picks the reader; null to go by the content.
        /// </param>
        /// <param name="data">
        /// The bytes of the file.
        /// </param>
        /// <returns>
        /// The state.
        /// </returns>
        /// <exception cref="ArgumentException">
        /// The bytes are not a file of the kind the name says, or of no kind when there is no name.
        /// </exception>
        /// <exception cref="NotSupportedException">
        /// The file is for a machine or an add-on that is not built; the message names it.
        /// </exception>
        public static SpectrumSnapshot Read(string? fileName, ReadOnlySpan<byte> data)
        {
            if (fileName != null)
            {
                if (EndsWith(fileName, SnaExtension)) return SnaFile.Read(data);
                if (EndsWith(fileName, Z80Extension)) return Z80File.Read(data);
                if (EndsWith(fileName, SzxExtension)) return SzxFile.Read(data);
            }

            // No ending to go by. The mark of a .szx is certain; a .sna is known by its length only, and a .z80 by the
            // lengths inside it, so they come after it.
            if (SzxFile.HasSzxMark(data)) return SzxFile.Read(data);
            if (SnaFile.HasSnaLength(data)) return SnaFile.Read(data);
            if (Z80File.HasZ80Shape(data)) return Z80File.Read(data);
            throw new ArgumentException("The bytes are not a .sna, .z80 or .szx file.", nameof(data));
        }

        /// <summary>
        /// Writes a state in the format that the ending of a file name asks for.
        /// </summary>
        /// <param name="fileName">
        /// The name of the file to be written; only its ending is used.
        /// </param>
        /// <param name="state">
        /// The state.
        /// </param>
        /// <returns>
        /// The bytes of the file.
        /// </returns>
        /// <exception cref="ArgumentException">
        /// <paramref name="fileName"/> does not end in <c>.sna</c>, <c>.z80</c> or <c>.szx</c>.
        /// </exception>
        /// <exception cref="NotSupportedException">
        /// The format cannot hold this state; the message says why.
        /// </exception>
        public static byte[] Write(string fileName, SpectrumSnapshot state)
        {
            ArgumentNullException.ThrowIfNull(fileName);
            if (EndsWith(fileName, SnaExtension)) return SnaFile.Write(state);
            if (EndsWith(fileName, Z80Extension)) return Z80File.Write(state);
            if (EndsWith(fileName, SzxExtension)) return SzxFile.Write(state);
            throw new ArgumentException("A saved game is written as .sna, .z80 or .szx; the name '" + fileName + "' ends in none of them.", nameof(fileName));
        }

        private static bool EndsWith(string fileName, string extension)
        {
            return fileName.EndsWith(extension, StringComparison.OrdinalIgnoreCase);
        }
    }
}
