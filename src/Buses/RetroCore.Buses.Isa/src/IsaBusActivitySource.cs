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
using RetroCore.Abstractions.Bus;
using RetroCore.Abstractions.Diagnostics;

namespace RetroCore.Buses.Isa
{
    /// <summary>
    /// What the cards on one ISA bus do, as a trace: each card's port reads and writes, each
    /// change of an interrupt line a card drives, and each change of a DMA request a card makes,
    /// all named by slot and card.
    /// </summary>
    /// <remarks>
    /// <para>One instance per bus (<see cref="IsaBus.Activity"/>), registered by the machine. The
    /// CLI, the MCP and the bus activity window all use it, so its on/off switch and its filter
    /// are one state.</para>
    /// <para><b>Cost while off.</b> Port traffic is seen through the system bus's own I/O hook
    /// (<see cref="ISystemBus.IOAccessed"/>), which this source joins only while recording, so a
    /// port access pays nothing extra. An interrupt line or DMA request change pays one flag check
    /// in the slot.</para>
    /// <para><b>Cost while on.</b> A port access is one look-up in a table of 64K bytes that holds,
    /// for each port, the slot whose card claimed it, already narrowed by the filter; a port no
    /// card claimed, or the filter turned away, stops there.</para>
    /// <para>Only ports a card claimed (<see cref="IIsaCard.GetResources"/>) are recorded, not the
    /// motherboard's own chips. Memory windows, DMA bytes and the interrupt vector the 8259 hands
    /// out are not traced yet.</para>
    /// <para>Positions for the heat map: ports 0000h-FFFFh, then the interrupt lines (from
    /// <see cref="IrqPositionBase"/>) and the DMA channels (from <see cref="DmaPositionBase"/>).
    /// </para>
    /// </remarks>
    public sealed class IsaBusActivitySource : BusActivitySourceBase, IBusTraceSource
    {
        private readonly IsaBus _bus;
        private readonly IOAccessedHandler _ioHandler;
        private readonly List<BusTraceFilterTerm> _terms = new List<BusTraceFilterTerm>();
        private readonly string[] _slotNames;
        private BusTraceRecorder? _recorder;
        private byte[]? _portSlot;          // port -> slot number whose card claimed it, 0 = record nothing
        private int _kindMask = (int)AllKinds;
        private ulong _slotMask = ulong.MaxValue;
        private string _filterText = string.Empty;
        private bool _on;

        /// <summary>
        /// The heat-map position of interrupt line 0; line N is at this plus N.
        /// </summary>
        public const ulong IrqPositionBase = 0x10000;

        /// <summary>
        /// The heat-map position of DMA channel 0; channel N is at this plus N.
        /// </summary>
        public const ulong DmaPositionBase = 0x10010;

        /// <summary>
        /// The kinds this bus records: port reads and writes, interrupt lines (as control-line
        /// changes) and DMA requests.
        /// </summary>
        public const BusActivityKind AllKinds = BusActivityKind.IoRead | BusActivityKind.IoWrite | BusActivityKind.Control | BusActivityKind.Dma;

        private const int PortCount = 0x10000;
        private const ulong PositionCount = 0x10020;

        // A data value pushed for the heat map carries its slot in the top byte, so the
        // recent-events list can name the card.
        private const int SlotShift = 24;

        /// <summary>
        /// Builds the source of one bus.
        /// </summary>
        /// <param name="bus">
        /// The bus.
        /// </param>
        internal IsaBusActivitySource(IsaBus bus)
            : base("ISA", "Port", PositionCount, AllKinds)
        {
            _bus = bus;
            _ioHandler = OnIoAccessed;
            _slotNames = new string[bus.SlotCount + 1];
        }

        /// <summary>
        /// Gets or sets what stamps each record with a time, for example the CPU's cycle count.
        /// Null stamps every record with 0.
        /// </summary>
        public BusTraceClock? Clock { get; set; }

        /// <inheritdoc/>
        public bool IsTracing => _on;

        /// <inheritdoc/>
        public BusTraceRecorder Recorder => _recorder ??= new BusTraceRecorder();

        /// <inheritdoc/>
        public string FilterText => _filterText;

        /// <inheritdoc/>
        public string FilterHelp =>
            "card:<slot number, card id or part of its name>  port:<hex port or range, e.g. 3F8-3FF>  kind:io,in,out,irq,dma. " +
            "port: limits only the I/O records. Example: card:2 kind:io,irq";

        /// <inheritdoc/>
        public void SetTracing(bool on)
        {
            if (on == _on)
            {
                return;
            }
            ISystemBus systemBus = _bus.Board.Bus;
            if (on)
            {
                _ = Recorder;
                Rebuild();
                _on = true;
                systemBus.IOAccessed += _ioHandler;
            }
            else
            {
                _on = false;
                systemBus.IOAccessed -= _ioHandler;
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
            for (int i = 0; i < terms.Count; i++)
            {
                if (!CheckTerm(terms[i], out error))
                {
                    return false;
                }
            }

            _terms.Clear();
            _terms.AddRange(terms);
            _filterText = text == null ? string.Empty : text.Trim();
            Compile();
            return true;
        }

        /// <inheritdoc/>
        public string DescribeRecord(in BusTraceRecord record)
        {
            return DescribeSlot(record.Member) + ": " + DescribeEvent(record.Address, record.Kind, record.Value);
        }

        /// <inheritdoc/>
        public override string DescribePosition(ulong position)
        {
            if (position >= DmaPositionBase)
            {
                return "DMA channel " + (position - DmaPositionBase).ToString(CultureInfo.InvariantCulture);
            }
            if (position >= IrqPositionBase)
            {
                return "IRQ " + (position - IrqPositionBase).ToString(CultureInfo.InvariantCulture);
            }
            return "port " + position.ToString("X4", CultureInfo.InvariantCulture) + "h";
        }

        /// <inheritdoc/>
        public override string DescribeSample(BusActivitySample sample)
        {
            int slot = (int)(sample.Value >> SlotShift);
            uint value = sample.Value & 0x00FFFFFF;
            uint address;
            if (sample.Position >= DmaPositionBase)
            {
                address = (uint)(sample.Position - DmaPositionBase);
            }
            else if (sample.Position >= IrqPositionBase)
            {
                address = (uint)(sample.Position - IrqPositionBase);
            }
            else
            {
                address = (uint)sample.Position;
            }
            return DescribeSlot(slot) + ": " + DescribeEvent(address, sample.Kind, value);
        }

        /// <inheritdoc/>
        protected override void OnAttach()
        {
            // Nothing to hook: what is recorded follows the one on/off switch (SetTracing), not
            // whether a window is watching. While a window is attached, recorded events also go
            // to its heat map.
        }

        /// <inheritdoc/>
        protected override void OnDetach()
        {
        }

        /// <summary>
        /// Records a change of an interrupt line a card drives. The slot calls this only while
        /// recording and only when the card's own level on the line changed.
        /// </summary>
        /// <param name="slot">
        /// The slot's number.
        /// </param>
        /// <param name="line">
        /// The line.
        /// </param>
        /// <param name="level">
        /// True when the card now drives it.
        /// </param>
        internal void RecordIrq(int slot, int line, bool level)
        {
            if ((_kindMask & (int)BusActivityKind.Control) == 0 || (_slotMask & (1UL << slot)) == 0)
            {
                return;
            }
            Record((uint)line, level ? 1u : 0u, BusActivityKind.Control, slot, IrqPositionBase + (uint)line);
        }

        /// <summary>
        /// Records a change of a DMA request a card makes. The slot calls this only while
        /// recording and only when the card's own request on the channel changed.
        /// </summary>
        /// <param name="slot">
        /// The slot's number.
        /// </param>
        /// <param name="channel">
        /// The DMA channel.
        /// </param>
        /// <param name="level">
        /// True when the card now asks for a transfer.
        /// </param>
        internal void RecordDma(int slot, int channel, bool level)
        {
            if ((_kindMask & (int)BusActivityKind.Dma) == 0 || (_slotMask & (1UL << slot)) == 0)
            {
                return;
            }
            Record((uint)channel, level ? 1u : 0u, BusActivityKind.Dma, slot, DmaPositionBase + (uint)channel);
        }

        /// <summary>
        /// A card went into a slot or came out: the slot's name is kept for the records (the last
        /// card's name stays after it comes out, so older records still name it), and the port
        /// table is built again while recording.
        /// </summary>
        /// <param name="slot">
        /// The slot's number.
        /// </param>
        /// <param name="cardName">
        /// The card's name, or null when the slot was emptied.
        /// </param>
        internal void CardsChanged(int slot, string? cardName)
        {
            if (cardName != null)
            {
                _slotNames[slot] = cardName;
            }
            Compile();
        }

        // The system bus's I/O hook: one look-up says whether a card claimed the port and the
        // filter wants it.
        private void OnIoAccessed(ushort port, byte value, bool isWrite, string deviceName)
        {
            byte[]? table = _portSlot;
            if (table == null)
            {
                return;
            }
            int slot = table[port];
            if (slot == 0)
            {
                return;
            }
            BusActivityKind kind = isWrite ? BusActivityKind.IoWrite : BusActivityKind.IoRead;
            if ((_kindMask & (int)kind) == 0)
            {
                return;
            }
            Record(port, value, kind, slot, port);
        }

        // Stores one event, and hands it to the heat map while a window watches.
        private void Record(uint address, uint value, BusActivityKind kind, int slot, ulong position)
        {
            BusTraceClock? clock = Clock;
            ulong time = clock != null ? clock() : 0;
            _recorder!.Add(time, address, value, kind, slot);
            if (Map != null)
            {
                Push(position, kind, value | ((uint)slot << SlotShift));
            }
        }

        // A term is one this bus knows, with values it can read. A card term must name a card
        // that is in a slot now.
        private bool CheckTerm(in BusTraceFilterTerm term, out string error)
        {
            error = string.Empty;
            string[] values = term.Values;
            switch (term.Key)
            {
                case "card":
                case "slot":
                    for (int v = 0; v < values.Length; v++)
                    {
                        if (MatchSlots(values[v]) == 0)
                        {
                            error = "No card in the ISA slots is '" + values[v] + "' (give a slot number, a card id or part of a card's name).";
                            return false;
                        }
                    }
                    return true;
                case "port":
                    for (int v = 0; v < values.Length; v++)
                    {
                        if (!BusTraceFilterText.TryParseHexRange(values[v], out uint first, out uint last) || last >= PortCount)
                        {
                            error = "'" + values[v] + "' is not a port or port range; write hex, for example 3F8 or 3F8-3FF (up to FFFF).";
                            return false;
                        }
                    }
                    return true;
                case "kind":
                    for (int v = 0; v < values.Length; v++)
                    {
                        if (KindOf(values[v]) == BusActivityKind.None)
                        {
                            error = "'" + values[v] + "' is not a kind the ISA bus records; use io, in, out, irq or dma.";
                            return false;
                        }
                    }
                    return true;
                default:
                    error = "The ISA bus filter knows card:, port: and kind:; '" + term.Key + ":' is not one of them.";
                    return false;
            }
        }

        // Turns the filter terms into the kind mask, the slot mask and, while recording, the
        // port table. Also run when a card goes in or out, since card terms name cards.
        private void Compile()
        {
            int kindMask = (int)AllKinds;
            ulong slotMask = ulong.MaxValue;
            for (int i = 0; i < _terms.Count; i++)
            {
                BusTraceFilterTerm term = _terms[i];
                if (term.Key == "kind")
                {
                    int mask = 0;
                    for (int v = 0; v < term.Values.Length; v++)
                    {
                        mask |= (int)KindOf(term.Values[v]);
                    }
                    kindMask &= mask;
                }
                else if (term.Key == "card" || term.Key == "slot")
                {
                    ulong mask = 0;
                    for (int v = 0; v < term.Values.Length; v++)
                    {
                        mask |= MatchSlots(term.Values[v]);
                    }
                    slotMask &= mask;
                }
            }
            _kindMask = kindMask;
            _slotMask = slotMask;
            if (_on)
            {
                Rebuild();
            }
        }

        // Fills the port table: each port a fitted card claimed, of a slot the filter takes, and
        // inside every port term, holds that slot's number.
        private void Rebuild()
        {
            byte[] table = _portSlot ?? new byte[PortCount];
            Array.Clear(table);
            List<IsaCardPlan> plans = _bus.GetPlans();
            for (int p = 0; p < plans.Count; p++)
            {
                int slot = plans[p].SlotNumber;
                if (slot > 63 || (_slotMask & (1UL << slot)) == 0)
                {
                    continue;
                }
                IsaResources resources = plans[p].Resources;
                for (int r = 0; r < resources.Count; r++)
                {
                    IsaResource resource = resources[r];
                    if (resource.Kind != IsaResourceKind.IoPorts)
                    {
                        continue;
                    }
                    uint last = resource.Last < PortCount ? resource.Last : PortCount - 1;
                    for (uint port = resource.First; port <= last; port++)
                    {
                        if (PortWanted(port))
                        {
                            table[port] = (byte)slot;
                        }
                    }
                }
            }
            _portSlot = table;
        }

        // True when every port term takes the port (or there is none).
        private bool PortWanted(uint port)
        {
            for (int i = 0; i < _terms.Count; i++)
            {
                BusTraceFilterTerm term = _terms[i];
                if (term.Key != "port")
                {
                    continue;
                }
                bool any = false;
                for (int v = 0; v < term.Values.Length; v++)
                {
                    BusTraceFilterText.TryParseHexRange(term.Values[v], out uint first, out uint last);
                    if (port >= first && port <= last)
                    {
                        any = true;
                        break;
                    }
                }
                if (!any)
                {
                    return false;
                }
            }
            return true;
        }

        // The slots a card term value names: a slot number, a card id, or part of a card's name.
        private ulong MatchSlots(string value)
        {
            ulong mask = 0;
            int count = _bus.SlotCount;
            if (int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out int number))
            {
                return number >= 1 && number <= count && number <= 63 && _bus.CardIn(number) != null ? 1UL << number : 0;
            }
            for (int slot = 1; slot <= count && slot <= 63; slot++)
            {
                IIsaCard? card = _bus.CardIn(slot);
                if (card == null)
                {
                    continue;
                }
                IsaCardAttribute? identity = IsaBus.GetCardAttribute(card.GetType());
                string id = identity != null ? identity.Id : string.Empty;
                string name = _slotNames[slot] ?? string.Empty;
                if (string.Equals(id, value, StringComparison.OrdinalIgnoreCase)
                    || name.IndexOf(value, StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    mask |= 1UL << slot;
                }
            }
            return mask;
        }

        // The kind a filter word means, or None.
        private static BusActivityKind KindOf(string word)
        {
            switch (word.ToLowerInvariant())
            {
                case "io":
                    return BusActivityKind.IoRead | BusActivityKind.IoWrite;
                case "in":
                case "ioread":
                case "read":
                    return BusActivityKind.IoRead;
                case "out":
                case "iowrite":
                case "write":
                    return BusActivityKind.IoWrite;
                case "irq":
                    return BusActivityKind.Control;
                case "dma":
                    return BusActivityKind.Dma;
                default:
                    return BusActivityKind.None;
            }
        }

        // "slot 2 (Serial port (NS16450))".
        private string DescribeSlot(int slot)
        {
            string? name = slot >= 0 && slot < _slotNames.Length ? _slotNames[slot] : null;
            return "slot " + slot.ToString(CultureInfo.InvariantCulture) + (name != null ? " (" + name + ")" : string.Empty);
        }

        // "I/O write 3F8h = 41h", "IRQ 4 raised", "DMA 2 request on".
        private static string DescribeEvent(uint address, BusActivityKind kind, uint value)
        {
            switch (kind)
            {
                case BusActivityKind.IoRead:
                    return "I/O read  " + address.ToString("X4", CultureInfo.InvariantCulture) + "h = " + value.ToString("X2", CultureInfo.InvariantCulture) + "h";
                case BusActivityKind.IoWrite:
                    return "I/O write " + address.ToString("X4", CultureInfo.InvariantCulture) + "h = " + value.ToString("X2", CultureInfo.InvariantCulture) + "h";
                case BusActivityKind.Control:
                    return "IRQ " + address.ToString(CultureInfo.InvariantCulture) + (value != 0 ? " raised" : " lowered");
                case BusActivityKind.Dma:
                    return "DMA " + address.ToString(CultureInfo.InvariantCulture) + (value != 0 ? " request on" : " request off");
                default:
                    return BusActivityKinds.NameOf(kind) + " " + address.ToString("X", CultureInfo.InvariantCulture) + "h = " + value.ToString("X", CultureInfo.InvariantCulture) + "h";
            }
        }
    }
}
