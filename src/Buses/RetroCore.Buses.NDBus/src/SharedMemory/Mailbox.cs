//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Common; using RetroCore.CPU.ND100.Lib;

namespace RetroCore.Buses.NDBus.SharedMemory
{
    /// <summary>
    /// Ring buffer mailbox structure matching NDIX-C b_ex_h
    /// Used for terminal I/O and other bulk data transfers
    /// Implements lock-free producer/consumer pattern
    /// </summary>
    public class Mailbox
    {
        private readonly NDSharedMemory sharedMemory;
        private readonly uint baseAddress;

        // Structure offsets (matching C struct b_ex_h)
        private const int OFFSET_SEM = 0;   // Semaphore (16-bit)
        private const int OFFSET_STATUS = 2;   // Status flags (16-bit)
        private const int OFFSET_CONTROL = 4;   // Control flags (16-bit)
        private const int OFFSET_HEAD = 6;   // Consumer index (16-bit)
        private const int OFFSET_FREE = 8;   // Producer index (16-bit)
        private const int OFFSET_MAX = 10;  // Buffer size (16-bit)
        private const int OFFSET_BUF = 12;  // Buffer start

        // Status bit flags
        public const ushort STATUS_OVERRUN = 0x0001;  // Buffer overrun occurred

        public Mailbox(NDSharedMemory sharedMemory, uint baseAddress, ushort bufferSize = 1000)
        {
            this.sharedMemory = sharedMemory;
            this.baseAddress = baseAddress;

            // Initialize structure
            Semaphore = 0;
            Status = 0;
            Control = 0;
            Head = 0;
            Free = 0;
            Max = bufferSize;

#if DEBUG_DETAIL
			Logger.Log($"[Mailbox] Initialized at {Numeric.Num2Str(baseAddress)}, size={bufferSize}", Logger.LogLevel.Device);
#endif
        }

        // Properties matching b_ex_h structure
        public ushort Semaphore
        {
            get => sharedMemory.ReadWord16(baseAddress + OFFSET_SEM);
            set => sharedMemory.WriteWord16(baseAddress + OFFSET_SEM, value);
        }

        public ushort Status
        {
            get => sharedMemory.ReadWord16(baseAddress + OFFSET_STATUS);
            set => sharedMemory.WriteWord16(baseAddress + OFFSET_STATUS, value);
        }

        public ushort Control
        {
            get => sharedMemory.ReadWord16(baseAddress + OFFSET_CONTROL);
            set => sharedMemory.WriteWord16(baseAddress + OFFSET_CONTROL, value);
        }

        public ushort Head
        {
            get => sharedMemory.ReadWord16(baseAddress + OFFSET_HEAD);
            set => sharedMemory.WriteWord16(baseAddress + OFFSET_HEAD, value);
        }

        public ushort Free
        {
            get => sharedMemory.ReadWord16(baseAddress + OFFSET_FREE);
            set => sharedMemory.WriteWord16(baseAddress + OFFSET_FREE, value);
        }

        public ushort Max
        {
            get => sharedMemory.ReadWord16(baseAddress + OFFSET_MAX);
            set => sharedMemory.WriteWord16(baseAddress + OFFSET_MAX, value);
        }

        /// <summary>
        /// Check if buffer is empty
        /// </summary>
        public bool IsEmpty => Head == Free;

        /// <summary>
        /// Check if buffer is full (reserves one slot to distinguish empty from full)
        /// </summary>
        public bool IsFull
        {
            get
            {
                ushort max = Max;
                return ((Free + 1) % max) == Head;
            }
        }

        /// <summary>
        /// Get number of characters available for reading
        /// </summary>
        public int Available
        {
            get
            {
                ushort head = Head;
                ushort free = Free;
                ushort max = Max;
                // Cast to int to avoid unsigned underflow when free < head
                return ((int)free - (int)head + max) % max;
            }
        }

        /// <summary>
        /// Get free space in buffer
        /// </summary>
        public int FreeSpace
        {
            get
            {
                ushort head = Head;
                ushort free = Free;
                ushort max = Max;
                // Cast to int to avoid unsigned underflow when head < free
                return ((int)head - (int)free - 1 + max) % max;
            }
        }

        /// <summary>
        /// Write character to buffer (producer side)
        /// Returns true if successful, false if buffer full
        /// </summary>
        public bool Write(ushort character)
        {
            ushort free = Free;
            ushort max = Max;
            ushort nextFree = (ushort)((free + 1) % max);

            if (nextFree == Head)
            {
                // Buffer full
                Status |= STATUS_OVERRUN;
                return false;
            }

            // Write character to buffer
            uint addr = baseAddress + OFFSET_BUF + (uint)(free * 2);
            sharedMemory.WriteWord16(addr, character);

            // Update producer index (atomic 16-bit write)
            Free = nextFree;

#if DEBUG_DETAIL
			Logger.Log($"[Mailbox] Write '{(char)character}' at index {free}", Logger.LogLevel.Device);
#endif

            return true;
        }

        /// <summary>
        /// Read character from buffer (consumer side)
        /// Returns character or -1 if buffer empty
        /// </summary>
        public int Read()
        {
            if (IsEmpty)
                return -1;

            ushort head = Head;
            ushort max = Max;

            // Read character from buffer
            uint addr = baseAddress + OFFSET_BUF + (uint)(head * 2);
            ushort character = sharedMemory.ReadWord16(addr);

            // Update consumer index (atomic 16-bit write)
            Head = (ushort)((head + 1) % max);

#if DEBUG_DETAIL
			Logger.Log($"[Mailbox] Read '{(char)character}' from index {head}", Logger.LogLevel.Device);
#endif

            return character;
        }

        /// <summary>
        /// Peek at next character without consuming
        /// Returns character or -1 if buffer empty
        /// </summary>
        public int Peek()
        {
            if (IsEmpty)
                return -1;

            uint addr = baseAddress + OFFSET_BUF + (uint)(Head * 2);
            return sharedMemory.ReadWord16(addr);
        }

        /// <summary>
        /// Clear all flags and reset buffer
        /// </summary>
        public void Reset()
        {
            Semaphore = 0;
            Status = 0;
            Control = 0;
            Head = 0;
            Free = 0;
        }

        /// <summary>
        /// Get status string for debugging
        /// </summary>
        public string GetStatus()
        {
            return $"Mailbox @ {Numeric.Num2Str(baseAddress)}: " +
                   $"Head={Head}, Free={Free}, Max={Max}, " +
                   $"Available={Available}, FreeSpace={FreeSpace}, " +
                   $"Status={Numeric.Num2Str(Status)}";
        }
    }
}
