//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using RetroCore.Debugger.Dap.Protocol.Messages;

namespace RetroCore.Debugger.Dap.Client.History
{
    /// <summary>
    /// Ring buffer of recent DAP messages — useful for "show me the last 500
    /// bytes of traffic" debugging UIs and support bundles. Thread-safe.
    /// </summary>
    public sealed class DapHistoryManager
    {
        private readonly DapHistoryEntry[] _buffer;
        private readonly object _lock = new object();
        private int _head;
        private int _count;

        /// <summary>Maximum number of entries retained.</summary>
        public int Capacity => _buffer.Length;

        /// <summary>Current number of entries (never exceeds <see cref="Capacity"/>).</summary>
        public int Count { get { lock (_lock) { return _count; } } }

        /// <summary>Create a history manager with <paramref name="capacity"/> slots.</summary>
        public DapHistoryManager(int capacity = 500)
        {
            if (capacity <= 0) throw new ArgumentOutOfRangeException(nameof(capacity));
            _buffer = new DapHistoryEntry[capacity];
        }

        /// <summary>Record a message.</summary>
        public void Record(DapHistoryDirection direction, DapMessage message)
        {
            if (message == null) return;
            lock (_lock)
            {
                _buffer[_head] = new DapHistoryEntry(direction, message);
                _head = (_head + 1) % _buffer.Length;
                if (_count < _buffer.Length) _count++;
            }
        }

        /// <summary>Snapshot the buffer in chronological order (oldest first).</summary>
        public DapHistoryEntry[] Snapshot()
        {
            lock (_lock)
            {
                DapHistoryEntry[] result = new DapHistoryEntry[_count];
                int start = (_head - _count + _buffer.Length) % _buffer.Length;
                for (int i = 0; i < _count; i++)
                {
                    result[i] = _buffer[(start + i) % _buffer.Length];
                }
                return result;
            }
        }

        /// <summary>Discard every entry.</summary>
        public void Clear()
        {
            lock (_lock)
            {
                Array.Clear(_buffer);
                _head = 0;
                _count = 0;
            }
        }
    }
}
