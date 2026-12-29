//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Reflection;

namespace RetroCore.Common.Format
{
    /// <summary>
    /// Says what a program file format is called, how its files end and which processors use it.
    /// </summary>
    [AttributeUsage(AttributeTargets.Class, Inherited = false)]
    public sealed class ProgramFileFormatAttribute : Attribute
    {
        /// <summary>
        /// Names the format.
        /// </summary>
        /// <param name="name">
        /// The name shown to the user.
        /// </param>
        public ProgramFileFormatAttribute(string name)
        {
            Name = name;
        }

        /// <summary>
        /// The name shown to the user.
        /// </summary>
        public string Name { get; }

        /// <summary>
        /// The usual file endings, with the dot, in small letters.
        /// </summary>
        public string[] Extensions { get; set; } = Array.Empty<string>();

        /// <summary>
        /// The processors that the format is for. Empty when it is not tied to any.
        /// </summary>
        public string[] Processors { get; set; } = Array.Empty<string>();
    }

    /// <summary>
    /// Reads one format of program file. A reader carries a <see cref="ProgramFileFormatAttribute"/>.
    /// </summary>
    public abstract class ProgramFileReader
    {
        private ProgramFileFormatAttribute? _format;

        /// <summary>
        /// The name, the file endings and the processors of the format.
        /// </summary>
        /// <exception cref="InvalidOperationException">
        /// The reader has no <see cref="ProgramFileFormatAttribute"/>.
        /// </exception>
        public ProgramFileFormatAttribute Format => _format ??= GetType().GetCustomAttribute<ProgramFileFormatAttribute>()
            ?? throw new InvalidOperationException(GetType().Name + " does not say which file format it reads.");

        /// <summary>
        /// Looks at the first bytes and tells whether the file is of this format.
        /// </summary>
        /// <param name="file">
        /// The content of the file.
        /// </param>
        /// <returns>
        /// True when it is.
        /// </returns>
        public abstract bool Recognises(ReadOnlySpan<byte> file);

        /// <summary>
        /// Reads the file.
        /// </summary>
        /// <param name="file">
        /// The content of the file.
        /// </param>
        /// <returns>
        /// The program.
        /// </returns>
        /// <exception cref="FormatException">
        /// The file is damaged. The message says where and how.
        /// </exception>
        public abstract ProgramImage Read(byte[] file);

        /// <summary>
        /// Finds the reader for a file by its content. The file's name plays no part: the same ending is
        /// used for different formats.
        /// </summary>
        /// <param name="readers">
        /// The readers to ask, in this order.
        /// </param>
        /// <param name="file">
        /// The content of the file.
        /// </param>
        /// <returns>
        /// The first reader that knows the file, or null.
        /// </returns>
        public static ProgramFileReader? Find(IReadOnlyList<ProgramFileReader> readers, ReadOnlySpan<byte> file)
        {
            for (int i = 0; i < readers.Count; i++)
            {
                if (readers[i].Recognises(file)) return readers[i];
            }
            return null;
        }
    }
}
