//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

namespace RetroCore.Machines.ZXSpectrum.Tape
{
    /// <summary>
    /// Picks the reader for a tape file from the ending of its name, or from its content when there is no name.
    /// </summary>
    public static class TapeFiles
    {
        /// <summary>
        /// Ending of a <c>.tap</c> file.
        /// </summary>
        public const string TapExtension = ".tap";

        /// <summary>
        /// Ending of a <c>.tzx</c> file.
        /// </summary>
        public const string TzxExtension = ".tzx";

        /// <summary>
        /// Ending of a <c>.pzx</c> file.
        /// </summary>
        public const string PzxExtension = ".pzx";

        /// <summary>
        /// Ending of a <c>.csw</c> file.
        /// </summary>
        public const string CswExtension = ".csw";

        /// <summary>
        /// Gets the endings of the tape files that are read, each with its dot.
        /// </summary>
        public static string[] Extensions => new[] { TapExtension, TzxExtension, PzxExtension, CswExtension };

        /// <summary>
        /// Says whether a file name has the ending of a tape file.
        /// </summary>
        /// <param name="fileName">
        /// A file name or path.
        /// </param>
        /// <returns>
        /// True for <c>.tap</c>, <c>.tzx</c>, <c>.pzx</c> and <c>.csw</c>, in capitals or not.
        /// </returns>
        public static bool HasTapeExtension(string fileName)
        {
            ArgumentNullException.ThrowIfNull(fileName);
            return EndsWith(fileName, TapExtension) || EndsWith(fileName, TzxExtension) || EndsWith(fileName, PzxExtension)
                || EndsWith(fileName, CswExtension);
        }

        /// <summary>
        /// Says whether bytes can be one of the tape files, by their content alone.
        /// </summary>
        /// <param name="data">
        /// The bytes of a file.
        /// </param>
        /// <returns>
        /// True when the bytes start as a <c>.tzx</c>, <c>.pzx</c> or <c>.csw</c> does, or are whole <c>.tap</c> blocks.
        /// </returns>
        public static bool IsTapeContent(ReadOnlySpan<byte> data)
        {
            return TzxFile.HasTzxMark(data) || PzxFile.HasPzxMark(data) || CswFile.HasCswMark(data) || TapFile.IsWholeTap(data);
        }

        /// <summary>
        /// Reads a tape file as the blocks a tape deck plays.
        /// </summary>
        /// <param name="fileName">
        /// The name of the file, whose ending picks the reader; null to go by the content.
        /// </param>
        /// <param name="data">
        /// The bytes of the file.
        /// </param>
        /// <returns>
        /// The blocks of the tape.
        /// </returns>
        /// <exception cref="ArgumentException">
        /// The bytes are not a file of the kind the name says, or of no kind when there is no name.
        /// </exception>
        /// <exception cref="NotSupportedException">
        /// The file is of a version that is not read; the message names it.
        /// </exception>
        public static TapeBlock[] Read(string? fileName, ReadOnlySpan<byte> data)
        {
            if (fileName != null)
            {
                if (EndsWith(fileName, TzxExtension)) return TzxFile.Read(data);
                if (EndsWith(fileName, PzxExtension)) return PzxFile.Read(data);
                if (EndsWith(fileName, CswExtension)) return CswFile.Read(data);
                if (EndsWith(fileName, TapExtension)) return TapFile.Read(data);
            }

            // No ending to go by: the three kinds with a mark first, and a .tap, which has none, last.
            if (TzxFile.HasTzxMark(data)) return TzxFile.Read(data);
            if (PzxFile.HasPzxMark(data)) return PzxFile.Read(data);
            if (CswFile.HasCswMark(data)) return CswFile.Read(data);
            return TapFile.Read(data);
        }

        private static bool EndsWith(string fileName, string extension)
        {
            return fileName.EndsWith(extension, StringComparison.OrdinalIgnoreCase);
        }
    }
}
