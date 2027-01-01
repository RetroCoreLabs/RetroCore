//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
using System;
using System.Collections.Generic;

namespace RetroCore.Abstractions.Diagnostics
{
    /// <summary>
    /// The store a bus keeps its transfers in while it records: everything is made once, on the first
    /// transfer, and after that nothing is allocated while the machine runs. Words are made only when
    /// somebody reads the transfers (<see cref="Read"/>).
    /// </summary>
    /// <remarks>
    /// <para>It keeps the newest <see cref="Capacity"/> transfers, the first <see cref="StepsEach"/> steps
    /// of each, and the newest <see cref="ByteCapacity"/> bytes of all of them together. What fell out is
    /// counted or named, never guessed.</para>
    /// <para>Written on the machine's thread; read and cleared there too or under the emulation engine's
    /// lock, as the trace it belongs to.</para>
    /// </remarks>
    public sealed class BusTransferStore
    {
        private readonly List<BusTransfer> _read = new List<BusTransfer>();
        private readonly List<int> _readVersions = new List<int>();
        private BusTransferHead[]? _heads;
        private BusTransferMark[] _marks = Array.Empty<BusTransferMark>();
        private byte[] _bytes = Array.Empty<byte>();
        private byte[] _words = Array.Empty<byte>();
        private long _byteCount;
        private long _wordCount;
        private int _last;

        /// <summary>Gets how many transfers are kept; a power of two.</summary>
        public const int Capacity = 4096;

        /// <summary>Gets how many steps of one transfer are kept.</summary>
        public const int StepsEach = 24;

        /// <summary>Gets how many bytes of data are kept for all transfers together; a power of two.</summary>
        public const int ByteCapacity = 4 * 1024 * 1024;

        /// <summary>
        /// Gets how many bytes of commands and answers are kept for all transfers together; a power of two. They have
        /// a store of their own, so that the data never pushes them out.
        /// </summary>
        public const int CommandByteCapacity = 256 * 1024;

        /// <summary>Gets the number of the newest transfer; 0 before the first.</summary>
        public int Last => _last;

        /// <summary>Gets the number of the oldest transfer that is kept.</summary>
        public int First => _last > Capacity ? _last - Capacity + 1 : 1;

        /// <summary>Forgets every transfer. The numbers start at 1 again.</summary>
        public void Clear()
        {
            _last = 0;
            _byteCount = 0;
            _wordCount = 0;
            _read.Clear();
            _readVersions.Clear();
        }

        /// <summary>Says whether a transfer is still kept.</summary>
        /// <param name="id">Its number.</param>
        /// <returns>True when it is.</returns>
        public bool Has(int id)
        {
            return id >= First && id <= _last;
        }

        /// <summary>Starts a transfer.</summary>
        /// <param name="member">The device it is with; -1 for none.</param>
        /// <param name="record">The number of the trace record it starts with.</param>
        /// <param name="time">The time of that record.</param>
        /// <returns>Its number.</returns>
        public int Open(int member, long record, ulong time)
        {
            if (_heads == null)
            {
                _heads = new BusTransferHead[Capacity];
                _marks = new BusTransferMark[Capacity * StepsEach];
                _bytes = new byte[ByteCapacity];
                _words = new byte[CommandByteCapacity];
            }
            int id = ++_last;
            ref BusTransferHead head = ref _heads[id & (Capacity - 1)];
            head = default;
            head.Id = id;
            head.Member = member;
            head.FirstRecord = record;
            head.LastRecord = record;
            head.Start = time;
            head.End = time;
            head.Block = -1;
            head.Blocks = -1;
            head.Cause = -1;
            return id;
        }

        /// <summary>Gives a transfer that is kept (<see cref="Has"/>), to read or to change.</summary>
        /// <param name="id">Its number.</param>
        /// <returns>The transfer. Whoever changes it adds one to its <see cref="BusTransferHead.Version"/>.</returns>
        public ref BusTransferHead Head(int id)
        {
            return ref _heads![id & (Capacity - 1)];
        }

        /// <summary>Adds a step to a transfer.</summary>
        /// <param name="id">Its number.</param>
        /// <param name="code">What happened, as the bus numbers it.</param>
        /// <param name="member">Who did it; -1 for the computer.</param>
        /// <param name="value">A value that goes with it.</param>
        /// <param name="record">The number of the trace record.</param>
        /// <param name="time">The time of that record.</param>
        public void Step(int id, int code, int member, int value, long record, ulong time)
        {
            ref BusTransferHead head = ref Head(id);
            head.Version++;
            head.End = time;
            head.LastRecord = record;
            if (head.Steps == StepsEach)
            {
                head.StepsNotKept++;
                return;
            }
            ref BusTransferMark mark = ref _marks[((id & (Capacity - 1)) * StepsEach) + head.Steps];
            head.Steps++;
            mark.Code = code;
            mark.Member = member;
            mark.Value = value;
            mark.Record = record;
            mark.LastRecord = record;
            mark.Start = time;
            mark.End = time;
            mark.BytesAt = 0;
            mark.Bytes = 0;
            mark.IsData = false;
        }

        /// <summary>Adds a byte to the newest step of a transfer.</summary>
        /// <param name="id">The transfer's number.</param>
        /// <param name="value">The byte.</param>
        /// <param name="isData">True for a byte of the data itself, false for one of a command or an answer.</param>
        /// <param name="toDevice">True when it goes to the device.</param>
        /// <param name="record">The number of the trace record.</param>
        /// <param name="time">The time of that record.</param>
        public void Byte(int id, byte value, bool isData, bool toDevice, long record, ulong time)
        {
            ref BusTransferHead head = ref Head(id);
            head.Version++;
            head.End = time;
            head.LastRecord = record;
            if (isData)
            {
                if (toDevice) head.BytesToDevice++;
                else head.BytesFromDevice++;
            }
            long at;
            if (isData)
            {
                at = _byteCount++;
                _bytes[(int)(at & (ByteCapacity - 1))] = value;
            }
            else
            {
                at = _wordCount++;
                _words[(int)(at & (CommandByteCapacity - 1))] = value;
            }
            if (head.Steps == 0 || head.StepsNotKept > 0)
            {
                return;
            }
            ref BusTransferMark mark = ref _marks[((id & (Capacity - 1)) * StepsEach) + head.Steps - 1];
            if (mark.Bytes == 0) mark.BytesAt = at;
            mark.Bytes++;
            mark.IsData = isData;
            mark.End = time;
            mark.LastRecord = record;
        }

        /// <summary>Ends a transfer.</summary>
        /// <param name="id">Its number.</param>
        /// <param name="result">How it ended, as the bus numbers it.</param>
        /// <param name="state">Whether that is a problem.</param>
        /// <param name="record">The number of the trace record.</param>
        /// <param name="time">The time of that record.</param>
        public void Close(int id, int result, BusTransferState state, long record, ulong time)
        {
            ref BusTransferHead head = ref Head(id);
            head.Version++;
            head.Result = result;
            head.State = state;
            head.End = time;
            head.LastRecord = record;
        }

        /// <summary>Says that what is known about a device changed, so the words of its transfers are made again.</summary>
        /// <param name="member">The device.</param>
        public void Renamed(int member)
        {
            for (int id = First; id <= _last; id++)
            {
                ref BusTransferHead head = ref Head(id);
                if (head.Member == member) head.Version++;
            }
        }

        /// <summary>Gives the steps of a transfer that are kept.</summary>
        /// <param name="id">Its number.</param>
        /// <returns>The steps, in order.</returns>
        public ReadOnlySpan<BusTransferMark> StepsOf(int id)
        {
            return new ReadOnlySpan<BusTransferMark>(_marks, (id & (Capacity - 1)) * StepsEach, Head(id).Steps);
        }

        /// <summary>Copies the bytes of a step.</summary>
        /// <param name="mark">The step.</param>
        /// <param name="into">Where they go; as many as fit.</param>
        /// <returns>How many were copied; 0 when they are no longer kept.</returns>
        public int CopyBytes(in BusTransferMark mark, Span<byte> into)
        {
            byte[] store = mark.IsData ? _bytes : _words;
            long written = mark.IsData ? _byteCount : _wordCount;
            if (mark.Bytes == 0 || mark.BytesAt < written - store.Length)
            {
                return 0;
            }
            int count = mark.Bytes < into.Length ? mark.Bytes : into.Length;
            int at = (int)(mark.BytesAt & (store.Length - 1));
            int first = count < store.Length - at ? count : store.Length - at;
            store.AsSpan(at, first).CopyTo(into);
            store.AsSpan(0, count - first).CopyTo(into.Slice(first));
            return count;
        }

        /// <summary>
        /// Gives the transfers in words, oldest first. A transfer that did not change since the last call
        /// keeps its words.
        /// </summary>
        /// <param name="words">The bus that knows the words.</param>
        /// <returns>The transfers. The list is the store's own and changes with the next call.</returns>
        public IReadOnlyList<BusTransfer> Read(IBusTransferWords words)
        {
            ArgumentNullException.ThrowIfNull(words);
            int first = First;
            int gone = 0;
            while (gone < _read.Count && _read[gone].Id < first) gone++;
            _read.RemoveRange(0, gone);
            _readVersions.RemoveRange(0, gone);
            for (int id = first; id <= _last; id++)
            {
                int at = id - first;
                ref BusTransferHead head = ref Head(id);
                if (at < _read.Count)
                {
                    if (_readVersions[at] == head.Version)
                    {
                        ForgetGoneBytes(_read[at], id);
                        continue;
                    }
                    _read[at] = InWords(words, id);
                    _readVersions[at] = head.Version;
                }
                else
                {
                    _read.Add(InWords(words, id));
                    _readVersions.Add(head.Version);
                }
            }
            return _read;
        }

        private BusTransfer InWords(IBusTransferWords words, int id)
        {
            ref BusTransferHead head = ref Head(id);
            BusTransfer transfer = new BusTransfer(id, head.FirstRecord, head.Start)
            {
                Member = head.Member,
                BytesToDevice = head.BytesToDevice,
                BytesFromDevice = head.BytesFromDevice,
                End = head.End,
                LastRecord = head.LastRecord,
                IsFinished = head.State != BusTransferState.GoingOn,
                IsFailed = head.State == BusTransferState.Problem,
                IsNote = head.State == BusTransferState.Note,
                Block = head.Block,
                Blocks = head.Blocks,
            };
            ReadOnlySpan<BusTransferMark> marks = StepsOf(id);
            bool whole = head.StepsNotKept == 0;
            for (int i = 0; i < marks.Length; i++)
            {
                ref readonly BusTransferMark mark = ref marks[i];
                byte[] bytes = mark.Bytes == 0 ? Array.Empty<byte>() : new byte[mark.Bytes];
                int copied = CopyBytes(in mark, bytes);
                if (mark.Bytes > 0 && copied == 0)
                {
                    bytes = Array.Empty<byte>();
                    if (mark.IsData) whole = false;
                }
                BusTransferStep step = new BusTransferStep(mark.Record, mark.Start, mark.Member, string.Empty)
                {
                    End = mark.End,
                    LastRecord = mark.LastRecord,
                    Bytes = mark.IsData ? mark.Bytes : 0,
                };
                step.Text = words.StepInWords(in head, in mark, bytes);
                if (!mark.IsData && bytes.Length > 0) step.Raw = bytes;
                transfer.Steps.Add(step);
                if (mark.IsData && bytes.Length > 0)
                {
                    (mark.Member < 0 ? transfer.DataToDevice : transfer.DataFromDevice)!.AddRange(bytes);
                }
            }
            if (head.StepsNotKept > 0)
            {
                transfer.Steps.Add(new BusTransferStep(head.LastRecord, head.End, head.Member,
                    head.StepsNotKept.ToString(System.Globalization.CultureInfo.InvariantCulture) + " more steps, not kept one by one"));
            }
            if (!whole) transfer.ForgetData();
            words.TransferInWords(in head, transfer);
            return transfer;
        }

        // Bytes that fell out of the store go from a transfer read earlier too, so memory stays bounded.
        private void ForgetGoneBytes(BusTransfer transfer, int id)
        {
            if (transfer.DataFromDevice == null) return;
            ReadOnlySpan<BusTransferMark> marks = StepsOf(id);
            for (int i = 0; i < marks.Length; i++)
            {
                if (marks[i].IsData && marks[i].Bytes > 0)
                {
                    if (marks[i].BytesAt < _byteCount - ByteCapacity) transfer.ForgetData();
                    return;
                }
            }
        }
    }
}
