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
    /// orders, seen through the physical accesses of the bus while a streamer, a listener and the trace of the devices
    /// come and go and the devices change.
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
        private bool _isListening;
        private bool _hasOneDevice;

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
            _hasOneDevice = false;
            Work(seed, sized, bigEndian);
        }

        /// <summary>
        /// The same in a space that mostly holds one device, as the memory spaces of a SPARCstation LX do: the device
        /// covers a part of the space or all of it, is switched off, moved, taken out and put back, and now and then a
        /// second device or a memory range lies over a part of it.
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
        public void ASpaceWithOneDevice_IsAsTheRulesSay([Range(1, 16)] int seed, [Values] bool sized, [Values] bool bigEndian)
        {
            _hasOneDevice = true;
            Work(seed, sized, bigEndian);
        }

        /// <summary>
        /// A word or long that crosses a page, the end of the device or the end of the address space, at every address
        /// around it.
        /// </summary>
        /// <param name="start">
        /// The first address of the device.
        /// </param>
        /// <param name="end">
        /// Its last address.
        /// </param>
        /// <param name="bigEndian">
        /// The byte order.
        /// </param>
        [Test]
        public void TheEdgesOfOneDevice([Values(0u, 0x1010u)] uint start, [Values(0x2FFFu, 0x0FFF_FFFFu, 0xFFFF_FFFFu)] uint end, [Values] bool bigEndian)
        {
            Build(sized: true, bigEndian);
            RuleChip chip = new LongRuleChip(_a, "chip", start, end, RuleShape.Whole);
            _space.SlowMapper.InstallDevice(chip, chip.Name);
            _rules.Devices.Add(new LongRuleChip(_b, "chip", start, end, RuleShape.Whole));
            foreach (uint edge in new[] { start, start + 0x1000, end, end - 0xFFF })
            {
                for (int round = 0; round < 2; round++)
                {
                    for (int i = -5; i < 6; i++)
                    {
                        uint address = edge + (uint)i;
                        foreach (int width in new[] { 1, 2, 4 })
                        {
                            Assert.That(Try(_a, () => ReadSpace(address, width)), Is.EqualTo(Try(_b, () => ReadRules(address, width))), $"{width} at {address:X}");
                            Assert.That(Try(_a, () => WriteSpace(address, width, 0x1234_5678)), Is.EqualTo(Try(_b, () => WriteRules(address, width, 0x1234_5678))));
                            Assert.That(_a.Lines, Is.EqualTo(_b.Lines), $"{width} at {address:X}");
                        }
                    }
                }
            }
        }

        private void Work(int seed, bool sized, bool bigEndian)
        {
            Random random = new Random(seed * 1000 + (sized ? 2 : 0) + (bigEndian ? 1 : 0));
            Build(sized, bigEndian);
            for (int i = 0; i < 5; i++) ChangeMap(random);

            for (int i = 0; i < 8000; i++)
            {
                int what = random.Next(240);
                if (what == 0) ChangeMap(random);
                else if (what == 1) _bus.MemoryStreamer = _bus.MemoryStreamer == null ? _a : null;
                else if (what == 2 && (!_hasOneDevice || random.Next(4) == 0 || _space.AdmissionCheck != null)) ChangeAdmission();
                else if (what == 3) ChangeListener();
                else if (what == 4) ChangeTrace();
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
            _isListening = false;
            _a = new RuleNotes();
            _b = new RuleNotes();
            _bus = new SystemBus();
            _bus.SetEndian(bigEndian ? Endian.BigEndian : Endian.LittleEndian);
            _bus.ConfigureMemorySpaces("space");
            _space = _bus.GetSpace(0)!;
            _bus.SetSpaceUnmappedAccessHandler(0, _a.OnUnmapped, 0xA5);
            _space.WrongWidthHandler = _a.OnWrongWidth;
            _space.UnmappedSizedHandler = sized ? _a.OnUnmappedSized : null;
            _space.SlowMapper.MemoryAccessed += _a.OnMapper;
            _rules = new SpaceRules
            {
                Traced = _b.OnMapper,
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

        // The data breakpoints of a debugger.
        private void ChangeListener()
        {
            _isListening = !_isListening;
            if (_isListening) _bus.MemoryAccessed += _a.OnAccessed;
            else _bus.MemoryAccessed -= _a.OnAccessed;
        }

        // The trace of the mapper tells every byte a device gets.
        private void ChangeTrace()
        {
            _rules.IsTraced = !_rules.IsTraced;
            _space.SlowMapper.DebuggingEnabled = _rules.IsTraced;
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
            Tell(address, width, value, false);
            return value;
        }

        private uint WriteRules(uint address, int width, uint value)
        {
            if (width != 4) value &= (1u << 8 * width) - 1;
            if (_bus.MemoryStreamer != null) _b.RecordMemoryAccess(address, value, MemoryAccessType.Write, 0);
            _rules.Write(address, width, value);
            Tell(address, width, value, true);
            return 0;
        }

        // A listener hears an access when it was done, byte by byte from the lowest address up.
        private void Tell(uint address, int width, uint value, bool isWrite)
        {
            if (!_isListening) return;
            for (int i = 0; i < width; i++)
            {
                byte part = (byte)(value >> 8 * (_rules.BigEndian ? width - 1 - i : i));
                uint at = address + (uint)i;
                _b.OnAccessed(at, 0, part, isWrite, _rules.NameAt(at, isWrite), isWrite ? MemoryAccessType.Write : MemoryAccessType.Read);
            }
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
            if (_hasOneDevice)
            {
                ChangeTheOneDevice(random);
                return;
            }
            uint size = random.Next(4) == 0 ? (uint)random.Next(1, 64) * 4 : 0x1000u << random.Next(4);
            uint step = random.Next(3) == 0 ? 0x10u : 0x1000u;
            uint start = Math.Min((uint)random.Next((int)(Span / step)) * step, Span - size);
            int which = _chips.Count == 0 ? -1 : random.Next(_chips.Count);
            switch (random.Next(8))
            {
                case 0:
                case 1:
                    AddRange(random, start, size, size >= 0x1000 && random.Next(3) == 0);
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
                    RemoveChip(which);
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

        // One device most of the time; a second device or a range goes away with the next change.
        private void ChangeTheOneDevice(Random random)
        {
            if (_rules.Ranges.Count != 0)
            {
                _bus.RemoveSpaceFastMemory(0, _rules.Ranges[0].StartAddress);
                _rules.Ranges.Clear();
                return;
            }
            if (_chips.Count > 1)
            {
                RemoveChip(random.Next(2));
                return;
            }
            uint size = 0x1000u << random.Next(2, 6);
            uint start = (uint)random.Next((int)((Span - size) / 0x10) + 1) * 0x10;
            if (_chips.Count == 0)
            {
                AddChip(random, start, start + size - 1);
                return;
            }
            switch (random.Next(6))
            {
                case 0:
                    RemoveChip(0);
                    break;
                case 1:
                    AddChip(random, start, start + size - 1);
                    break;
                case 2:
                    AddRange(random, start, 0x100u << random.Next(6), false);
                    break;
                case 3 when _chips[0].OfSpace is TellingRuleChip chip:
                    start = Math.Min(start, Span - chip.Size);
                    chip.MoveTo(start);
                    _chips[0].OfRules.MoveTo(start);
                    break;
                default:
                    _chips[0].OfSpace.IsEnabled = !_chips[0].OfSpace.IsEnabled;
                    _chips[0].OfRules.IsEnabled = _chips[0].OfSpace.IsEnabled;
                    break;
            }
        }

        private void RemoveChip(int which)
        {
            _space.SlowMapper.RemoveDevice(_chips[which].OfSpace.Name);
            _rules.Devices.Remove(_chips[which].OfRules);
            _chips.RemoveAt(which);
        }

        private void AddRange(Random random, uint start, uint size, bool mirrored)
        {
            size = Math.Min(size, Span - start);
            byte[] bytes = new byte[mirrored ? size >> random.Next(1, 4) : size];
            random.NextBytes(bytes);
            byte[] copy = (byte[])bytes.Clone();
            _memory.Add((bytes, copy));
            bool rom = random.Next(3) == 0;
            _bus.InstallSpaceFastMemory(0, start, start + size - 1, bytes, rom, "range" + _names++);
            _rules.Ranges.Add(new FastMemoryRange(start, start + size - 1, copy, mirrored ? (uint)copy.Length - 1 : 0xFFFFFFFF, rom));
        }

        private void AddChip(Random random, uint start, uint end)
        {
            string name = "chip" + _names++;
            int kind = random.Next(5);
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
                3 => new LongRuleChip(notes, name, start, end, shape),
                _ => new RuleChip(notes, name, start, end, shape),
            };
        }
    }
}
