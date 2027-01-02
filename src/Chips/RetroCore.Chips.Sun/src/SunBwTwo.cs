//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// References:
//   Engineering Manual for the Sun-2/120 Video Board, 800-1187-01, 28 September 1984
//   Sun-2 Architecture Manual, 15 December 1983, sections 6.2 and 6.3
//   Sun P4 Bus Specification 1.0 (preliminary), 10 July 1987, appendix B; SunOS sundev/p4reg.h
//   Sun-3 Architecture Manual 2.0, 16 May 1985 (enable register, interrupt register)
//   SPARCstation 1 S4 Chip Set, 960-1043-03, January 1990, S4-Video
//

using System;
using System.Runtime.CompilerServices;
using System.Runtime.Intrinsics;
using RetroCore.Abstractions.Chips;
using RetroCore.Chips.Base;

namespace RetroCore.Chips.Sun
{
    /// <summary>
    /// Sun's black and white screen of 1152 by 900 pixels, which Sun calls bwtwo: 128 KB of video memory
    /// and a control register that is different on every board.
    /// </summary>
    /// <remarks>
    /// <para><b>The picture</b></para>
    /// One bit is one pixel, 1 is black and 0 is white. The high bit of the first byte is the top left
    /// pixel, and a line is 144 bytes (video board manual, figure 2-4; P4 specification, appendix B).
    /// The bytes after the last line are not shown. While the video bit is off the screen is black.
    /// <para><b>The retrace</b></para>
    /// One <see cref="Tick"/> is the start of one vertical retrace, and nothing else is: no read of a
    /// register moves the picture on, sets an interrupt or clears one. No register of these boards says
    /// whether the beam is in the retrace now.
    /// <para><b>The interrupt</b></para>
    /// On the Sun-2 boards a flip-flop is set at the start of the retrace as long as bit 13, the
    /// interrupt enable, is 1, and stays set until bit 13 is written 0. Bit 12 is the flip-flop (video
    /// board manual, sections 2.2 and 4.3). On a P4 card bit 2 is set at every retrace and cleared by
    /// writing a 1 to it; it interrupts while bit 1 is 1 (p4reg.h: clear it first, or the interrupt
    /// comes as soon as it is enabled). The SBus card has the S4-Video chip, <see cref="SunS4Video"/>.
    /// The screen on a Sun-3 board has no interrupt of its own: the machine's interrupt register makes
    /// it from <see cref="OnVsync"/>.
    /// <para><b>Copy mode of the Sun-2</b></para>
    /// While bit 14 is 1, every write to a block of 128 KB of main memory is written to the video memory
    /// too. Bits 6 to 1 are bits 22 to 17 of the address of that block. The board listens to the memory
    /// bus; here the machine does that: <see cref="CopyModeChanged"/> says where the block is, and the
    /// machine gives every write in it to <see cref="CopyWrite"/>.
    /// <para><b>Choices, where the papers say nothing</b></para>
    /// The P4 card starts with the picture on. Its unused bits read back as they were written. The four
    /// jumpers of the Sun-2 boards read 0: a screen of 1152 by 900 and no colour board.
    /// </remarks>
    // The video board makes a picture every 14992 microseconds, 66.70 Hz (manual, table 5-1); the later
    // boards are given as 66 Hz (bwtwo(4S)).
    [Chip(66,
        Name = "BWTWO",
        Description = "Monochrome Frame Buffer, 1-bit per pixel, 1152x900 @ 66 Hz",
        Manufacturer = "Sun Microsystems",
        PartNumber = "501-1102",
        Year = 1983)]
    [ChipRegisterMap(typeof(SunP4Register), RegionName = RegionP4, RegisterWidthBytes = 4, ByteOrder = RegisterByteOrder.BigEndian)]
    [ChipRegisterMap(typeof(SunBwTwoCsrRegister), RegionName = RegionCsr, RegisterWidthBytes = 2, ByteOrder = RegisterByteOrder.BigEndian)]
    [ChipRegisterMap(typeof(SunS4VideoRegister), RegionName = RegionSBus)]
    public sealed class SunBwTwo : ChipBase, IDisplayChip, IMemoryDevice, IRegisterRegionFilter
    {
        // ── Fields ──

        // For each byte of video memory its 8 pixels, the high bit first.
        private static readonly uint[] PixelsOfByte = MakePixelsOfByte();

        private readonly BwTwoType _type;
        private readonly uint _size;
        private readonly FramebufferRam _vram;
        private readonly MonitorSenseRegister? _monitorSense;
        private readonly SunS4Video? _s4Video;
        private readonly uint[] _picture = new uint[Width * Height];
        private readonly byte _p4Type;

        private DisplayCapabilities _capabilities;
        private DisplayStatistics _stats;
        private uint _registerBase;

        // The register of the Sun-2 boards; bit 12 is the interrupt flip-flop.
        private SunBwTwoCsrBits _csr;

        // The low byte of the P4 register; bit 2 is the retrace seen.
        private byte _p4Control;

        // The picture switch of a board without a register.
        private bool _boardVideo;

        private bool _line;
        private bool _hasNewFrame;
        private long _frameCount;

        // ── Constants ──

        /// <summary>
        /// The type in bits 31 to 28 of the P4 register: a black and white card (P4 specification,
        /// appendix A).
        /// </summary>
        public const uint P4_ID_BWTWO = 0x0000_0000;

        /// <summary>
        /// The type in bits 31 to 28 of the P4 register: a colour card, the CG4.
        /// </summary>
        public const uint P4_ID_CGFOUR = 0x4000_0000;

        /// <summary>
        /// The type in bits 31 to 28 of the P4 register: the CG6.
        /// </summary>
        public const uint P4_ID_CGSIX = 0x6000_0000;

        /// <summary>
        /// The size of the block of main memory that copy mode copies: as large as the video memory
        /// (Sun-2 Architecture Manual, page 14).
        /// </summary>
        public const uint CopyBlockSize = 0x2_0000;

        private const string RegionP4 = "P4 card";
        private const string RegionCsr = "Multibus or on-board";
        private const string RegionSBus = "SBus card";

        private const int Width = 1152;
        private const int Height = 900;
        private const int VisibleBytes = Width / 8 * Height;
        private const uint VideoMemorySize = 128 * 1024;
        private const uint White = 0xFFFF_FFFF;
        private const uint Black = 0xFF00_0000;

        // Nothing drives the bus.
        private const byte OpenBus = 0xFF;

        // The board decodes address bits 12 and 11 only, so its one word fills 781800 to 781FFF (video
        // board manual, figure 2-1).
        private const uint CsrWindowSize = 0x800;
        private const uint P4WindowSize = 4;

        // The bits of the Sun-2 register that keep what is written (video board manual, table 2-1).
        private const SunBwTwoCsrBits CsrWritable = SunBwTwoCsrBits.VideoEnable | SunBwTwoCsrBits.CopyEnable
            | SunBwTwoCsrBits.InterruptEnable | SunBwTwoCsrBits.CopyBase;

        // P4 specification, appendix B: bits 27 to 24 are 1 for 1152 by 900.
        private const byte P4Size1152x900 = 0x01;

        // ── Constructors ──

        /// <summary>
        /// Builds a screen.
        /// </summary>
        /// <param name="type">
        /// The board it is on.
        /// </param>
        /// <param name="p4Id">
        /// What a P4 card says it is, in bits 31 to 28.
        /// </param>
        /// <param name="name">
        /// The name of the chip; the video memory has the same with "_VRAM" after it.
        /// </param>
        public SunBwTwo(BwTwoType type, uint p4Id = P4_ID_BWTWO, string name = "BWTWO")
        {
            Name = name;
            _type = type;
            _p4Type = (byte)((p4Id >> 24) | P4Size1152x900);
            _vram = new FramebufferRam(name + "_VRAM");
            switch (type)
            {
                case BwTwoType.Multibus:
                case BwTwoType.OldOnboard:
                    _size = CsrWindowSize;
                    break;
                case BwTwoType.P4:
                    _size = P4WindowSize;
                    _monitorSense = new MonitorSenseRegister(name + "_MONSENSE");
                    break;
                case BwTwoType.SBus:
                    _size = SunS4Video.WindowSize;
                    _s4Video = new SunS4Video(0);
                    _s4Video.OnInterrupt += SetLine;
                    break;
            }

            _capabilities = new DisplayCapabilities
            {
                Width = Width,
                Height = Height,
                ScaleFactor = 1,
                RefreshRate = 66.0,
                ColorDepth = 1,
                DisplayName = $"Sun BWTWO ({type})",
                Type = DisplayType.Primary,
                IsActive = true,
                Priority = 100,
                VideoMode = "Monochrome 1152x900 @ 66 Hz",
                RenderingMode = DisplayRenderingMode.Frame,
            };
            ResetControl();
        }

        // ── Properties ──

        /// <summary>
        /// The board the screen is on.
        /// </summary>
        public BwTwoType Type => _type;

        /// <summary>
        /// Whether this is the P4 card.
        /// </summary>
        public bool IsP4Type => _type == BwTwoType.P4;

        /// <summary>
        /// Whether the picture is on.
        /// </summary>
        public bool VideoEnabled => _type switch
        {
            BwTwoType.Multibus or BwTwoType.OldOnboard => (_csr & SunBwTwoCsrBits.VideoEnable) != 0,
            BwTwoType.P4 => (_p4Control & (byte)SunP4ControlBits.VideoEnable) != 0,
            BwTwoType.SBus => _s4Video!.VideoEnabled,
            _ => _boardVideo,
        };

        /// <summary>
        /// How many bytes the bus wrote to the video memory since the last reset, for diagnostics.
        /// </summary>
        public int FbWriteCount => _vram.WriteCount;

        /// <summary>
        /// The video memory; the machine puts it on its bus.
        /// </summary>
        public IMemoryDevice Vram => _vram;

        /// <summary>
        /// The register that says which monitor is connected; only the P4 card has it.
        /// </summary>
        public IMemoryDevice? MonitorSense => _monitorSense;

        /// <inheritdoc/>
        public uint StartAddress => _registerBase;

        /// <inheritdoc/>
        public uint EndAddress => _registerBase + _size - 1;

        /// <summary>
        /// The size of the register window; 0 on a board without a register.
        /// </summary>
        public uint Size => _size;

        /// <inheritdoc/>
        public ushort MemoryType { get; set; }

        /// <inheritdoc/>
        public DisplayCapabilities Capabilities => _capabilities;

        /// <summary>
        /// Whether a retrace has gone by since the last look. Reading clears it.
        /// </summary>
        public bool HasNewFrame
        {
            get
            {
                bool seen = _hasNewFrame;
                _hasNewFrame = false;
                return seen;
            }
        }

        /// <summary>
        /// Whether copy mode is on.
        /// </summary>
        public bool CopyEnabled => (_csr & SunBwTwoCsrBits.CopyEnable) != 0;

        /// <summary>
        /// The physical address of the block that copy mode copies: bits 6 to 1 of the register are
        /// address bits 22 to 17 (video board manual, section 2.2).
        /// </summary>
        public uint CopyBase => (uint)(_csr & SunBwTwoCsrBits.CopyBase) << 16;

        // ── Events ──

        /// <summary>
        /// Raised when the interrupt line changes.
        /// </summary>
        public event BoolOutput? OnIRQ;

        /// <summary>
        /// Raised once per frame, at the start of the vertical retrace, before the interrupt.
        /// </summary>
        public event SyncSignalHandler? OnVsync;

        /// <summary>
        /// Never raised: no board gives the processor its horizontal sync.
        /// </summary>
        public event SyncSignalHandler? OnHsync
        {
            add { }
            remove { }
        }

        /// <summary>
        /// Raised when copy mode goes on or off, or its block moves while it is on.
        /// </summary>
        public event CopyModeChangedHandler? CopyModeChanged;

        // ── Delegates ──

        /// <summary>
        /// A line of the board.
        /// </summary>
        /// <param name="state">
        /// True when it is active.
        /// </param>
        public delegate void BoolOutput(bool state);

        /// <summary>
        /// A sync signal.
        /// </summary>
        /// <param name="isActive">
        /// True when it is active.
        /// </param>
        public delegate void SyncSignalHandler(bool isActive);

        /// <summary>
        /// The new state of copy mode.
        /// </summary>
        /// <param name="enabled">
        /// Whether it is on.
        /// </param>
        /// <param name="copyBase">
        /// The physical address of the block of <see cref="CopyBlockSize"/> bytes.
        /// </param>
        public delegate void CopyModeChangedHandler(bool enabled, uint copyBase);

        // ── Public methods ──

        /// <summary>
        /// Sets the address of the control register.
        /// </summary>
        /// <param name="csrBase">
        /// The first address of its window.
        /// </param>
        public void SetRegisterBaseAddress(uint csrBase)
        {
            _registerBase = csrBase;
            OnAddressesChanged();
        }

        /// <summary>
        /// Sets the address of the video memory.
        /// </summary>
        /// <param name="vramBase">
        /// Its first address.
        /// </param>
        public void SetVramBaseAddress(uint vramBase) => _vram.SetBaseAddress(vramBase);

        /// <summary>
        /// Sets the address of the monitor register; only the P4 card has one.
        /// </summary>
        /// <param name="senseBase">
        /// Its first address, FF1C0000 on a Sun-3/60 (SunOS sundev/bw2reg.h).
        /// </param>
        public void SetMonitorSenseBaseAddress(uint senseBase) => _monitorSense?.SetBaseAddress(senseBase);

        /// <inheritdoc/>
        public bool IsMappedAddress(uint address) => address - _registerBase < _size;

        /// <inheritdoc/>
        public bool HasRegisterRegion(string? regionName) => _type switch
        {
            BwTwoType.Multibus or BwTwoType.OldOnboard => regionName == RegionCsr,
            BwTwoType.P4 => regionName == RegionP4,
            BwTwoType.SBus => regionName == RegionSBus,
            _ => false,
        };

        /// <inheritdoc/>
        /// <remarks>
        /// No read changes anything.
        /// </remarks>
        public byte ReadByte(uint address)
        {
            uint offset = address - _registerBase;
            if (offset >= _size) return OpenBus;
            switch (_type)
            {
                case BwTwoType.P4:
                    // Bytes 1 and 2 return FF (P4 specification, appendix B).
                    return offset switch
                    {
                        0 => _p4Type,
                        3 => _p4Control,
                        _ => 0xFF,
                    };
                case BwTwoType.SBus:
                    return offset < SunS4Video.FirstRegister ? OpenBus : _s4Video!.Read(offset);
                default:
                    return (offset & 1) == 0 ? (byte)((ushort)_csr >> 8) : (byte)_csr;
            }
        }

        /// <inheritdoc/>
        /// <remarks>
        /// A read of this part changes nothing, so the debug read gives what the real read gives.
        /// </remarks>
        public override byte PeekByte(uint address) => ReadByte(address);

        /// <inheritdoc/>
        public void WriteByte(uint address, byte value)
        {
            uint offset = address - _registerBase;
            if (offset >= _size) return;
            switch (_type)
            {
                case BwTwoType.P4:
                    if (offset == 3) WriteP4Control(value);
                    break;
                case BwTwoType.SBus:
                    if (offset >= SunS4Video.FirstRegister) _s4Video!.Write(offset, value);
                    break;
                default:
                    // The processor can write the high and the low byte alone (video board manual, 2.2).
                    ushort old = (ushort)_csr;
                    WriteCsr((offset & 1) == 0 ? (ushort)(value << 8 | old & 0x00FF) : (ushort)(old & 0xFF00 | value));
                    break;
            }
        }

        /// <inheritdoc/>
        /// <remarks>
        /// On the Sun-2 boards the 16 bits arrive together, so copy mode never sees the new enable with
        /// the old address.
        /// </remarks>
        public void Write16(uint address, ushort value, bool bigEndian)
        {
            uint offset = address - _registerBase;
            if (offset < _size && (offset & 1) == 0 && _type is BwTwoType.Multibus or BwTwoType.OldOnboard)
            {
                WriteCsr(bigEndian ? value : (ushort)(value << 8 | value >> 8));
                return;
            }

            WriteByte(address, bigEndian ? (byte)(value >> 8) : (byte)value);
            WriteByte(address + 1, bigEndian ? (byte)value : (byte)(value >> 8));
        }

        /// <inheritdoc/>
        public DisplayStatistics GetDisplayStatistics()
        {
            _stats.FrameCount = _frameCount;
            _stats.CurrentFPS = _capabilities.RefreshRate;
            _stats.VideoMode = _capabilities.VideoMode;
            return _stats;
        }

        /// <summary>
        /// The picture without a copy.
        /// </summary>
        /// <returns>
        /// The pixels as 0xAARRGGBB.
        /// </returns>
        public ReadOnlySpan<uint> GetDisplayBufferSpan() => GetDisplayBuffer();

        /// <inheritdoc/>
        public void SetActive(bool active) => _capabilities.IsActive = active;

        /// <summary>
        /// Draws the video memory as it is now; black while the picture is off.
        /// </summary>
        /// <returns>
        /// The pixels as 0xAARRGGBB, line by line; the same array every time.
        /// </returns>
        public uint[] GetDisplayBuffer()
        {
            if (VideoEnabled) Draw(_vram.Bytes, _picture);
            else Array.Fill(_picture, Black);
            return _picture;
        }

        /// <summary>
        /// The start of the vertical retrace: the frame is counted, and the interrupt is asked for when
        /// it is enabled.
        /// </summary>
        public override void Tick()
        {
            if (!IsEnabled) return;
            _frameCount++;
            _hasNewFrame = true;
            OnVsync?.Invoke(true);
            switch (_type)
            {
                case BwTwoType.Multibus:
                case BwTwoType.OldOnboard:
                    if ((_csr & SunBwTwoCsrBits.InterruptEnable) == 0) break;
                    _csr |= SunBwTwoCsrBits.Interrupt;
                    SetLine(true);
                    break;
                case BwTwoType.P4:
                    _p4Control |= (byte)SunP4ControlBits.Interrupt;
                    SetP4Line();
                    break;
                case BwTwoType.SBus:
                    _s4Video!.VerticalBlank();
                    break;
            }
        }

        /// <summary>
        /// Power-on: the registers as by <see cref="ResetControl"/>, and the video memory cleared.
        /// </summary>
        public override void Reset()
        {
            ResetControl();
            _vram.Reset();
            _hasNewFrame = false;
            _frameCount = 0;
        }

        /// <summary>
        /// The reset line of the board: the control register is cleared (Sun-2 Architecture Manual,
        /// section 6.3), the video memory stays.
        /// </summary>
        public void ResetControl()
        {
            _boardVideo = false;
            _p4Control = (byte)SunP4ControlBits.VideoEnable;
            WriteCsr(0);
            if (_s4Video != null) _s4Video.Reset();
            else SetLine(false);
        }

        /// <summary>
        /// Switches the picture on or off from outside the register. On a Sun-3 board that is bit 3 of
        /// the machine's enable register.
        /// </summary>
        /// <param name="enabled">
        /// Whether the picture is on.
        /// </param>
        /// <remarks>
        /// A board with a video bit in its own register gets that bit set or cleared.
        /// </remarks>
        public void SetVideoEnabled(bool enabled)
        {
            switch (_type)
            {
                case BwTwoType.Multibus:
                case BwTwoType.OldOnboard:
                    if (enabled) _csr |= SunBwTwoCsrBits.VideoEnable;
                    else _csr &= ~SunBwTwoCsrBits.VideoEnable;
                    break;
                case BwTwoType.P4:
                    if (enabled) _p4Control |= (byte)SunP4ControlBits.VideoEnable;
                    else _p4Control &= unchecked((byte)~SunP4ControlBits.VideoEnable);
                    break;
                case BwTwoType.SBus:
                    SunS4VideoControlBits control = _s4Video!.MasterControl & ~SunS4VideoControlBits.VideoEnable;
                    if (enabled) control |= SunS4VideoControlBits.VideoEnable;
                    _s4Video.Write(SunS4Video.FirstRegister, (byte)control);
                    break;
                default:
                    _boardVideo = enabled;
                    break;
            }
        }

        /// <summary>
        /// The processor takes an interrupt. The boards have no part in that cycle, so nothing is
        /// cleared; the program clears the request in the register.
        /// </summary>
        /// <returns>
        /// Whether this board asks for the interrupt.
        /// </returns>
        public bool InterruptAck() => _line;

        /// <summary>
        /// A byte written to the copied block of main memory; it goes to the video memory while copy
        /// mode is on.
        /// </summary>
        /// <param name="offset">
        /// The place in the block, and in the video memory.
        /// </param>
        /// <param name="value">
        /// The byte.
        /// </param>
        public void CopyWrite(uint offset, byte value)
        {
            byte[] bytes = _vram.Bytes;
            if ((_csr & SunBwTwoCsrBits.CopyEnable) != 0 && offset < (uint)bytes.Length) bytes[offset] = value;
        }

        /// <summary>
        /// Reads the video memory by its own address, for diagnostics.
        /// </summary>
        /// <param name="offset">
        /// The place, from the first byte on.
        /// </param>
        /// <returns>
        /// The byte, or 0xFF after the end.
        /// </returns>
        public byte ReadVramDirect(uint offset)
        {
            byte[] bytes = _vram.Bytes;
            return offset < (uint)bytes.Length ? bytes[offset] : OpenBus;
        }

        /// <summary>
        /// Counts the bytes of the video memory with a black pixel in them.
        /// </summary>
        /// <returns>
        /// How many are not 0.
        /// </returns>
        public int CountNonZeroVramBytes() => CountOther(0x00);

        /// <summary>
        /// Counts the bytes of the video memory with a white pixel in them.
        /// </summary>
        /// <returns>
        /// How many are not 0xFF.
        /// </returns>
        public int CountNonFFVramBytes() => CountOther(0xFF);

        // ── Private methods ──

        private static uint[] MakePixelsOfByte()
        {
            uint[] pixels = new uint[256 * 8];
            for (int i = 0; i < pixels.Length; i++)
            {
                int bit = 7 - (i & 7);
                pixels[i] = (i >> 3 >> bit & 1) != 0 ? Black : White;
            }
            return pixels;
        }

        private static void Draw(byte[] memory, uint[] picture)
        {
            // Both are made in the constructor with room for every byte read and written here.
            ref byte source = ref memory[0];
            ref uint target = ref picture[0];
            ref uint pixels = ref PixelsOfByte[0];
            for (nuint i = 0; i < VisibleBytes; i++)
            {
                Vector256.LoadUnsafe(ref pixels, (nuint)Unsafe.Add(ref source, i) << 3).StoreUnsafe(ref target, i << 3);
            }
        }

        private int CountOther(byte value)
        {
            byte[] bytes = _vram.Bytes;
            return bytes.Length - bytes.AsSpan().Count(value);
        }

        private void WriteCsr(ushort value)
        {
            SunBwTwoCsrBits old = _csr;
            SunBwTwoCsrBits written = (SunBwTwoCsrBits)value & CsrWritable;

            // Without the enable the flip-flop is held clear.
            if ((written & SunBwTwoCsrBits.InterruptEnable) != 0) written |= old & SunBwTwoCsrBits.Interrupt;
            _csr = written;
            if (_type != BwTwoType.SBus && _type != BwTwoType.P4) SetLine((written & SunBwTwoCsrBits.Interrupt) != 0);

            SunBwTwoCsrBits changed = old ^ written;
            bool isOn = (written & SunBwTwoCsrBits.CopyEnable) != 0;
            if ((changed & SunBwTwoCsrBits.CopyEnable) != 0 || (isOn && (changed & SunBwTwoCsrBits.CopyBase) != 0))
            {
                CopyModeChanged?.Invoke(isOn, CopyBase);
            }
        }

        private void WriteP4Control(byte value)
        {
            const byte Interrupt = (byte)SunP4ControlBits.Interrupt;
            byte waiting = (value & Interrupt) != 0 ? (byte)0 : (byte)(_p4Control & Interrupt);
            _p4Control = (byte)(value & ~Interrupt | waiting);
            SetP4Line();
        }

        private void SetP4Line()
        {
            const byte Both = (byte)(SunP4ControlBits.Interrupt | SunP4ControlBits.InterruptEnable);
            SetLine((_p4Control & Both) == Both);
        }

        private void SetLine(bool state)
        {
            if (state == _line) return;
            _line = state;
            OnIRQ?.Invoke(state);
        }

        // ── Nested types ──

        /// <summary>
        /// The boards this screen was on.
        /// </summary>
        public enum BwTwoType
        {
            /// <summary>
            /// The video board of the Sun-2/120, with the 16 bit register.
            /// </summary>
            Multibus = 1,

            /// <summary>
            /// On the board of the Sun-2/50, with the same register.
            /// </summary>
            OldOnboard = 2,

            /// <summary>
            /// On the board of a Sun-3, without a register.
            /// </summary>
            Onboard = 3,

            /// <summary>
            /// A card in the P4 connector, with the P4 register.
            /// </summary>
            P4 = 4,

            /// <summary>
            /// An SBus card, with the registers of the S4-Video chip.
            /// </summary>
            SBus = 5,
        }

        /// <summary>
        /// The video memory, as a device of its own.
        /// </summary>
        // A part of the memory map, not one chip: no maker, part number or year is stated.
        // 128 KB: "a 128 KByte block of 16-bit words" (Sun-2 Architecture Manual, December 1983, section 6.2).
        [Chip(0,
            Name = "bwtwo video memory",
            Description = "The 128 KB video memory of the bwtwo black-and-white screen.")]
        private sealed class FramebufferRam : IMemoryDevice, IMovableDevice
        {
            internal readonly byte[] Bytes = new byte[VideoMemorySize];

            private uint _start;

            internal FramebufferRam(string name)
            {
                Name = name;
            }

            public event AddressesChangedHandler? AddressesChanged;

            public string Name { get; }

            public string ChipType => "BWTWO_VRAM";

            public bool IsEnabled { get; set; } = true;

            public uint StartAddress => _start;

            public uint EndAddress => _start + VideoMemorySize - 1;

            public uint Size => VideoMemorySize;

            public ushort MemoryType { get; set; }

            internal int WriteCount { get; private set; }

            public bool IsMappedAddress(uint address) => address - _start < VideoMemorySize;

            public byte ReadByte(uint address)
            {
                uint offset = address - _start;
                return offset < (uint)Bytes.Length ? Bytes[offset] : OpenBus;
            }

            /// <inheritdoc/>
            /// <remarks>
            /// A read of this part changes nothing, so the debug read gives what the real read gives.
            /// </remarks>
            public byte PeekByte(uint address) => ReadByte(address);

            public void WriteByte(uint address, byte value)
            {
                uint offset = address - _start;
                if (offset >= (uint)Bytes.Length) return;
                Bytes[offset] = value;
                WriteCount++;
            }

            public void Reset()
            {
                Array.Clear(Bytes);
                WriteCount = 0;
            }

            internal void SetBaseAddress(uint baseAddress)
            {
                _start = baseAddress;
                AddressesChanged?.Invoke();
            }
        }

        /// <summary>
        /// The register for the monitor: bit 7 is 1 for the screen of 1152 by 900 (SunOS
        /// sundev/bw2reg.h, BW2_RES_SENSE_LOWRES). It cannot be written.
        /// </summary>
        [ChipRegisterMap(typeof(SunP4MonitorSenseRegister))]
        // Board logic, not a chip with a part number: no maker, part number or year is stated.
        // The bit is from the SunOS header the summary names. No copy of that header was found to read: the text rests on the code.
        [Chip(0,
            Name = "bwtwo monitor sense register",
            Description = "Read-only register that tells the size of the screen: bit 7 is 1 for the screen of 1152 by 900.")]
        private sealed class MonitorSenseRegister : IMemoryDevice, IMovableDevice
        {
            private const uint WindowSize = 4;

            private uint _start;

            internal MonitorSenseRegister(string name)
            {
                Name = name;
            }

            public event AddressesChangedHandler? AddressesChanged;

            public string Name { get; }

            public string ChipType => "BWTWO_MONSENSE";

            public bool IsEnabled { get; set; } = true;

            public uint StartAddress => _start;

            public uint EndAddress => _start + WindowSize - 1;

            public uint Size => WindowSize;

            public ushort MemoryType { get; set; }

            public bool IsMappedAddress(uint address) => address - _start < WindowSize;

            public byte ReadByte(uint address) => (byte)SunP4MonitorSenseBits.Standard;

            /// <inheritdoc/>
            /// <remarks>
            /// A read of this part changes nothing, so the debug read gives what the real read gives.
            /// </remarks>
            public byte PeekByte(uint address) => ReadByte(address);

            public void WriteByte(uint address, byte value)
            {
            }

            public void Reset()
            {
            }

            internal void SetBaseAddress(uint baseAddress)
            {
                _start = baseAddress;
                AddressesChanged?.Invoke();
            }
        }
    }
}
