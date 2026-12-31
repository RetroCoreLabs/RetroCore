//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using NUnit.Framework;
using RetroCore.Abstractions.Bus;
using RetroCore.Abstractions.Chips;
using RetroCore.Abstractions.Diagnostics;
using RetroCore.Abstractions.Memory;

namespace RetroCore.SystemBus.Tests
{
    /// <summary>
    /// The bus does for every access exactly what its rules say (<see cref="BusRules"/>): who answers, the value, each
    /// call of a chip, each event and their order, for RAM, ROM, mirrors, overlays, the intercept, chips and addresses
    /// where nothing is, in 8, 16 and 32 bits and both byte orders. The map and everything that listens change all the time in between.
    /// </summary>
    [TestFixture]
    public class BusAgainstItsRulesTests
    {
        // Everything lies in the first 128 KB, so parts often overlap, and at the end of the address space.
        private const uint Span = 0x20000;

        /// <summary>
        /// Runs the same random work on the bus and on its rules.
        /// </summary>
        /// <param name="seed">
        /// The start of the random numbers.
        /// </param>
        /// <param name="addressBits">
        /// The address lines of the bus.
        /// </param>
        /// <param name="bigEndian">
        /// The byte order.
        /// </param>
        [Test]
        public void EveryAccess_IsAsTheRulesSay([Range(1, 12)] int seed, [Values(16, 24, 32)] int addressBits, [Values] bool bigEndian)
        {
            Random random = new Random(seed * 1000 + addressBits + (bigEndian ? 1 : 0));
            Pair pair = new Pair(addressBits, bigEndian);
            for (int i = 0; i < 4; i++) pair.ChangeMap(random);

            for (int i = 0; i < 6000; i++)
            {
                int what = random.Next(200);
                if (what == 0) pair.ChangeMap(random);
                else if (what == 1) pair.ChangeListeners(random);
                else pair.Access(random);
                pair.Compare($"step {i}");
            }
            pair.CompareMemory();
        }

        // Takes the accesses in one 1 KB window, as an expansion with banked memory does.
        private sealed class Window : IMemoryIntercept
        {
            private readonly RuleNotes _notes;
            private readonly byte[] _cells = new byte[0x400];
            private readonly uint _start;

            public Window(RuleNotes notes, uint start)
            {
                _notes = notes;
                _start = start;
            }

            public bool TryReadMemory(uint address, out byte value)
            {
                _notes.Lines.Add($"window asked {address:X}");
                return TryPeekMemory(address, out value);
            }

            public bool TryPeekMemory(uint address, out byte value)
            {
                uint at = address - _start;
                value = at < _cells.Length ? _cells[at] : (byte)0;
                return at < _cells.Length;
            }

            public bool TryWriteMemory(uint address, byte value)
            {
                uint at = address - _start;
                if (at >= _cells.Length) return false;
                _cells[at] = value;
                // The upper half lets the write through as well.
                return at < 0x200;
            }
        }

        // The bus and its rules with the same things installed.
        private sealed class Pair
        {
            private readonly MemoryMapper _mapper = new MemoryMapper();
            private readonly SystemBus _bus;
            private readonly BusRules _rules = new BusRules();
            private readonly RuleNotes _a = new RuleNotes();
            private readonly RuleNotes _b = new RuleNotes();
            private readonly List<(RuleChip OfBus, RuleChip OfRules)> _chips = new List<(RuleChip, RuleChip)>();
            private readonly List<(byte[] OfBus, byte[] OfRules)> _memory = new List<(byte[], byte[])>();
            private readonly uint _mask;
            private int _names;
            private uint _lastAddress;

            public Pair(int addressBits, bool bigEndian)
            {
                _bus = new SystemBus(_mapper, new IOPortMapper());
                _bus.SetEndian(bigEndian ? Endian.BigEndian : Endian.LittleEndian);
                _bus.SetAddressBusMask(addressBits);
                _mask = addressBits == 32 ? 0xFFFFFFFF : (1u << addressBits) - 1;
                _rules.Mask = _mask;
                _rules.BigEndian = bigEndian;
                _bus.SetUnmappedAccessHandler(_a.OnUnmapped, 0xA5);
                _rules.Unmapped = _b.OnUnmapped;
                _rules.UnmappedDefault = 0xA5;
                _mapper.MemoryAccessed += _a.OnMapper;
                _rules.MapperAccessed = _b.OnMapper;
            }

            public void ChangeMap(Random random)
            {
                switch (random.Next(9))
                {
                    case 0:
                    case 1: AddRange(random); break;
                    case 2: AddOverlay(random); break;
                    case 3:
                    case 4: AddChip(random); break;
                    case 5: SwitchOverlay(random); break;
                    case 6: SwitchOrMoveChip(random); break;
                    case 7: RemoveRange(random); break;
                    default: RemoveChip(random); break;
                }
            }

            public void ChangeListeners(Random random)
            {
                switch (random.Next(5))
                {
                    case 0:
                        bool streams = _bus.MemoryStreamer == null;
                        _bus.MemoryStreamer = streams ? _a : null;
                        _rules.Streamer = streams ? _b : null;
                        break;
                    case 1:
                        if (_rules.Accessed == null)
                        {
                            _bus.MemoryAccessed += _a.OnAccessed;
                            _rules.Accessed = _b.OnAccessed;
                        }
                        else
                        {
                            _bus.MemoryAccessed -= _a.OnAccessed;
                            _rules.Accessed = null;
                        }
                        break;
                    case 2:
                        uint start = Place(random, 0x400);
                        bool off = _rules.Intercept != null;
                        _bus.SetMemoryIntercept(off ? null : new Window(_a, start));
                        _rules.Intercept = off ? null : new Window(_b, start);
                        break;
                    case 3:
                        _mapper.DebuggingEnabled = !_mapper.DebuggingEnabled;
                        _rules.MapperLogs = _mapper.DebuggingEnabled;
                        break;
                    default:
                        _bus.ClearVolatileMemory();
                        foreach (FastMemoryRange range in _rules.Ranges) if (!range.IsReadOnly) Array.Clear(range.Data);
                        foreach (MemoryOverlay overlay in _rules.Overlays) if (!overlay.ReadOnly) Array.Clear(overlay.Data);
                        break;
                }
            }

            public void Access(Random random)
            {
                // Often near the last one, so an answer that was found before is used again after a change.
                uint address = random.Next(3) switch
                {
                    0 => (uint)random.Next((int)Span),
                    1 => _lastAddress + (uint)random.Next(-3, 4),
                    _ => (uint)(random.Next(16) << 13) + (uint)random.Next(-4, 4),
                };
                _lastAddress = address;
                uint value = (uint)random.NextInt64();
                int width = random.Next(7);
                if (width == 6)
                {
                    Assert.That(_bus.PeekMemory(address), Is.EqualTo(_rules.Peek(address)), $"look at {address:X}");
                    return;
                }
                uint? ofBus = Try(_a, width, address, value, _bus);
                uint? ofRules = Try(_b, width, address, value, null);
                Assert.That(ofBus, Is.EqualTo(ofRules), $"kind {width} at {address:X}");
            }

            public void Compare(string when)
            {
                if (_a.Lines.Count != 0 || _b.Lines.Count != 0) Assert.That(_a.Lines, Is.EqualTo(_b.Lines), when);
                _a.Lines.Clear();
                _b.Lines.Clear();
            }

            public void CompareMemory()
            {
                foreach ((byte[] ofBus, byte[] ofRules) in _memory) Assert.That(ofBus, Is.EqualTo(ofRules));
            }

            // Null when a bus error left the access.
            private uint? Try(RuleNotes notes, int width, uint address, uint value, SystemBus? bus)
            {
                try
                {
                    switch (width)
                    {
                        case 0: return bus != null ? bus.ReadMemory(address) : _rules.Read8(address);
                        case 1: return bus != null ? bus.ReadMemory16(address) : _rules.Read16(address);
                        case 2: return bus != null ? bus.ReadMemory32(address) : _rules.Read32(address);
                        case 3:
                            if (bus != null) bus.WriteMemory(address, (byte)value);
                            else _rules.Write8(address, (byte)value);
                            return 0;
                        case 4:
                            if (bus != null) bus.WriteMemory16(address, (ushort)value);
                            else _rules.Write16(address, (ushort)value);
                            return 0;
                        default:
                            if (bus != null) bus.WriteMemory32(address, value);
                            else _rules.Write32(address, value);
                            return 0;
                    }
                }
                catch (NobodyAnswersException)
                {
                    notes.Lines.Add("bus error");
                    return null;
                }
            }

            // Mostly whole 4 KB, sometimes a few bytes, at an address the bus has.
            private uint Place(Random random, uint size)
            {
                uint step = random.Next(3) == 0 ? 0x10u : 0x1000u;
                uint start = (uint)random.Next((int)(Span / step)) * step;
                return Math.Min(start, _mask - size + 1) & _mask;
            }

            private static uint Size(Random random) => random.Next(4) == 0 ? (uint)random.Next(1, 64) * 4 : 0x1000u << random.Next(4);

            private (byte[] OfBus, byte[] OfRules) Bytes(Random random, uint size)
            {
                byte[] bytes = new byte[size];
                random.NextBytes(bytes);
                (byte[], byte[]) pair = (bytes, (byte[])bytes.Clone());
                _memory.Add(pair);
                return pair;
            }

            private void AddRange(Random random)
            {
                uint size = Size(random);
                bool mirrored = size >= 0x1000 && random.Next(3) == 0;
                (byte[] ofBus, byte[] ofRules) = Bytes(random, mirrored ? size >> random.Next(1, 4) : size);
                uint start = Place(random, size);
                bool rom = random.Next(3) == 0;
                _bus.InstallFastMemory(start, start + size - 1, ofBus, rom, "range" + _names++);
                _rules.Ranges.Add(new FastMemoryRange(start, start + size - 1, ofRules, mirrored ? (uint)ofRules.Length - 1 : 0xFFFFFFFF, rom));
            }

            private void RemoveRange(Random random)
            {
                if (_rules.Ranges.Count < 3) return;
                uint start = _rules.Ranges[random.Next(_rules.Ranges.Count)].StartAddress;
                _bus.RemoveFastMemory(start);
                _rules.Ranges.RemoveAll(range => range.StartAddress == start);
            }

            private void AddOverlay(Random random)
            {
                uint size = Size(random);
                (byte[] ofBus, byte[] ofRules) = Bytes(random, size);
                uint start = Place(random, size);
                bool readOnly = random.Next(3) != 0, enabled = random.Next(2) == 0, ends = random.Next(4) == 0, drops = random.Next(4) == 0;
                string name = "overlay" + _names++;
                _bus.InstallOverlay(start, start + size - 1, ofBus, readOnly, name, enabled, ends, drops);
                _rules.Overlays.Add(new MemoryOverlay
                {
                    StartAddress = start,
                    EndAddress = start + size - 1,
                    Data = ofRules,
                    ReadOnly = readOnly,
                    Enabled = enabled,
                    DisableOnWrite = ends,
                    DropsWrites = drops,
                    Name = name,
                });
            }

            private void SwitchOverlay(Random random)
            {
                if (_rules.Overlays.Count == 0) return;
                int which = random.Next(_rules.Overlays.Count);
                MemoryOverlay overlay = _rules.Overlays[which];
                overlay.Enabled = !_bus.IsOverlayEnabled(overlay.Name);
                _rules.Overlays[which] = overlay;
                _bus.SetOverlayEnabled(overlay.Name, overlay.Enabled);
            }

            private void AddChip(Random random)
            {
                uint size = Size(random);
                uint start = Place(random, size);
                RuleShape shape = (RuleShape)Math.Max(0, random.Next(-3, 3));
                string name = "chip" + _names++;
                int kind = random.Next(4);
                (RuleChip, RuleChip) pair = (Make(_a), Make(_b));
                _chips.Add(pair);
                _mapper.InstallDevice(pair.Item1, name);
                _rules.Devices.Add(pair.Item2);

                RuleChip Make(RuleNotes notes) => kind switch
                {
                    0 => new WordRuleChip(notes, name, start, start + size - 1, shape),
                    1 => new TellingRuleChip(notes, name, start, start + size - 1, shape),
                    2 => new LongRuleChip(notes, name, start, start + size - 1, shape),
                    _ => new RuleChip(notes, name, start, start + size - 1, shape),
                };
            }

            // On or off by the bus or on the chip itself; one that tells of it can also get another address.
            private void SwitchOrMoveChip(Random random)
            {
                if (_chips.Count == 0) return;
                (RuleChip ofBus, RuleChip ofRules) = _chips[random.Next(_chips.Count)];
                if (ofBus is TellingRuleChip && random.Next(2) == 0)
                {
                    uint start = Place(random, ofBus.Size);
                    ofBus.MoveTo(start);
                    ofRules.MoveTo(start);
                    return;
                }
                bool on = !ofBus.IsEnabled;
                if (random.Next(2) == 0) ofBus.IsEnabled = on;
                else if (on) _bus.EnableMemoryDevice(ofBus.Name);
                else _bus.DisableMemoryDevice(ofBus.Name);
                ofRules.IsEnabled = on;
            }

            private void RemoveChip(Random random)
            {
                if (_chips.Count < 3) return;
                int which = random.Next(_chips.Count);
                _bus.DetachDevice(_chips[which].OfBus.Name);
                _rules.Devices.Remove(_chips[which].OfRules);
                _chips.RemoveAt(which);
            }
        }
    }
}
