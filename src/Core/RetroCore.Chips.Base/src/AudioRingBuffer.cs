//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

namespace RetroCore.Chips.Base
{
    /// <summary>
    /// High-performance lock-free ring buffer for audio samples.
    /// Optimized for the single-producer (chip clock) / single-consumer (mixer render) scenario
    /// each chip has with its assigned <see cref="SoundMixer"/> ring buffer.
    /// </summary>
    public class AudioRingBuffer
    {
        private readonly float[] _buffer;
        private readonly int _capacity;
        private volatile int _writePos;
        private volatile int _readPos;

        /// <summary>Construct a buffer with capacity for <paramref name="capacity"/> float samples.</summary>
        public AudioRingBuffer(int capacity)
        {
            _capacity = capacity;
            _buffer = new float[capacity];
            _writePos = 0;
            _readPos = 0;
        }

        /// <summary>Samples currently available for reading.</summary>
        public int Available
        {
            get
            {
                int write = _writePos;
                int read = _readPos;
                int available = write - read;
                if (available < 0) available += _capacity;
                return available;
            }
        }

        /// <summary>Slots currently free for writing (buffer can hold up to <c>capacity - 1</c> samples to distinguish empty from full).</summary>
        public int Free
        {
            get
            {
                int write = _writePos;
                int read = _readPos;
                int free = read - write - 1;
                if (free < 0) free += _capacity;
                return free;
            }
        }

        /// <summary>Push a single sample. Returns false when the buffer is full and the sample was dropped.</summary>
        public bool Write(float sample)
        {
            int currentWrite = _writePos;
            int nextWrite = (currentWrite + 1) % _capacity;
            if (nextWrite == _readPos) return false;
            _buffer[currentWrite] = sample;
            _writePos = nextWrite;
            return true;
        }

        /// <summary>Read up to <paramref name="count"/> samples into <paramref name="destination"/>, filling any deficit with silence (0). Returns samples actually available (before silence fill).</summary>
        public int Read(float[] destination, int offset, int count)
        {
            int available = Available;
            int toRead = Math.Min(count, available);
            int currentRead = _readPos;

            for (int i = 0; i < toRead; i++)
            {
                destination[offset + i] = _buffer[currentRead];
                currentRead = (currentRead + 1) % _capacity;
            }
            for (int i = toRead; i < count; i++) destination[offset + i] = 0.0f;

            _readPos = currentRead;
            return toRead;
        }

        /// <summary>Span-based overload — same semantics, no array index arithmetic at the call site.</summary>
        public int Read(Span<float> destination)
        {
            int count = destination.Length;
            int available = Available;
            int toRead = Math.Min(count, available);
            int currentRead = _readPos;

            for (int i = 0; i < toRead; i++)
            {
                destination[i] = _buffer[currentRead];
                currentRead = (currentRead + 1) % _capacity;
            }
            for (int i = toRead; i < count; i++) destination[i] = 0.0f;

            _readPos = currentRead;
            return toRead;
        }

        /// <summary>Hot-path single-sample pull. Returns 0.0f (silence) on underrun.</summary>
        public float ReadSingle()
        {
            if (_readPos == _writePos) return 0.0f;
            float sample = _buffer[_readPos];
            _readPos = (_readPos + 1) % _capacity;
            return sample;
        }

        /// <summary>Look at the next sample without consuming it. Returns 0.0f when empty.</summary>
        public float Peek()
        {
            if (_readPos == _writePos) return 0.0f;
            return _buffer[_readPos];
        }

        /// <summary>Copy the most recent <paramref name="count"/> samples into <paramref name="destination"/> without consuming them. Used by visualisation; does not advance the read pointer.</summary>
        public int PeekRecent(float[] destination, int offset, int count)
        {
            int available = Available;
            if (available == 0) return 0;

            int toRead = Math.Min(count, available);
            int peekPos = (_writePos - toRead + _capacity) % _capacity;

            for (int i = 0; i < toRead; i++)
            {
                destination[offset + i] = _buffer[peekPos];
                peekPos = (peekPos + 1) % _capacity;
            }
            return toRead;
        }

        /// <summary>
        /// Puts the mean of this buffer and what is already in <paramref name="destination"/> there, for
        /// the same newest samples <see cref="PeekRecent"/> gives. Shows both sides of a stereo chip in
        /// one picture.
        /// </summary>
        /// <param name="destination">
        /// The samples of the other side, oldest first.
        /// </param>
        /// <param name="count">
        /// How many samples of the other side there are.
        /// </param>
        public void AverageRecent(float[] destination, int count)
        {
            int toRead = Math.Min(count, Available);
            int peekPos = (_writePos - toRead + _capacity) % _capacity;
            for (int i = count - toRead; i < count; i++)
            {
                destination[i] = (destination[i] + _buffer[peekPos]) * 0.5f;
                peekPos = (peekPos + 1) % _capacity;
            }
        }

        /// <summary>Drop all pending samples.</summary>
        public void Clear() { _readPos = _writePos = 0; }

        /// <summary>True when no samples are available to read.</summary>
        public bool IsEmpty => _readPos == _writePos;

        /// <summary>True when the buffer is at capacity.</summary>
        public bool IsFull
        {
            get
            {
                int nextWrite = (_writePos + 1) % _capacity;
                return nextWrite == _readPos;
            }
        }
    }
}
