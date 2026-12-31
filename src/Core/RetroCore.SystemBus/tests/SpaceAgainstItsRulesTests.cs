//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using NUnit.Framework;
using RetroCore.Abstractions.Memory;

namespace RetroCore.SystemBus.Tests
{
    /// <summary>
    /// A <see cref="MemorySpace"/> does for every access exactly what its rules say (<see cref="SpaceRules"/>): values,
    /// calls of the chips, refusals by width and by the decoder, unmapped accesses, in 8, 16 and 32 bits and both byte
    /// orders, seen through the physical accesses of the bus while a streamer comes and goes and the devices change.
    /// </summary>
    [TestFixture]
    public class SpaceAgainstItsRulesTests
    {
        private const uint Span = 0x20000;

        private readonly List<(RuleChip OfSpace, RuleChip OfRules)> _chips = new List<(RuleChip, RuleChip)>();
        private readonly List<(byte[] OfSpace, byte[] OfRules)> _memory = new List<(byte[], byte[])>();
        private SystemBus _bus = null!;
        private MemorySpace _space = null!;
        private SpaceRules _rules = null!;
        private RuleNotes _a = null!;
        private RuleNotes _b = null!;
        private uint _lastAddress;
        private int _names;

        /// <summary>
        /// Runs the same random work on a space and on its rules.
        /// </summary>
        /// <param name="seed">
        /// The start of the random numbers.
        /// </param>
        /// <param name="sized">
        /// True when unmapped accesses are told with their width.
        /// </param>
        /// <param name="bigEndian">
        /// The byte order.
        /// </param>
        [Test]
        public void EveryAccess_IsAsTheRulesSay([Range(1, 16)] int seed, [Values] bool sized, [Values] bool bigEndian)
        {
            Random random = new Random(seed * 1000 + (sized ? 2 : 0) + (bigEndian ? 1 : 0));
            Build(sized, bigEndian);
            for (int i = 0; i < 5; i++) ChangeMap(random);

            for (int i = 0; i < 8000; i++)
            {
                int what = random.Next(200);
                if (what == 0) ChangeMap(random);
                else if (what == 1) _bus.MemoryStreamer = _bus.MemoryStreamer == null ? _a : null;
                else if (what == 2) ChangeAdmission();
                else Access(random);
                if (_a.Lines.Count != 0 || _b.Lines.Count != 0) Assert.That(_a.Lines, Is.EqualTo(_b.Lines), $"step {i}");
                _a.Lines.Clear();
                _b.Lines.Clear();
            }
            for (int i = 0; i < _memory.Count; i++) Assert.That(_memory[i].OfSpace, Is.EqualTo(_memory[i].OfRules));
        }

        private void Build(bool sized, bool bigEndian)
        {
            _chips.Clear();
            _memory.Clear();
            _a = new RuleNotes();
            _b = new RuleNotes();
            _bus = new SystemBus();
            _bus.SetEndian(bigEndian ? Endian.BigEndian : Endian.LittleEndian);
            _bus.ConfigureMemorySpaces("space");
            _space = _bus.GetSpace(0)!;
            _bus.SetSpaceUnmappedAccessHandler(0, _a.OnUnmapped, 0xA5);
            _space.WrongWidthHandler = _a.OnWrongWidth;
            _space.UnmappedSizedHandler = sized ? _a.OnUnmappedSized : null;
            _rules = new SpaceRules
            {
                BigEndian = bigEndian,
                Default = 0xA5,
                Unmapped = _b.OnUnmapped,
                WrongWidth = _b.OnWrongWidth,
                UnmappedSized = sized ? _b.OnUnmappedSized : null,
            };
        }

        private void ChangeAdmission()
        {
            bool on = _space.AdmissionCheck == null;
            _space.AdmissionCheck = on ? _a.Admits : null;
            _rules.Admission = on ? _b.Admits : null;
        }

        private void Access(Random random)
        {
            uint address = random.Next(3) switch
            {
                0 => (uint)random.Next((int)Span),
                1 => _lastAddress + (uint)random.Next(-3, 4),
                _ => (uint)(random.Next(1, 16) << 13) + (uint)random.Next(-4, 4),
            };
            address &= Span - 1;
            _lastAddress = address;
            uint value = (uint)random.NextInt64();
            int kind = random.Next(7);
            if (kind == 6)
            {
                Assert.That(_bus.PeekPhysical(address, 0), Is.EqualTo(_rules.Peek(address)), $"look at {address:X}");
                return;
            }
            int width = 1 << kind % 3;
            uint? ofSpace = Try(_a, () => kind < 3 ? ReadSpace(address, width) : WriteSpace(address, width, value));
            uint? ofRules = Try(_b, () => kind < 3 ? ReadRules(address, width) : WriteRules(address, width, value));
            Assert.That(ofSpace, Is.EqualTo(ofRules), $"{width} bytes at {address:X}, write {kind >= 3}");
        }

        private uint ReadSpace(uint address, int width) => width switch
        {
            1 => _bus.ReadPhysical(address, 0),
            2 => _bus.ReadPhysical16(address, 0),
            _ => _bus.ReadPhysical32(address, 0),
        };

        private uint WriteSpace(uint address, int width, uint value)
        {
            if (width == 1) _bus.WritePhysical(address, 0, (byte)value);
            else if (width == 2) _bus.WritePhysical16(address, 0, (ushort)value);
            else _bus.WritePhysical32(address, 0, value);
            return 0;
        }

        // The bus tells its streamer: a read after the access, a write before it.
        private uint ReadRules(uint address, int width)
        {
            uint value = _rules.Read(address, width);
            if (_bus.MemoryStreamer != null) _b.RecordMemoryAccess(address, value, MemoryAccessType.Read, 0);
            return value;
        }

        private uint WriteRules(uint address, int width, uint value)
        {
            if (width != 4) value &= (1u << 8 * width) - 1;
            if (_bus.MemoryStreamer != null) _b.RecordMemoryAccess(address, value, MemoryAccessType.Write, 0);
            _rules.Write(address, width, value);
            return 0;
        }

        // Null when a bus error left the access.
        private static uint? Try(RuleNotes notes, Func<uint> access)
        {
            try
            {
                return access();
            }
            catch (NobodyAnswersException)
            {
                notes.Lines.Add("bus error");
                return null;
            }
        }

        private void ChangeMap(Random random)
        {
            uint size = random.Next(4) == 0 ? (uint)random.Next(1, 64) * 4 : 0x1000u << random.Next(4);
            uint step = random.Next(3) == 0 ? 0x10u : 0x1000u;
            uint start = Math.Min((uint)random.Next((int)(Span / step)) * step, Span - size);
            int which = _chips.Count == 0 ? -1 : random.Next(_chips.Count);
            switch (random.Next(8))
            {
                case 0:
                case 1:
                    bool mirrored = size >= 0x1000 && random.Next(3) == 0;
                    byte[] bytes = new byte[mirrored ? size >> random.Next(1, 4) : size];
                    random.NextBytes(bytes);
                    byte[] copy = (byte[])bytes.Clone();
                    _memory.Add((bytes, copy));
                    bool rom = random.Next(3) == 0;
                    _bus.InstallSpaceFastMemory(0, start, start + size - 1, bytes, rom, "range" + _names++);
                    _rules.Ranges.Add(new FastMemoryRange(start, start + size - 1, copy, mirrored ? (uint)copy.Length - 1 : 0xFFFFFFFF, rom));
                    break;
                case 2:
                case 3:
                    AddChip(random, start, start + size - 1);
                    break;
                case 4 when _rules.Ranges.Count > 2:
                    uint gone = _rules.Ranges[random.Next(_rules.Ranges.Count)].StartAddress;
                    _bus.RemoveSpaceFastMemory(0, gone);
                    _rules.Ranges.RemoveAll(range => range.StartAddress == gone);
                    break;
                case 5 when _chips.Count > 3:
                    _space.SlowMapper.RemoveDevice(_chips[which].OfSpace.Name);
                    _rules.Devices.Remove(_chips[which].OfRules);
                    _chips.RemoveAt(which);
                    break;
                case 6 when which >= 0 && _chips[which].OfSpace is TellingRuleChip:
                    start = Math.Min(start, Span - _chips[which].OfSpace.Size);
                    _chips[which].OfSpace.MoveTo(start);
                    _chips[which].OfRules.MoveTo(start);
                    break;
                case 7 when which >= 0:
                    bool on = !_chips[which].OfSpace.IsEnabled;
                    string name = _chips[which].OfSpace.Name;
                    if (random.Next(2) == 0) _chips[which].OfSpace.IsEnabled = on;
                    else if (on) _space.SlowMapper.EnableDevice(name);
                    else _space.SlowMapper.DisableDevice(name);
                    _chips[which].OfRules.IsEnabled = on;
                    break;
            }
        }

        private void AddChip(Random random, uint start, uint end)
        {
            string name = "chip" + _names++;
            int kind = random.Next(4);
            RuleShape shape = (RuleShape)Math.Max(0, random.Next(-3, 3));
            (RuleChip OfSpace, RuleChip OfRules) pair = (Make(_a), Make(_b));
            _chips.Add(pair);
            _space.SlowMapper.InstallDevice(pair.OfSpace, name);
            _rules.Devices.Add(pair.OfRules);

            RuleChip Make(RuleNotes notes) => kind switch
            {
                0 => new WordRuleChip(notes, name, start, end, shape),
                1 => new TellingRuleChip(notes, name, start, end, shape),
                2 => new PickyRuleChip(notes, name, start, end, shape),
                _ => new RuleChip(notes, name, start, end, shape),
            };
        }
    }
}
