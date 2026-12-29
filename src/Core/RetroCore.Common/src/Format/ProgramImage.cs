//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;

namespace RetroCore.Common.Format
{
    /// <summary>
    /// Which memory a part of a program belongs to, on a machine that keeps instructions and data apart.
    /// </summary>
    public enum ProgramSpace
    {
        /// <summary>
        /// One memory for both, or the file does not say.
        /// </summary>
        Any = 0,

        /// <summary>
        /// Instructions.
        /// </summary>
        Code = 1,

        /// <summary>
        /// Data.
        /// </summary>
        Data = 2,
    }

    /// <summary>
    /// One part of a program: bytes and where they go.
    /// </summary>
    public readonly struct ProgramPart
    {
        /// <summary>
        /// The address of the first byte, counted as <see cref="ProgramImage.BytesPerAddress"/> says.
        /// </summary>
        public ulong Address { get; }

        /// <summary>
        /// The content, as it stands in memory.
        /// </summary>
        public ReadOnlyMemory<byte> Bytes { get; }

        /// <summary>
        /// The bytes that the part takes in memory. What it has beyond <see cref="Bytes"/> is filled with zeros.
        /// </summary>
        public ulong MemorySize { get; }

        /// <summary>
        /// The memory it belongs to.
        /// </summary>
        public ProgramSpace Space { get; }

        /// <summary>
        /// Makes a part.
        /// </summary>
        /// <param name="address">
        /// The address of the first byte.
        /// </param>
        /// <param name="bytes">
        /// The content.
        /// </param>
        /// <param name="memorySize">
        /// The bytes it takes in memory, at least the length of <paramref name="bytes"/>.
        /// </param>
        /// <param name="space">
        /// The memory it belongs to.
        /// </param>
        /// <exception cref="ArgumentOutOfRangeException">
        /// <paramref name="memorySize"/> is less than the length of <paramref name="bytes"/>.
        /// </exception>
        public ProgramPart(ulong address, ReadOnlyMemory<byte> bytes, ulong memorySize, ProgramSpace space)
        {
            if (memorySize < (ulong)bytes.Length) throw new ArgumentOutOfRangeException(nameof(memorySize));
            Address = address;
            Bytes = bytes;
            MemorySize = memorySize;
            Space = space;
        }
    }

    /// <summary>
    /// A program as a file describes it: what goes where in memory, and where it starts. The same for
    /// every file format, so a machine needs one way to load them all.
    /// </summary>
    /// <remarks>
    /// The parts are written to memory in their order. Where two overlap, the later one counts.
    /// </remarks>
    public sealed class ProgramImage
    {
        private readonly List<ProgramPart> _parts = new List<ProgramPart>();
        private byte[] _open = Array.Empty<byte>();
        private int _openLength;
        private ulong _openAddress;

        /// <summary>
        /// Makes an empty program.
        /// </summary>
        /// <param name="format">
        /// The name of the file format, for messages.
        /// </param>
        /// <param name="bytesPerAddress">
        /// How many bytes one address holds: 1 on most machines, 2 on the ND-100, which counts words.
        /// </param>
        public ProgramImage(string format, int bytesPerAddress = 1)
        {
            ArgumentOutOfRangeException.ThrowIfLessThan(bytesPerAddress, 1);
            Format = format;
            BytesPerAddress = bytesPerAddress;
        }

        /// <summary>
        /// The name of the file format.
        /// </summary>
        public string Format { get; }

        /// <summary>
        /// How many bytes one address holds.
        /// </summary>
        public int BytesPerAddress { get; }

        /// <summary>
        /// The processor the file names, or null when the format does not say.
        /// </summary>
        public string? Processor { get; set; }

        /// <summary>
        /// Where the program starts, or null when the file does not say.
        /// </summary>
        public ulong? EntryPoint { get; set; }

        /// <summary>
        /// The code segment of the start, for the x86: an Intel HEX file can name it. Null when the file does not say.
        /// </summary>
        public ushort? EntrySegment { get; set; }

        /// <summary>
        /// The parts, in the order they are written to memory.
        /// </summary>
        public IReadOnlyList<ProgramPart> Parts
        {
            get
            {
                Close();
                return _parts;
            }
        }

        /// <summary>
        /// Adds a part.
        /// </summary>
        /// <param name="part">
        /// The part.
        /// </param>
        public void Add(ProgramPart part)
        {
            Close();
            _parts.Add(part);
        }

        /// <summary>
        /// Adds the bytes of one line of a text format. A line that goes on where the line before it
        /// ended becomes the same part.
        /// </summary>
        /// <param name="address">
        /// The address of the first byte.
        /// </param>
        /// <param name="bytes">
        /// The bytes; they are copied.
        /// </param>
        public void AddLine(ulong address, ReadOnlySpan<byte> bytes)
        {
            if (bytes.IsEmpty) return;
            if (_openLength > 0 && address != _openAddress + (ulong)(_openLength / BytesPerAddress)) Close();
            if (_openLength == 0) _openAddress = address;
            if (_openLength + bytes.Length > _open.Length)
            {
                Array.Resize(ref _open, Math.Max(_openLength + bytes.Length, Math.Max(256, _open.Length * 2)));
            }
            bytes.CopyTo(_open.AsSpan(_openLength));
            _openLength += bytes.Length;
        }

        // The lines collected so far become a part.
        private void Close()
        {
            if (_openLength == 0) return;
            _parts.Add(new ProgramPart(_openAddress, _open.AsSpan(0, _openLength).ToArray(), (ulong)_openLength, ProgramSpace.Any));
            _openLength = 0;
        }
    }
}
