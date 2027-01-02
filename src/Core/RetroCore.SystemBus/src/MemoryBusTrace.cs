//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Globalization;
using RetroCore.Abstractions;
using RetroCore.Abstractions.Diagnostics;
using RetroCore.Abstractions.Memory;

namespace RetroCore.SystemBus
{
    /// <summary>
    /// The memory bus's one trace, for the <c>bus.*</c> commands and the MCP tools: every CPU and
    /// DMA read, write, instruction fetch and port access the bus reports, with its address, its
    /// value and, on a bus with memory spaces, its space.
    /// </summary>
    /// <remarks>
    /// <para><b>Cost while off: nothing.</b> The bus reports accesses through its one memory
    /// streamer slot (<see cref="ISystemBus.MemoryStreamer"/>). This trace sits in that slot only
    /// while it records; with it out of the slot, the bus pays the one null check it always paid
    /// and the CPU keeps its direct path to RAM.</para>
    /// <para><b>Cost while on.</b> The bus closes the CPU's direct path to RAM while anything is in
    /// the slot (decision O3 of the bus tracing design: accepted, since tracing is switched on
    /// only to debug), so every RAM access takes the slow path and calls this trace. A filter
    /// turns away what it does not want after a mask test and, with <c>addr:</c>, a walk of the
    /// few ranges given.</para>
    /// <para><b>Sharing the slot.</b> Whatever was in the slot when the trace went in (a window's
    /// streamer, a test's) is kept and handed every access too, so nothing is unplugged. A window
    /// that opens later does the same with this trace. When the trace goes off while a window
    /// sits above it, it stays in the chain passing accesses on and recording nothing, and the
    /// window drops it when it closes.</para>
    /// <para>The streamer does not say how wide an access was: a record holds the value as the
    /// bus reported it (a byte for byte accesses, the whole word for wider ones).</para>
    /// <para>Record fields: Address = the address (or port number), Value = the data, Member =
    /// the memory space number, or -1 for a flat bus and for ports.</para>
    /// </remarks>
    public sealed class MemoryBusTrace : IMemoryStreamer, IBusTraceSource, IBusFilterFields
    {
        // The keys this bus's own recording test takes as keeping terms.
        private static readonly string[] s_ownFilterKeys = { "addr", "address", "kind", "space", "by" };

        // What this bus can filter on, in the order of the Field* constants. The number of kind: is the bit number of
        // the BusActivityKind.
        private static readonly BusFilterField[] s_filterFields =
        {
            BusFilterField.OfNames("kind", "what happened", new[]
            {
                new BusFilterValue("read", (long)BusActivityKind.Read, "memory is read"),
                new BusFilterValue("write", (long)BusActivityKind.Write, "memory is written"),
                new BusFilterValue("fetch", (long)BusActivityKind.Execute, "an instruction is read", "execute"),
                new BusFilterValue("in", (long)BusActivityKind.IoRead, "a port is read"),
                new BusFilterValue("out", (long)BusActivityKind.IoWrite, "a port is written"),
                new BusFilterValue("io", (long)(BusActivityKind.IoRead | BusActivityKind.IoWrite), "a port is read or written"),
                new BusFilterValue("dma", (long)BusActivityKind.Dma, "a chip moves data by itself"),
                new BusFilterValue("mem", (long)(BusActivityKind.Read | BusActivityKind.Write | BusActivityKind.Execute), "memory is read, written or fetched from", "memory"),
            }),
            BusFilterField.OfHex("addr", "the address, or the port number of a port access", 0, uint.MaxValue, "address"),
            BusFilterField.OfHex("value", "the value read or written", 0, uint.MaxValue, "data"),
            BusFilterField.OfDecimal("space", "the number of the address space, on a machine that has several", 0, 63),
            BusFilterField.OfDecimal("by", "who made the access: 0 is the processor, another number a chip that reads memory by itself", 0, 63, "who"),
        };

        private const int FieldKind = 0;
        private const int FieldAddress = 1;
        private const int FieldValue = 2;
        private const int FieldSpace = 3;
        private const int FieldBy = 4;

        private readonly ISystemBus _bus;
        private readonly BusTraceClock? _clock;
        private readonly List<BusTraceFilterTerm> _terms = new List<BusTraceFilterTerm>();
        private BusTraceRecorder? _recorder;
        private IMemoryStreamer? _next;
        private uint[] _rangeFirst = Array.Empty<uint>();
        private uint[] _rangeLast = Array.Empty<uint>();
        private int _kindMask = (int)AllKinds;
        private ulong _spaceMask = ulong.MaxValue;
        private bool _flatWanted = true;
        // Bit 0 is the processor, the others the chips by number.
        private ulong _byMask = ulong.MaxValue;
        private string _filterText = string.Empty;
        private bool _on;
        private bool _inSlot;

        /// <summary>
        /// The kinds this bus records.
        /// </summary>
        public const BusActivityKind AllKinds = BusActivityKind.Read | BusActivityKind.Write | BusActivityKind.Execute
            | BusActivityKind.IoRead | BusActivityKind.IoWrite | BusActivityKind.Dma;

        /// <summary>
        /// Builds the trace of one bus.
        /// </summary>
        /// <param name="name">
        /// The bus's registered name, normally "Memory".
        /// </param>
        /// <param name="bus">
        /// The bus.
        /// </param>
        /// <param name="clock">
        /// What stamps each record with a time; null stamps 0.
        /// </param>
        public MemoryBusTrace(string name, ISystemBus bus, BusTraceClock? clock)
        {
            Name = name ?? throw new ArgumentNullException(nameof(name));
            _bus = bus ?? throw new ArgumentNullException(nameof(bus));
            _clock = clock;
        }

        /// <inheritdoc/>
        public string Name { get; }

        /// <inheritdoc/>
        public bool IsTracing => _on;

        /// <summary>
        /// Gets whether this trace sits in the bus's streamer slot (or in a chain below a window's
        /// streamer). For tests of the "costs nothing while off" rule.
        /// </summary>
        public bool IsInSlot => _inSlot;

        /// <summary>
        /// Always true: the bus calls this only while it is in the slot, and while off it still
        /// passes accesses on to the streamer below it.
        /// </summary>
        public bool IsEnabled => true;

        /// <inheritdoc/>
        public BusTraceRecorder Recorder => _recorder ??= new BusTraceRecorder();

        /// <inheritdoc/>
        public string FilterText => _filterText;

        /// <inheritdoc/>
        public string FilterHelp =>
            "addr:<hex address or range, e.g. 400-4FF; also matches port numbers>  " +
            "kind:read,write,fetch,in,out,io,dma  space:<space name or number, e.g. obio>  " +
            "by:cpu or by:<chip that reads memory by itself, e.g. VIC-II>. Example: addr:D000-D3FF kind:write";

        /// <inheritdoc/>
        public void SetTracing(bool on)
        {
            if (on == _on)
            {
                return;
            }
            if (on)
            {
                _ = Recorder;
                _on = true;
                if (!_inSlot)
                {
                    _next = _bus.MemoryStreamer;
                    _inSlot = true;
                    _bus.MemoryStreamer = this;
                }
                return;
            }

            _on = false;
            if (_inSlot && ReferenceEquals(_bus.MemoryStreamer, this))
            {
                IMemoryStreamer? next = _next;
                _next = null;
                _inSlot = false;
                _bus.MemoryStreamer = next;
            }
        }

        /// <inheritdoc/>
        public bool TrySetFilter(string? text, out string error)
        {
            List<BusTraceFilterTerm> terms = new List<BusTraceFilterTerm>();
            if (!BusTraceFilterText.TryParse(text, terms, out error))
            {
                return false;
            }
            // This bus's own test gets the keeping terms on its own keys; the one filter every bus shares gets the rest.
            List<BusTraceFilterTerm> own = new List<BusTraceFilterTerm>();
            if (!BusRecordFilter.TryCompileForRecording(terms, this, s_ownFilterKeys, own, out BusRecordFilter? shared, out error))
            {
                return false;
            }
            for (int i = 0; i < own.Count; i++)
            {
                if (!CheckTerm(own[i], out error))
                {
                    return false;
                }
            }
            _terms.Clear();
            _terms.AddRange(own);
            Recorder.Filter = shared;
            _filterText = text == null ? string.Empty : text.Trim();
            Compile();
            return true;
        }

        /// <inheritdoc/>
        public IReadOnlyList<BusFilterField> FilterFields => s_filterFields;

        /// <inheritdoc/>
        public long FilterFieldValue(in BusTraceRecord record, int field)
        {
            // A record holds the address (or the port), the value, the kind, the address space as its member and
            // the number of the chip that made the access (0 for the processor).
            switch (field)
            {
                case FieldKind:
                    return record.Kind == BusActivityKind.None ? BusRecordFilter.NoValue : System.Numerics.BitOperations.TrailingZeroCount((uint)record.Kind);
                case FieldAddress: return record.Address;
                case FieldValue: return record.Value;
                case FieldSpace: return record.Member;
                case FieldBy: return record.Chip;
                default: return BusRecordFilter.NoValue;
            }
        }

        /// <inheritdoc/>
        public string DescribeRecord(in BusTraceRecord record)
        {
            string where;
            if (record.Kind == BusActivityKind.IoRead || record.Kind == BusActivityKind.IoWrite)
            {
                where = "port " + record.Address.ToString("X4", CultureInfo.InvariantCulture) + "h";
            }
            else
            {
                where = record.Address.ToString(record.Address > 0xFFFFFF ? "X8" : record.Address > 0xFFFF ? "X6" : "X4", CultureInfo.InvariantCulture) + "h";
                string space = SpaceName(record.Member);
                if (space.Length > 0)
                {
                    where = space + " " + where;
                }
            }
            string who = record.Chip > 0 ? MemoryBusActivitySource.NameOfChip(_bus, record.Chip) + " " : string.Empty;
            return who + KindWord(record.Kind) + " " + where + " = " + record.Value.ToString("X2", CultureInfo.InvariantCulture) + "h";
        }

        /// <inheritdoc/>
        public void RecordMemoryAccess(uint address, uint value, MemoryAccessType accessType)
        {
            RecordMemoryAccess(address, value, accessType, MemoryAccessEvent.NoSpace);
        }

        /// <inheritdoc/>
        public void RecordMemoryAccess(uint address, uint value, MemoryAccessType accessType, int space)
        {
            if (_on)
            {
                Take(address, value, accessType, space, 0);
            }
            _next?.RecordMemoryAccess(address, value, accessType, space);
        }

        /// <inheritdoc/>
        public void RecordChipAccess(uint address, uint value, MemoryAccessType accessType, int space, int chip)
        {
            if (_on)
            {
                Take(address, value, accessType, space, chip);
            }
            _next?.RecordChipAccess(address, value, accessType, space, chip);
        }

        /// <summary>
        /// A window's streamer that sat above this trace is closing and asks what to put back in
        /// the slot: this trace while it records, otherwise whatever was below it (and the trace
        /// leaves the chain).
        /// </summary>
        /// <returns>
        /// The streamer to put in the slot.
        /// </returns>
        internal IMemoryStreamer? StreamerToRestore()
        {
            if (_on)
            {
                return this;
            }
            IMemoryStreamer? next = _next;
            _next = null;
            _inSlot = false;
            return next;
        }

        // One access while recording: the kind, the space and the address must all pass.
        private void Take(uint address, uint value, MemoryAccessType accessType, int space, int chip)
        {
            BusActivityKind kind = KindOf(accessType);
            // An access of a chip is a read or a write, and DMA as well.
            BusActivityKind wanted = chip > 0 ? kind | BusActivityKind.Dma : kind;
            if (((int)wanted & _kindMask) == 0 || (chip < 64 && (_byMask & (1UL << chip)) == 0))
            {
                return;
            }
            if (space < 0)
            {
                if (!_flatWanted)
                {
                    return;
                }
            }
            else if (space < 64 && (_spaceMask & (1UL << space)) == 0)
            {
                return;
            }
            uint[] first = _rangeFirst;
            if (first.Length > 0)
            {
                uint[] last = _rangeLast;
                bool inside = false;
                for (int i = 0; i < first.Length; i++)
                {
                    if (address >= first[i] && address <= last[i])
                    {
                        inside = true;
                        break;
                    }
                }
                if (!inside)
                {
                    return;
                }
            }
            BusTraceClock? clock = _clock;
            _recorder!.Add(clock != null ? clock() : 0, address, value, kind, space, chip);
        }

        // A term this bus knows, with values it can read.
        private bool CheckTerm(in BusTraceFilterTerm term, out string error)
        {
            error = string.Empty;
            string[] values = term.Values;
            switch (term.Key)
            {
                case "addr":
                case "address":
                    for (int v = 0; v < values.Length; v++)
                    {
                        if (!BusTraceFilterText.TryParseHexRange(values[v], out _, out _))
                        {
                            error = "'" + values[v] + "' is not an address or address range; write hex, for example 400 or D000-D3FF.";
                            return false;
                        }
                    }
                    return true;
                case "kind":
                    for (int v = 0; v < values.Length; v++)
                    {
                        if (KindOfWord(values[v]) == BusActivityKind.None)
                        {
                            error = "'" + values[v] + "' is not a kind the memory bus records; use read, write, fetch, in, out, io or dma.";
                            return false;
                        }
                    }
                    return true;
                case "space":
                    for (int v = 0; v < values.Length; v++)
                    {
                        if (SpaceNumber(values[v]) < 0)
                        {
                            error = "This memory bus has no space '" + values[v] + "'" + SpaceList() + ".";
                            return false;
                        }
                    }
                    return true;
                case "by":
                    for (int v = 0; v < values.Length; v++)
                    {
                        if (ChipNumber(values[v]) < 0)
                        {
                            error = "'" + values[v] + "' does not use this memory bus; write cpu"
                                + (_bus.ChipsOnBus.Count == 0 ? string.Empty : ", " + string.Join(", ", _bus.ChipsOnBus)) + ".";
                            return false;
                        }
                    }
                    return true;
                default:
                    error = "The memory bus filter knows addr:, kind:, space: and by:; '" + term.Key + ":' is not one of them.";
                    return false;
            }
        }

        // Turns the terms into the kind mask, the space mask and the address ranges. Several
        // addr: terms must all match, so their ranges are kept only where they overlap.
        private void Compile()
        {
            int kindMask = (int)AllKinds;
            ulong spaceMask = ulong.MaxValue;
            ulong byMask = ulong.MaxValue;
            bool flat = true;
            List<uint> first = new List<uint>();
            List<uint> last = new List<uint>();
            bool anyAddr = false;
            for (int i = 0; i < _terms.Count; i++)
            {
                BusTraceFilterTerm term = _terms[i];
                string[] values = term.Values;
                if (term.Key == "kind")
                {
                    int mask = 0;
                    for (int v = 0; v < values.Length; v++)
                    {
                        mask |= (int)KindOfWord(values[v]);
                    }
                    kindMask &= mask;
                }
                else if (term.Key == "by")
                {
                    ulong mask = 0;
                    for (int v = 0; v < values.Length; v++)
                    {
                        mask |= 1UL << ChipNumber(values[v]);
                    }
                    byMask &= mask;
                }
                else if (term.Key == "space")
                {
                    ulong mask = 0;
                    for (int v = 0; v < values.Length; v++)
                    {
                        int n = SpaceNumber(values[v]);
                        if (n < 64)
                        {
                            mask |= 1UL << n;
                        }
                    }
                    spaceMask &= mask;
                    flat = false;
                }
                else
                {
                    List<uint> f = new List<uint>();
                    List<uint> l = new List<uint>();
                    for (int v = 0; v < values.Length; v++)
                    {
                        BusTraceFilterText.TryParseHexRange(values[v], out uint a, out uint b);
                        if (!anyAddr)
                        {
                            f.Add(a);
                            l.Add(b);
                            continue;
                        }
                        for (int k = 0; k < first.Count; k++)
                        {
                            uint lo = a > first[k] ? a : first[k];
                            uint hi = b < last[k] ? b : last[k];
                            if (lo <= hi)
                            {
                                f.Add(lo);
                                l.Add(hi);
                            }
                        }
                    }
                    first = f;
                    last = l;
                    anyAddr = true;
                }
            }
            _kindMask = kindMask;
            _spaceMask = spaceMask;
            _byMask = byMask;
            _flatWanted = flat;
            if (anyAddr && first.Count == 0)
            {
                // Two addr: terms with no address in common: nothing can match, so no kind is
                // wanted, which turns every access away at the first test.
                _kindMask = 0;
            }
            _rangeFirst = first.ToArray();
            _rangeLast = last.ToArray();
        }

        // 0 for the processor, the number of a chip by its name, or -1.
        private int ChipNumber(string word)
        {
            if (string.Equals(word, "cpu", StringComparison.OrdinalIgnoreCase)) return 0;
            IReadOnlyList<string> chips = _bus.ChipsOnBus;
            for (int i = 0; i < chips.Count && i < 63; i++)
            {
                if (string.Equals(chips[i], word, StringComparison.OrdinalIgnoreCase)) return i + 1;
            }
            return -1;
        }

        // The number of a named or numbered space, or -1.
        private int SpaceNumber(string word)
        {
            IReadOnlyList<IMemorySpace>? spaces = _bus.MemorySpaces;
            int count = spaces != null ? spaces.Count : 0;
            if (int.TryParse(word, NumberStyles.None, CultureInfo.InvariantCulture, out int n))
            {
                return n < count ? n : -1;
            }
            for (int i = 0; i < count; i++)
            {
                if (string.Equals(spaces![i].Name, word, StringComparison.OrdinalIgnoreCase))
                {
                    return i;
                }
            }
            return -1;
        }

        // ": its spaces are OBMEM, OBIO" or " (it has one flat map)".
        private string SpaceList()
        {
            IReadOnlyList<IMemorySpace>? spaces = _bus.MemorySpaces;
            if (spaces == null || spaces.Count == 0)
            {
                return " (it has one flat map, so space: does not apply)";
            }
            System.Text.StringBuilder sb = new System.Text.StringBuilder("; its spaces are ");
            for (int i = 0; i < spaces.Count; i++)
            {
                if (i > 0) sb.Append(", ");
                sb.Append(spaces[i].Name);
            }
            return sb.ToString();
        }

        // The space's name, "space N" when the bus has none by that number, empty for a flat bus.
        private string SpaceName(int space)
        {
            if (space < 0)
            {
                return string.Empty;
            }
            IReadOnlyList<IMemorySpace>? spaces = _bus.MemorySpaces;
            if (spaces != null && space < spaces.Count)
            {
                return spaces[space].Name;
            }
            return "space " + space.ToString(CultureInfo.InvariantCulture);
        }

        // The bus's access type as one kind; a debugger's read is not traffic.
        private static BusActivityKind KindOf(MemoryAccessType type)
        {
            if ((type & MemoryAccessType.Debug) != 0) return BusActivityKind.None;
            if ((type & MemoryAccessType.Execute) != 0) return BusActivityKind.Execute;
            if ((type & MemoryAccessType.DMA) != 0) return BusActivityKind.Dma;
            if ((type & MemoryAccessType.IOWrite) != 0) return BusActivityKind.IoWrite;
            if ((type & MemoryAccessType.IORead) != 0) return BusActivityKind.IoRead;
            if ((type & MemoryAccessType.Write) != 0) return BusActivityKind.Write;
            if ((type & MemoryAccessType.Read) != 0) return BusActivityKind.Read;
            return BusActivityKind.None;
        }

        // The kind a filter word means, or None.
        private static BusActivityKind KindOfWord(string word)
        {
            switch (word.ToLowerInvariant())
            {
                case "read": return BusActivityKind.Read;
                case "write": return BusActivityKind.Write;
                case "fetch":
                case "execute": return BusActivityKind.Execute;
                case "in": return BusActivityKind.IoRead;
                case "out": return BusActivityKind.IoWrite;
                case "io": return BusActivityKind.IoRead | BusActivityKind.IoWrite;
                case "dma": return BusActivityKind.Dma;
                case "mem":
                case "memory": return BusActivityKind.Read | BusActivityKind.Write | BusActivityKind.Execute;
                default: return BusActivityKind.None;
            }
        }

        // "read", "write", "fetch", "port in", "port out", "DMA".
        private static string KindWord(BusActivityKind kind)
        {
            switch (kind)
            {
                case BusActivityKind.Read: return "read ";
                case BusActivityKind.Write: return "write";
                case BusActivityKind.Execute: return "fetch";
                case BusActivityKind.IoRead: return "in   ";
                case BusActivityKind.IoWrite: return "out  ";
                case BusActivityKind.Dma: return "DMA  ";
                default: return BusActivityKinds.NameOf(kind);
            }
        }
    }
}
