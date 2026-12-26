//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;
using RetroCore.Abstractions.Storage;
using RetroCore.Common;

namespace RetroCore.Machines.Dragon.Cassette
{
    /// <summary>
    /// Reads Dragon CAS cassette tape images.
    /// </summary>
    /// <remarks>
    /// Ported from the <c>pia.c</c> code in the "Dragon32-RPi-Bare-Metal" emulator
    /// (https://github.com/eyalabraham/Dragon32-RPi-Bare-Metal, MIT-licensed),
    /// with only namespace changes and the logger swap.
    ///
    /// CAS file format reference:
    /// https://archive.worldofdragon.org/index.php?title=Tape%5CDisk_Preservation
    ///
    /// CAS comes in two flavours: the default format mirrors how the Dragon stores data
    /// on cassettes (optionally with truncated leader bytes to shrink the file); the alternate
    /// format is a raw bit stream used by games that did not conform to the standard
    /// tape format (an early form of copy protection).
    ///
    /// Standard Dragon tape format:
    /// 1. Leader block of $55 bytes (count from the 16-bit value at $90:91, default 128).
    /// 2. Namefile block.
    /// 3. Blank section for namefile processing.
    /// 4. Another leader block of $55 bytes.
    /// 5. One or more data blocks.
    /// 6. End-of-file block.
    /// </remarks>
    public sealed class DragonCassette : ITapeDeck
    {
        private readonly byte BIT_THRESHOLD_HI = 4;
        private readonly byte BIT_THRESHOLD_LO = 20;

        private byte cassette_byte = 0;
        private int cassette_bit_index = 0;
        private int cassette_bit_timing_threshold = 0;
        private int cassette_bit_timing_count = 0;

        private int data_offset = 0;
        private byte[]? cassette_data;
        // Bytes of cassette_data in use: the tape length. The array can be longer, so recording at the end does not
        // copy the whole tape for every byte.
        private int data_length = 0;

        // The file the tape was attached from, written back when recorded bytes are waiting (motor off, eject, reset).
        // Null for a tape attached from a stream: recording then stays in memory.
        private string? tape_path;
        private bool tape_read_only;
        private bool tape_dirty;

        private string cas_file = string.Empty;
        private bool casetteStarted = false;

        /// <summary>
        /// True when a tape image is currently mounted (via <see cref="MountCasFile"/> or <see cref="LoadFromBytes"/>).
        /// </summary>
        public bool IsMounted => cassette_data != null;

        /// <summary>
        /// True when the guest has enabled the cassette motor via PIA1 CA2 high.
        /// </summary>
        public bool MotorRunning => casetteStarted;

        /// <summary>
        /// Current byte offset into the mounted <c>.cas</c> image — useful for debugging / save-state hooks.
        /// </summary>
        public int DataOffset => data_offset;

        /// <summary>
        /// Size of the currently mounted image in bytes, or 0 when none is mounted.
        /// </summary>
        public int Length => cassette_data == null ? 0 : data_length;

        /// <summary>
        /// The tape counter as a byte offset, shared by play and record. Setting it clamps to 0 through
        /// <see cref="Length"/> and starts the next read at the start of that byte.
        /// </summary>
        public long Position
        {
            get => data_offset;
            set
            {
                long clamped = value < 0 ? 0 : value;
                if (clamped > Length)
                {
                    clamped = Length;
                }

                data_offset = (int)clamped;
                cassette_bit_index = 0;
            }
        }

        /// <inheritdoc/>
        long ITapeDeck.Length => Length;

        /// <summary>
        /// The tape speed used to show a position as playing time: 1200 bits per second.
        /// </summary>
        /// <remarks>
        /// A '0' bit is one cycle of 1200 Hz and a '1' bit one cycle of 2400 Hz, so a real tape runs between 1200 and
        /// 2400 bits per second depending on the data; 1200 is the rate the format is named by.
        /// </remarks>
        public int BitsPerSecond => 1200;

        /// <summary>
        /// Winds the tape back to position 0 (the tape counter's Rewind).
        /// </summary>
        public void Rewind() => RewindCasette();

        /// <summary>
        /// True when recorded bytes have not been written to the attached file yet.
        /// </summary>
        public bool HasUnsavedRecording => tape_dirty;

        /// <summary>
        /// Construct an empty cassette reader. The tape image is attached later via <see cref="MountCasFile"/> or <see cref="LoadFromBytes"/>.
        /// </summary>
        public DragonCassette()
        {
        }

        /// <summary>
        /// Mount a <c>.cas</c> file from a path. The file is not read until the
        /// guest enables the cassette motor (real tape-drive semantics — the
        /// tape doesn't spin until power is applied).
        /// </summary>
        /// <param name="fname">
        /// Absolute or relative path to the <c>.cas</c> image.
        /// </param>
        public void MountCasFile(string fname)
        {
            cas_file = fname;
        }

        /// <summary>
        /// Load a pre-read <c>.cas</c> payload directly from a byte buffer.
        /// </summary>
        /// <remarks>
        /// Used by <see cref="RetroCore.Machines.Base.StorageSlotRegistry"/>
        /// mount handlers that already have the image as a stream.
        /// </remarks>
        /// <param name="data">
        /// Raw <c>.cas</c> bytes. May be empty — the reader then behaves as a blank tape.
        /// </param>
        public void LoadFromBytes(byte[] data)
        {
            cassette_data = data ?? throw new ArgumentNullException(nameof(data));
            data_length = data.Length;
            data_offset = 0;
            cassette_bit_index = 0;
            tape_path = null;
            tape_read_only = false;
            tape_dirty = false;
        }

        /// <summary>
        /// Attaches a tape file for play and record. The file may not exist yet: the tape is then blank and the file is
        /// created when recorded bytes are first written back.
        /// </summary>
        /// <param name="path">
        /// The tape file.
        /// </param>
        /// <param name="readOnly">
        /// True to play only: recording is then ignored.
        /// </param>
        /// <returns>
        /// True when attached; false when an existing file could not be read.
        /// </returns>
        public bool AttachFile(string path, bool readOnly)
        {
            byte[] data;
            if (File.Exists(path))
            {
                try
                {
                    data = File.ReadAllBytes(path);
                }
                catch (IOException ex)
                {
                    Logger.Log("Cassette: cannot read " + path + ": " + ex.Message, Logger.LogLevel.Warning);
                    return false;
                }
            }
            else
            {
                data = Array.Empty<byte>();
            }

            LoadFromBytes(data);
            tape_path = path;
            tape_read_only = readOnly;
            return true;
        }

        /// <summary>
        /// Records one byte at the tape position and moves the position on: over an existing byte it replaces it, at
        /// the end it makes the tape longer.
        /// </summary>
        /// <param name="value">
        /// The byte recorded.
        /// </param>
        internal void RecordByte(byte value)
        {
            if (cassette_data == null || tape_read_only)
            {
                return;
            }

            if (data_offset >= cassette_data.Length)
            {
                int capacity = cassette_data.Length < 1024 ? 1024 : cassette_data.Length * 2;
                byte[] grown = new byte[capacity];
                Array.Copy(cassette_data, grown, data_length);
                cassette_data = grown;
            }

            cassette_data[data_offset] = value;
            data_offset++;
            if (data_offset > data_length)
            {
                data_length = data_offset;
            }

            cassette_bit_index = 0;
            tape_dirty = true;
        }

        /// <summary>
        /// True when recording is possible: a tape is attached and it is not read-only.
        /// </summary>
        internal bool CanRecord => cassette_data != null && !tape_read_only;

        /// <summary>
        /// Writes recorded bytes back to the attached file. Called when the motor stops, on eject and on reset.
        /// </summary>
        /// <returns>
        /// True when nothing was waiting or the file was written; false when the write failed (the bytes stay waiting
        /// and the failure is logged).
        /// </returns>
        public bool SaveRecording()
        {
            if (!tape_dirty || tape_path == null || cassette_data == null)
            {
                return true;
            }

            try
            {
                using (FileStream file = new FileStream(tape_path, FileMode.Create, FileAccess.Write, FileShare.Read))
                {
                    file.Write(cassette_data, 0, data_length);
                }

                tape_dirty = false;
                return true;
            }
            catch (IOException ex)
            {
                Logger.Log("Cassette: cannot write " + tape_path + ": " + ex.Message, Logger.LogLevel.Warning);
                return false;
            }
            catch (UnauthorizedAccessException ex)
            {
                Logger.Log("Cassette: cannot write " + tape_path + ": " + ex.Message, Logger.LogLevel.Warning);
                return false;
            }
        }

        /// <summary>
        /// Start the cassette motor (PIA1 CA2 high).
        /// </summary>
        /// <remarks>
        /// On the first start after a fresh <see cref="MountCasFile"/>, the file is read from
        /// disk — tapes are lazy-loaded.
        /// </remarks>
        /// <returns>
        /// <c>true</c> if the tape became ready (or was already loaded); <c>false</c> on read failure.
        /// </returns>
        public bool StartCasetteMotor()
        {
            casetteStarted = true;

            // First time we start the motor we also need to load the file from disk
            if (cassette_data is null)
            {
                return LoadCasette();
            }

            return true;
        }

        /// <summary>
        /// Stop the cassette motor (PIA1 CA2 low).
        /// </summary>
        /// <remarks>
        /// The tape image stays loaded; a subsequent <see cref="StartCasetteMotor"/> continues from the last read position.
        /// </remarks>
        public bool StopCasetteMotor()
        {
            casetteStarted = false;
            SaveRecording();
            return true;
        }

        /// <summary>
        /// Reset the reader — motor off, image discarded.
        /// </summary>
        /// <remarks>
        /// Called by the machine's <c>Reset()</c> so a soft-reset doesn't leave the tape spinning mid-block.
        /// </remarks>
        public void Reset()
        {
            SaveRecording();
            casetteStarted = false;
            cassette_data = null;
            data_length = 0;
            tape_path = null;
        }

        /// <summary>
        /// Read the mounted cassette file from disk into memory.
        /// </summary>
        /// <returns>
        /// <c>true</c> when the file loaded; <c>false</c> on I/O failure.
        /// </returns>
        public bool LoadCasette()
        {
            if (cassette_data is not null) return true;

            data_offset = 0;
            cassette_bit_index = 0;
            try
            {
                cassette_data = File.ReadAllBytes(cas_file);
                data_length = cassette_data.Length;
                return true;
            }
            catch (Exception)
            {
                cassette_data = null;
            }
            return false;
        }

        /// <summary>
        /// Rewind cassette — seek back to the start of the image.
        /// </summary>
        /// <returns>
        /// <c>true</c> when a tape was loaded and got rewound; <c>false</c> when no tape is mounted.
        /// </returns>
        public bool RewindCasette()
        {
            if (cassette_data is null) return false;
            data_offset = 0;
            cassette_bit_index = 0;
            return true;
        }

        /// <summary>
        /// Unload the current cassette image — equivalent to ejecting the tape.
        /// </summary>
        public bool UnloadCasette()
        {
            SaveRecording();
            cassette_data = null;
            data_length = 0;
            tape_path = null;
            return true;
        }

        /// <summary>
        /// Read a bit from the cassette tape (PIA1-PA0 input).
        /// </summary>
        /// <remarks>
        /// Bits are fed into PA0 LSB first. A '1' bit toggles PA0 0-then-1 for BIT_THRESHOLD_HI/2
        /// reads; a '0' bit for BIT_THRESHOLD_LO/2 reads. The read-count threshold that determines
        /// the bit state is 18, per the Dragon ROM listing. The normal PA0 state is '0'.
        ///
        /// This fakes the bit stream from the cassette interface so it can synchronize on the bit reads.
        /// Load time can be sped up by lowering the threshold at Dragon RAM location $0092.
        /// </remarks>
        public bool ReadBitFromTape()
        {
            bool dataBit = false;
            bool cas_eof = false;
            if (cassette_data is null) return false;

            if (cassette_bit_index == 0)
            {
                if (data_length > data_offset)
                    cassette_byte = cassette_data[data_offset++];
                else
                    cas_eof = true;

                cassette_bit_index = 9;
                cassette_bit_timing_threshold = 0;
                cassette_bit_timing_count = 0;

                if (cas_eof)
                {
                    cassette_byte = 0x55;
                }
            }

            if (cassette_bit_timing_count == cassette_bit_timing_threshold)
            {
                if ((cassette_byte & 0b00000001) != 0)
                {
                    cassette_bit_timing_threshold = BIT_THRESHOLD_HI;
                }
                else
                {
                    cassette_bit_timing_threshold = BIT_THRESHOLD_LO;
                }

                cassette_bit_timing_count = 0;

                cassette_byte = (byte)(cassette_byte >> 1);
                cassette_bit_index--;
            }

            if (cassette_bit_timing_count < (cassette_bit_timing_threshold / 2))
            {
                dataBit = false;
            }
            else
            {
                dataBit = true;
            }

            cassette_bit_timing_count++;

            return dataBit;
        }
    }
}
