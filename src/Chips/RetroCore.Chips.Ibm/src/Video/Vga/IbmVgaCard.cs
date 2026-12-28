//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Abstractions.Chips;
using RetroCore.Abstractions.Scheduling;
using RetroCore.Chips.Base;

namespace RetroCore.Chips.Ibm.Video.Vga
{
    /// <summary>
    /// Clean-room IBM VGA (Video Graphics Array) display adapter.
    /// </summary>
    /// <remarks>
    /// A complete register-level VGA: the five programmable sub-units (CRTC,
    /// Sequencer, Graphics Controller, Attribute Controller, and the 256-entry
    /// colour DAC) plus 256 KB of planar display memory and the full CPU
    /// memory-access engine (write modes 0-3, read modes 0-1, set/reset, the
    /// bit-mask, latches, and chain-4 / odd-even / planar addressing).
    ///
    /// <para>The card owns its display memory — unlike the MDA/CGA card it is an
    /// <see cref="IMemoryDevice"/> mapped over the <c>0xA0000</c>-<c>0xBFFFF</c>
    /// aperture, because VGA memory is NOT plain RAM: a single CPU byte write can
    /// touch all four planes through the latches and raster-op hardware. The
    /// aperture sub-window (A0000 128 KB / 64 KB, B0000, B8000) is chosen by the
    /// Graphics Controller Miscellaneous register.</para>
    ///
    /// <para>Text mode is faithful to real hardware: the character codes live in
    /// plane 0, attributes in plane 1, and the font glyphs in plane 2 — exactly
    /// where the VGA BIOS uploads its 8x16 font. The renderer therefore needs no
    /// embedded font ROM; it reads glyphs straight out of plane 2.</para>
    ///
    /// <para>Reference alignment (clean-room — behaviour only, no code copied):
    /// the write/read-mode algebra follows the documented VGA Graphics Controller
    /// operation as cross-checked against MAME and dosbox-x
    /// (<c>src/hardware/vga_memory.cpp</c>). All RetroCore code is MIT.</para>
    ///
    /// <para>Scheduling: register the card with the machine's device scheduler at
    /// its character / dot-clock rate. <see cref="Tick"/> advances a synthetic
    /// raster counter that drives the Input-Status-1 retrace bits the BIOS polls
    /// and latches a new frame at the start of vertical retrace. Rendering is
    /// lazy — performed in <see cref="GetDisplayBuffer"/>.</para>
    /// </remarks>
    [Chip(25_175_000,
        Name = "IBM VGA",
        Description = "IBM Video Graphics Array — CRTC/Sequencer/Graphics/Attribute/DAC with 256 KB planar memory; text, 320x200x256 (13h) and 16-colour planar (10h/12h)",
        Manufacturer = "IBM",
        PartNumber = "VGA",
        Year = 1987)]
    [ChipRegisterMap(typeof(VgaCrtcRegister), RegionName = "CRTC (indexed via 0x3D4/0x3D5)")]
    [ChipRegisterMap(typeof(VgaSequencerRegister), RegionName = "Sequencer (indexed via 0x3C4/0x3C5)")]
    [ChipRegisterMap(typeof(VgaGraphicsRegister), RegionName = "Graphics Controller (indexed via 0x3CE/0x3CF)")]
    [ChipRegisterMap(typeof(VgaAttributeRegister), RegionName = "Attribute Controller (indexed via 0x3C0)")]
    public partial class IbmVgaCard : ChipBase, IDisplayChip, IIODevice, IMemoryDevice, IWakeableDevice
    {
        // ── Constants ────────────────────────────────────────────────────────────

        /// <summary>The IBM VGA's display memory: 64 K cells * 4 planes = 256 KB.</summary>
        private const int StandardMemoryBytes = 0x40000;

        /// <summary>Planar address wrap mask of the IBM VGA (one plane is 64 KB).</summary>
        private const uint PlaneAddrMask = 0xFFFF;

        private const uint ApertureStart = 0xA0000;
        private const uint ApertureEnd = 0xBFFFF;

        private const int CrtcRegisterCount = 0x19;   // R00-R18
        private const int SeqRegisterCount = 0x05;    // SR0-SR4
        private const int GfxRegisterCount = 0x09;    // GR0-GR8
        private const int AttrRegisterCount = 0x15;   // AR00-AR14
        private const int DacEntryCount = 256;

        // ── Static lookup tables ───────────────────────────────────────────────────

        // ExpandTable[b] broadcasts host byte b across all four plane lanes.
        // FillTable[n] expands the 4-bit nibble n into four 0x00/0xFF plane lanes
        // (bit p of n -> plane p all-ones). Both mirror the classic VGA helper tables.
        private static readonly uint[] s_expandTable = new uint[256];
        private static readonly uint[] s_fillTable = new uint[16];

        // ── Fields ─────────────────────────────────────────────────────────────────

        // Display memory: one uint per byte-offset, packing the four planes
        // (plane 0 = bits 0-7, plane 1 = bits 8-15, plane 2 = bits 16-23, plane 3 = bits 24-31).
        // 64 K cells (256 KB) on the IBM VGA; a chip built on this class with more display
        // memory has more cells (see the protected constructor). Seen as one row of bytes,
        // byte b of the memory is plane (b AND 3) of cell (b / 4): the order packed-pixel
        // (chain-4) addressing reaches it in.
        // Not readonly: a chip built on this class can change it while no guest runs, as a card
        // takes more memory chips (ResizeDisplayMemory).
        private uint[] _planes;

        // The cell addresses the memory decode can form (cells - 1): the size of the memory on
        // the IBM VGA. A chip built on this class can decode more addresses than it has memory
        // (SetMemoryDecode); a cell past the memory is absent: reads give _absentCell, writes
        // go nowhere.
        private uint _decodeCellMask;
        private uint _absentCell = 0xFFFFFFFFu;

        // Where a display-memory cell address wraps (cells - 1 at most). The IBM VGA wraps at
        // 64 K cells; a chip built on this class can widen it (SetDisplayAddressWrap), as the
        // Cirrus Logic chips do with their extended address wrap bit.
        private uint _cellMask = PlaneAddrMask;

        // Programmable register files (raw storage; semantics applied in RecomputeConfig).
        private readonly byte[] _crtc = new byte[CrtcRegisterCount];
        private readonly byte[] _seq = new byte[SeqRegisterCount];
        private readonly byte[] _gfx = new byte[GfxRegisterCount];
        private readonly byte[] _attr = new byte[AttrRegisterCount];

        // 256-entry DAC palette, three 6-bit components (R,G,B) per entry.
        private readonly byte[] _dac = new byte[DacEntryCount * 3];

        // Pre-resolved ARGB for each DAC entry (recomputed when a component changes).
        private readonly uint[] _dacArgb = new uint[DacEntryCount];

        // Index latches for the five indexed register files.
        private byte _crtcIndex;
        private byte _seqIndex;
        private byte _gfxIndex;
        private byte _attrIndex;

        // Attribute Controller index/data flip-flop: false = next 0x3C0 write is an
        // index, true = next is data. Reading Input Status 1 resets it to index.
        private bool _attrFlipFlop;

        // Palette-address-source bit (0x3C0 bit 5): when clear the palette is being
        // loaded and the screen is blanked; when set the card displays normally.
        private bool _attrPaletteAddressSource = true;

        // Miscellaneous Output + Feature Control.
        private byte _miscOutput;
        private byte _featureControl;

        // DAC access state machine.
        private byte _dacWriteIndex;
        private byte _dacReadIndex;
        private int _dacRgbPhase;       // 0=R, 1=G, 2=B for the sequential data port
        private bool _dacReading;       // true after a 0x3C7 write (read mode), false after 0x3C8
        private byte _dacPelMask = 0xFF;

        // CPU read latch (loaded on every VRAM read; consumed by the write modes).
        private uint _latch;

        // ── Pre-computed memory-engine configuration (derived from the registers) ──
        private uint _fullMapMask;
        private uint _fullSetReset;
        private uint _fullEnableSetReset;
        private uint _fullNotEnableSetReset;
        private uint _fullEnableAndSetReset;
        private uint _fullBitMask;
        private int _dataRotate;
        private int _rasterOp;
        private int _writeMode;
        private int _readMode;
        private int _colorDontCare;
        private int _colorCompare;
        private bool _chain4;
        private bool _oddEvenWrite;     // SR04 bit 2 clear: A0 picks planes 0/2 or 1/3 for a write
        private bool _oddEvenRead;      // GR05 bit 4 set: A0 picks the plane a read returns
        private bool _chainOddEven;     // GR06 bit 1 set: A0 is replaced in the plane address
        private bool _graphicsMode;
        private uint _apertureBase;
        private uint _apertureLimit;    // inclusive top of the active aperture

        // ── Synthetic raster timing (drives the retrace status bits) ──────────────
        private int _frameTick;
        private int _ticksPerFrame = DefaultTicksPerFrame;
        private int _ticksPerLine = DefaultTicksPerLine;
        private int _activeTicksPerLine = DefaultActiveTicksPerLine;
        private int _vretraceStartTick = DefaultVretraceStartTick;
        private bool _inVerticalRetrace;
        private bool _displayDisabled;

        // The scheduler's wake for this card, or null when it is clocked by hand (no scheduler).
        private DeviceWake? _wake;

        // The monitor on the connector, as the sense comparator sees it (see Monitor).
        private VgaMonitorType _monitor = VgaMonitorType.Colour;

        // When true, Reset() leaves the card in a CGA-compatible 80x25 text state
        // (Sequencer map-mask + odd/even + B8000 aperture pre-programmed) so a machine
        // whose system BIOS is NOT a VGA BIOS — it writes text straight to B8000 and
        // never touches the VGA-specific registers — still produces visible output.
        private readonly bool _cgaCompatiblePowerUp;

        // Synthetic raster timing in character-clock ticks. Sized so that, driven at the
        // ~3.146 MHz VGA character clock, the frame rate is ~60 Hz (3.146 MHz / (100*525)).
        // These only need to make the retrace status bits toggle for BIOS poll loops; the
        // model is not cycle-accurate.
        private const int DefaultTicksPerLine = 100;
        private const int DefaultTicksPerFrame = 100 * 525; // 525 lines
        private const int DefaultActiveTicksPerLine = 80;
        private const int DefaultVretraceStartTick = 100 * 490; // retrace in the last 35 lines

        // Monitor-sense comparator reference, in DAC steps as seen on a line ended in 75 ohms
        // (a line left open shows twice the step). The sense bit reads 1 while every colour
        // line is below this level.
        //
        // ASSUMPTION, not a measured value: no IBM or DAC document found gives the reference
        // voltage. The value is bounded by what IBM's own VGA BIOS (PS/2 Display Adapter ROM,
        // 1986-10-27, sense tables at C000:0428-0477) requires of a working card:
        //  - colour monitor, all lines ended: 14h must read 1 and 2Dh must read 0, so the
        //    reference is above 14h.
        //  - no monitor, all lines open: 04h (seen as 08h) must read 1 and 10h (seen as 20h)
        //    must read 0, so the reference is at or below 20h.
        //  - monochrome monitor (green ended, red and blue open): the colour test 12h,12h,12h
        //    must read 0 through the open red line (seen as 24h); 15h on open blue (seen as
        //    2Ah) must read 0.
        // Every value from 15h to 20h passes all three tables; the middle of that range is used.
        private const int SenseReferenceLevel = 0x1A;

        // ── Display plumbing ──────────────────────────────────────────────────────
        private readonly FrameRateTracker _frameTracker = new FrameRateTracker();
        private DisplayCapabilities _capabilities;
        private DisplayStatistics _displayStats;
        private uint[]? _displayBuffer;
        private bool _hasNewFrame;

        // ── Events ─────────────────────────────────────────────────────────────────

        /// <summary>Raised when the synthetic vertical-sync signal changes level. The machine wires this to its frame-ready / vertical-retrace interrupt path.</summary>
        public event SyncSignalEventHandler? OnVsync;

        // ── Static constructor ──────────────────────────────────────────────────────

        /// <summary>
        /// Build the plane-broadcast lookup tables once for all instances.
        /// </summary>
        static IbmVgaCard()
        {
            for (int b = 0; b < 256; b++)
            {
                uint v = (uint)b;
                s_expandTable[b] = v | (v << 8) | (v << 16) | (v << 24);
            }
            for (int n = 0; n < 16; n++)
            {
                uint v = 0;
                if ((n & 0x01) != 0) v |= 0x000000FFu;
                if ((n & 0x02) != 0) v |= 0x0000FF00u;
                if ((n & 0x04) != 0) v |= 0x00FF0000u;
                if ((n & 0x08) != 0) v |= 0xFF000000u;
                s_fillTable[n] = v;
            }
        }

        // ── Constructors ─────────────────────────────────────────────────────────────

        /// <summary>
        /// Construct a VGA card.
        /// </summary>
        /// <param name="name">
        /// Diagnostic name for logging and the host UI.
        /// </param>
        /// <param name="cgaCompatiblePowerUp">
        /// When true, <see cref="Reset"/> leaves the card in a CGA-compatible 80x25
        /// colour-text state (map mask, odd/even, B8000 aperture pre-programmed) so a
        /// machine whose BIOS writes text directly to B8000 without programming the
        /// VGA-specific registers still renders. Leave false for a faithful blank
        /// power-on (a real VGA BIOS programs every register itself).
        /// </param>
        public IbmVgaCard(string name = "IBM VGA", bool cgaCompatiblePowerUp = false)
            : this(name, cgaCompatiblePowerUp, StandardMemoryBytes)
        {
        }

        /// <summary>
        /// Construct a VGA-compatible chip with a given amount of display memory, for a chip
        /// built on this class (a super-VGA that is a superset of the IBM VGA).
        /// </summary>
        /// <remarks>
        /// <para>With no subclass hook overridden the chip behaves exactly as the IBM VGA: every
        /// CPU and display address still wraps at 64 K cells (256 KB) until the subclass widens
        /// the wrap with <see cref="SetDisplayAddressWrap"/>.</para>
        /// <para><see cref="Reset"/> runs from here, before the subclass constructor body, so a
        /// subclass that overrides it must not depend on anything its constructor body sets.</para>
        /// </remarks>
        /// <param name="name">
        /// Diagnostic name for logging and the host UI.
        /// </param>
        /// <param name="cgaCompatiblePowerUp">
        /// As for the public constructor.
        /// </param>
        /// <param name="memoryBytes">
        /// The display memory in bytes: 256 KB times a power of two.
        /// </param>
        /// <exception cref="ArgumentOutOfRangeException">
        /// Thrown when <paramref name="memoryBytes"/> is not 256 KB times a power of two.
        /// </exception>
        protected IbmVgaCard(string name, bool cgaCompatiblePowerUp, int memoryBytes)
        {
            if (memoryBytes < StandardMemoryBytes || (memoryBytes & (memoryBytes - 1)) != 0)
            {
                throw new ArgumentOutOfRangeException(nameof(memoryBytes), memoryBytes,
                    "Display memory must be 256 KB times a power of two.");
            }
            _planes = new uint[memoryBytes / 4];
            _decodeCellMask = (uint)(_planes.Length - 1);
            Name = name;
            _cgaCompatiblePowerUp = cgaCompatiblePowerUp;

            _displayStats = new DisplayStatistics { FrameCount = 0, CurrentFPS = 0.0, VideoMode = "Unknown" };
            _capabilities = new DisplayCapabilities
            {
                Type = DisplayType.Primary,
                IsActive = true,
                Priority = 200,
                RefreshRate = 70.0,
                ColorDepth = 8,
                ScaleFactor = 1,
                XFactor = 1,
                YFactor = 1,
                DisplayName = name,
                RenderingMode = DisplayRenderingMode.Frame,
                CrystalHz = 25_175_000,
                SupportedVideoModes = new[]
                {
                    "VGA 80x25 colour text (mode 03h)",
                    "VGA 320x200x256 (mode 13h)",
                    "EGA/VGA 640x350x16 planar (mode 10h)",
                    "VGA 640x480x16 planar (mode 12h)",
                },
            };

            Reset();
        }

        // ── Properties ───────────────────────────────────────────────────────────────

        /// <summary>True when the Graphics Controller selects a graphics mode (clear = alphanumeric/text).</summary>
        public bool IsGraphicsMode => _graphicsMode;

        /// <summary>True when chain-4 (256-colour mode 13h) addressing is engaged.</summary>
        public bool IsChain4 => _chain4;

        /// <summary>The current write mode (0-3) selected by the Graphics Controller Mode register.</summary>
        public int WriteMode => _writeMode;

        /// <summary>The current read mode (0-1) selected by the Graphics Controller Mode register.</summary>
        public int ReadMode => _readMode;

        /// <summary>
        /// The monitor plugged into the card, which decides what the sense bit in Input Status 0 reads.
        /// </summary>
        /// <remarks>
        /// A colour monitor by default. The VGA BIOS reads the sense bit at power-on to pick
        /// colour or monochrome start-up modes, and gives up on the display when no monitor
        /// answers.
        /// </remarks>
        public VgaMonitorType Monitor
        {
            get => _monitor;
            set => _monitor = value;
        }

        /// <summary>
        /// Gets the size of the display memory in bytes (256 KB on the IBM VGA).
        /// </summary>
        public int DisplayMemoryBytes => _planes.Length * 4;

        /// <summary>
        /// Gets whether a chip built on this class has switched the CPU to packed-pixel
        /// addressing of its own; the memory engine then addresses memory as in chain-4.
        /// </summary>
        /// <remarks>
        /// Never on the IBM VGA. A subclass that changes the answer calls
        /// <see cref="RecomputeConfig"/> so the memory engine sees it.
        /// </remarks>
        protected virtual bool ExtendedPackedAddressing => false;

        /// <summary>
        /// Gets the DAC pixel mask (port 3C6h) as the guest last wrote it.
        /// </summary>
        protected byte PixelMask => _dacPelMask;

        // ── IDisplayChip ───────────────────────────────────────────────────────────

        /// <inheritdoc/>
        public DisplayCapabilities Capabilities => _capabilities;

        /// <inheritdoc/>
        public DisplayStatistics GetDisplayStatistics() => _displayStats;

        /// <inheritdoc/>
        public bool HasNewFrame
        {
            get
            {
                bool result = _hasNewFrame;
                _hasNewFrame = false;
                return result;
            }
        }

        /// <inheritdoc/>
        /// <remarks>Renders the current frame from display memory on demand, so the host always pulls an up-to-date framebuffer.</remarks>
        public uint[]? GetDisplayBuffer()
        {
            RenderFrame();
            _hasNewFrame = false;
            return _displayBuffer;
        }

        /// <inheritdoc/>
        public void SetActive(bool active) => _capabilities.IsActive = active;

        // ── Scheduling ─────────────────────────────────────────────────────────────

        /// <summary>
        /// Runs the raster counter for every clock this call stands for.
        /// </summary>
        /// <remarks>
        /// A call after a sleep stands for the clocks slept through as well
        /// (<see cref="SchedulerTick.Clocks"/>). Those only count (<see cref="ClocksUntilWork"/>), so
        /// the counter goes on by their number at once; the last clock is run through
        /// <see cref="Tick"/>, the same routine an ordinary clock runs. A call for more clocks than
        /// that, as a test may make, runs each through it.
        /// </remarks>
        /// <param name="tick">
        /// The scheduler's tick; only its clock count is used.
        /// </param>
        public override void Clock(in SchedulerTick tick)
        {
            long clocks = tick.Clocks;
            if (clocks > 1 && clocks - 1 <= ClocksUntilWork())
            {
                _frameTick += (int)(clocks - 1);
                clocks = 1;
            }
            for (long i = 0; i < clocks; i++)
            {
                Tick();
            }
        }

        /// <inheritdoc/>
        public void AttachWake(DeviceWake wake, double clockHz) => _wake = wake;

        /// <summary>
        /// How many of the card's next clocks only count.
        /// </summary>
        /// <remarks>
        /// The counter's clock changes what the CPU can see only at these points:
        ///  - the end of a line's active part, where display-enable turns off.
        ///  - the start of the next line, where it turns on again or vertical retrace starts.
        ///  - the end of the frame, where the counter wraps and vertical retrace ends.
        /// Every clock before the next of those only counts. The CPU sees the counter only
        /// through a port read, and every port read wakes the card first, so a status read or a
        /// sense-line check sees the beam where it is now.
        /// </remarks>
        /// <returns>
        /// The clocks before the next of those points; 0 when the next clock is one.
        /// </returns>
        public long ClocksUntilWork()
        {
            if (_ticksPerLine <= 0 || _ticksPerFrame <= 0)
            {
                return 0;
            }
            int frameTick = _frameTick;
            int toChange;
            if (frameTick >= _vretraceStartTick)
            {
                toChange = _ticksPerFrame - frameTick;           // the wrap ends vertical retrace
            }
            else
            {
                int lineTick = frameTick % _ticksPerLine;
                toChange = lineTick < _activeTicksPerLine
                    ? _activeTicksPerLine - lineTick             // display-enable turns off
                    : _ticksPerLine - lineTick;                  // the next line starts
            }
            return toChange > 1 ? toChange - 1 : 0;
        }

        /// <summary>
        /// Advance the synthetic raster counter by one character / dot clock. This
        /// keeps the Input-Status-1 retrace bits toggling (so BIOS retrace-wait loops
        /// make progress) and latches a fresh frame at the start of vertical retrace.
        /// </summary>
        public override void Tick()
        {
            _frameTick++;
            if (_frameTick >= _ticksPerFrame)
            {
                _frameTick = 0;
            }

            bool wasVretrace = _inVerticalRetrace;
            _inVerticalRetrace = _frameTick >= _vretraceStartTick;

            int lineTick = _ticksPerLine > 0 ? _frameTick % _ticksPerLine : 0;
            _displayDisabled = _inVerticalRetrace || lineTick >= _activeTicksPerLine;

            if (_inVerticalRetrace && !wasVretrace)
            {
                // Rising edge of vertical retrace = a field just finished.
                OnVsync?.Invoke(true);
                _hasNewFrame = true;
                RecordFrameRendered();
            }
            else if (!_inVerticalRetrace && wasVretrace)
            {
                OnVsync?.Invoke(false);
            }
        }

        // ── Public methods ───────────────────────────────────────────────────────────

        /// <inheritdoc/>
        public override void Reset()
        {
            Array.Clear(_planes, 0, _planes.Length);
            _cellMask = PlaneAddrMask;
            Array.Clear(_crtc, 0, _crtc.Length);
            Array.Clear(_seq, 0, _seq.Length);
            Array.Clear(_gfx, 0, _gfx.Length);
            Array.Clear(_attr, 0, _attr.Length);

            _crtcIndex = 0;
            _seqIndex = 0;
            _gfxIndex = 0;
            _attrIndex = 0;
            _attrFlipFlop = false;
            _attrPaletteAddressSource = true;

            // Power-on defaults: colour CRTC decode + RAM enabled (Misc bits 0,1).
            _miscOutput = (byte)(VgaMiscOutputBits.IoAddressSelect | VgaMiscOutputBits.RamEnable);
            _featureControl = 0;

            _dacWriteIndex = 0;
            _dacReadIndex = 0;
            _dacRgbPhase = 0;
            _dacReading = false;
            _dacPelMask = 0xFF;
            _latch = 0;

            _frameTick = 0;
            _inVerticalRetrace = false;
            _displayDisabled = false;

            InitDefaultDacPalette();
            InitDefaultAttributePalette();

            if (_cgaCompatiblePowerUp)
            {
                ApplyCgaCompatibleTextState();
            }

            RecomputeConfig();

            _hasNewFrame = false;
            _frameTracker.Reset();
            _displayStats.FrameCount = 0;
            _displayStats.CurrentFPS = 0.0;
            _displayStats.DroppedFrames = 0;
            _displayStats.LastFrameTime = 0.0;
            _displayStats.VideoMode = "Unknown";
        }

        // ── Protected — for a chip built on this class ──────────────────────────────

        /// <summary>
        /// Reads one CRT controller register as the guest last wrote it.
        /// </summary>
        /// <param name="index">
        /// The register index, 00h-18h.
        /// </param>
        /// <returns>
        /// The register's value.
        /// </returns>
        protected byte GetCrtcRegister(int index) => _crtc[index];

        /// <summary>
        /// Reads one Sequencer register as the guest last wrote it.
        /// </summary>
        /// <param name="index">
        /// The register index, 0-4.
        /// </param>
        /// <returns>
        /// The register's value.
        /// </returns>
        protected byte GetSequencerRegister(int index) => _seq[index];

        /// <summary>
        /// Reads one Graphics Controller register as the guest last wrote it.
        /// </summary>
        /// <param name="index">
        /// The register index, 0-8.
        /// </param>
        /// <returns>
        /// The register's value.
        /// </returns>
        protected byte GetGraphicsRegister(int index) => _gfx[index];

        /// <summary>
        /// Reads one Attribute Controller register as the guest last wrote it.
        /// </summary>
        /// <param name="index">
        /// The register index, 00h-14h.
        /// </param>
        /// <returns>
        /// The register's value.
        /// </returns>
        protected byte GetAttributeRegister(int index) => _attr[index];

        /// <summary>
        /// Gets the colour one DAC entry shows, as 0xAARRGGBB.
        /// </summary>
        /// <param name="index">
        /// The DAC entry, 0-255.
        /// </param>
        /// <returns>
        /// The colour.
        /// </returns>
        protected uint GetDacColour(int index) => _dacArgb[index & 0xFF];

        /// <summary>
        /// Gets the DAC entry the next write to the DAC data port (3C9h) goes to (port 3C8h).
        /// </summary>
        protected int DacWriteIndex => _dacWriteIndex;

        /// <summary>
        /// Gets the DAC entry the next read of the DAC data port comes from (port 3C7h).
        /// </summary>
        protected int DacReadIndex => _dacReadIndex;

        /// <summary>
        /// Gets which colour component the next DAC data access is: 0 red, 1 green, 2 blue.
        /// </summary>
        protected int DacComponent => _dacRgbPhase;

        /// <summary>
        /// Steps the DAC write sequence as a data-port write does (next component; after blue,
        /// the next entry) without storing anything, for a chip built on this class that took
        /// the component into a colour register of its own.
        /// </summary>
        protected void StepDacWrite()
        {
            _dacRgbPhase++;
            if (_dacRgbPhase >= 3)
            {
                _dacRgbPhase = 0;
                _dacWriteIndex++;
            }
        }

        /// <summary>
        /// Steps the DAC read sequence as a data-port read does, for a chip built on this class
        /// that answered the read from a colour register of its own.
        /// </summary>
        protected void StepDacRead()
        {
            _dacRgbPhase++;
            if (_dacRgbPhase >= 3)
            {
                _dacRgbPhase = 0;
                _dacReadIndex++;
            }
        }

        /// <summary>
        /// Reads one byte of display memory by its address in the memory seen as one row of
        /// bytes (packed-pixel order: plane = address AND 3, cell = address / 4), with no side
        /// effect.
        /// </summary>
        /// <param name="address">
        /// The byte address; it wraps where the memory decode wraps (the size of the memory unless
        /// <see cref="SetMemoryDecode"/> says otherwise).
        /// </param>
        /// <returns>
        /// The byte.
        /// </returns>
        protected byte ReadDisplayMemory(uint address)
        {
            uint cell = (address >> 2) & _decodeCellMask;
            uint data = cell < (uint)_planes.Length ? _planes[cell] : _absentCell;
            return (byte)(data >> (int)((address & 3) * 8));
        }

        /// <summary>
        /// Writes one byte of display memory by its address in the memory seen as one row of
        /// bytes (packed-pixel order), past every register of the memory engine.
        /// </summary>
        /// <param name="address">
        /// The byte address; it wraps where the memory decode wraps (the size of the memory unless
        /// <see cref="SetMemoryDecode"/> says otherwise).
        /// </param>
        /// <param name="value">
        /// The byte.
        /// </param>
        protected void WriteDisplayMemory(uint address, byte value)
        {
            uint cell = (address >> 2) & _decodeCellMask;
            if (cell >= (uint)_planes.Length)
            {
                // No memory there: the write goes nowhere.
                return;
            }
            int shift = (int)((address & 3) * 8);
            _planes[cell] = (_planes[cell] & ~(0xFFu << shift)) | ((uint)value << shift);
        }

        /// <summary>
        /// Sets where display-memory cell addresses wrap, for the CPU and the display alike.
        /// </summary>
        /// <param name="cellCount">
        /// The number of 4-plane cells before the address wraps: a power of two from 64 K (the
        /// IBM VGA's 256 KB) up to the cells the memory decode forms (the whole memory unless
        /// <see cref="SetMemoryDecode"/> says otherwise).
        /// </param>
        /// <exception cref="ArgumentOutOfRangeException">
        /// Thrown when <paramref name="cellCount"/> is not a power of two from 64 K to the cells
        /// the memory decode forms.
        /// </exception>
        protected void SetDisplayAddressWrap(int cellCount)
        {
            if (cellCount < (int)(PlaneAddrMask + 1) || (uint)cellCount > _decodeCellMask + 1 || (cellCount & (cellCount - 1)) != 0)
            {
                throw new ArgumentOutOfRangeException(nameof(cellCount), cellCount,
                    "The wrap must be a power of two from 64 K cells to the cells the memory decode forms.");
            }
            _cellMask = (uint)(cellCount - 1);
        }

        /// <summary>
        /// Sets how many display-memory addresses the chip's memory decode forms, which can be
        /// more than the memory fitted, and what the chip reads where no memory answers.
        /// </summary>
        /// <remarks>
        /// <para>A super-VGA addresses its memory as banks of DRAM chips; a card can leave a
        /// bank empty. A byte address past the decode wraps; one inside the decode but past
        /// the memory fitted is absent: a read gives <paramref name="absentCell"/> (the levels
        /// the chip's memory data pins float to), a write goes nowhere. This holds for the CPU
        /// path, the display and <see cref="ReadDisplayMemory"/> alike.</para>
        /// <para>The wrap of <see cref="SetDisplayAddressWrap"/> is brought down to the new
        /// decode when it is larger.</para>
        /// </remarks>
        /// <param name="decodedBytes">
        /// The bytes the decode addresses: 256 KB times a power of two.
        /// </param>
        /// <param name="absentCell">
        /// The four bytes (plane 0 in bits 7:0) an access past the memory fitted reads.
        /// </param>
        /// <exception cref="ArgumentOutOfRangeException">
        /// Thrown when <paramref name="decodedBytes"/> is not 256 KB times a power of two.
        /// </exception>
        protected void SetMemoryDecode(int decodedBytes, uint absentCell)
        {
            if (decodedBytes < StandardMemoryBytes || (decodedBytes & (decodedBytes - 1)) != 0)
            {
                throw new ArgumentOutOfRangeException(nameof(decodedBytes), decodedBytes,
                    "The decode must be 256 KB times a power of two.");
            }
            _decodeCellMask = (uint)(decodedBytes / 4 - 1);
            _absentCell = absentCell;
            if (_cellMask > _decodeCellMask)
            {
                _cellMask = _decodeCellMask;
            }
        }

        /// <summary>
        /// Changes the display memory fitted, for a chip built on this class whose card can
        /// carry more or fewer memory chips. The memory is cleared, as at power-on.
        /// </summary>
        /// <remarks>
        /// Call it only while no guest runs (when the card is fitted, before a reset). The
        /// memory decode (<see cref="SetMemoryDecode"/>) and the wrap stay as they are.
        /// </remarks>
        /// <param name="memoryBytes">
        /// The display memory in bytes: 256 KB times a power of two.
        /// </param>
        /// <exception cref="ArgumentOutOfRangeException">
        /// Thrown when <paramref name="memoryBytes"/> is not 256 KB times a power of two.
        /// </exception>
        protected void ResizeDisplayMemory(int memoryBytes)
        {
            if (memoryBytes < StandardMemoryBytes || (memoryBytes & (memoryBytes - 1)) != 0)
            {
                throw new ArgumentOutOfRangeException(nameof(memoryBytes), memoryBytes,
                    "Display memory must be 256 KB times a power of two.");
            }
            if (memoryBytes / 4 != _planes.Length)
            {
                _planes = new uint[memoryBytes / 4];
            }
            else
            {
                Array.Clear(_planes, 0, _planes.Length);
            }
        }

        /// <summary>
        /// Lets a chip built on this class answer an I/O read itself before the VGA does.
        /// </summary>
        /// <remarks>
        /// Called for every port the chip decodes (after the colour/monochrome port choice).
        /// The IBM VGA answers nothing here.
        /// </remarks>
        /// <param name="port">
        /// The I/O port.
        /// </param>
        /// <param name="peek">
        /// True for a debugger read that must change nothing.
        /// </param>
        /// <param name="value">
        /// The byte read, when the subclass answered.
        /// </param>
        /// <returns>
        /// True when the subclass answered; false to let the VGA answer.
        /// </returns>
        protected virtual bool TryReadExtensionPort(uint port, bool peek, out byte value)
        {
            value = 0;
            return false;
        }

        /// <summary>
        /// Lets a chip built on this class take an I/O write itself before the VGA does.
        /// </summary>
        /// <remarks>
        /// Called for every port the chip decodes. A subclass may also watch a write and still
        /// return false, so the VGA takes it as well (an index register both keep).
        /// </remarks>
        /// <param name="port">
        /// The I/O port.
        /// </param>
        /// <param name="value">
        /// The byte written.
        /// </param>
        /// <returns>
        /// True when the subclass took the write; false to let the VGA take it.
        /// </returns>
        protected virtual bool TryWriteExtensionPort(uint port, byte value) => false;

        /// <summary>
        /// Turns a CPU address inside the active memory window into the display-memory address
        /// the memory engine decodes (before the chain-4, odd/even or planar decode).
        /// </summary>
        /// <remarks>
        /// The IBM VGA uses the offset into the window as it is. A chip with bank registers
        /// adds its bank offset here.
        /// </remarks>
        /// <param name="windowOffset">
        /// The CPU address minus the start of the active window.
        /// </param>
        /// <returns>
        /// The display-memory address.
        /// </returns>
        protected virtual uint ToDisplayAddress(uint windowOffset) => windowOffset;

        /// <summary>
        /// Lets a chip built on this class take a CPU write into the memory window itself, for
        /// a write path the IBM VGA does not have (write modes past 3, addressing that shifts the
        /// CPU address). The IBM VGA takes every write itself.
        /// </summary>
        /// <param name="windowOffset">
        /// The CPU address minus the start of the active window.
        /// </param>
        /// <param name="value">
        /// The byte the CPU wrote.
        /// </param>
        /// <returns>
        /// True when the subclass took the write; false for the VGA's own write path.
        /// </returns>
        protected virtual bool TryExtendedWrite(uint windowOffset, byte value) => false;

        /// <summary>
        /// Lets a chip built on this class answer a CPU read of the memory window itself. The IBM
        /// VGA answers every read itself.
        /// </summary>
        /// <param name="windowOffset">
        /// The CPU address minus the start of the active window.
        /// </param>
        /// <param name="peek">
        /// True for a debugger read that must change nothing (no latch load).
        /// </param>
        /// <param name="value">
        /// The byte read, when the subclass answered.
        /// </param>
        /// <returns>
        /// True when the subclass answered; false for the VGA's own read path.
        /// </returns>
        protected virtual bool TryExtendedRead(uint windowOffset, bool peek, out byte value)
        {
            value = 0;
            return false;
        }

        /// <summary>
        /// Lets a chip built on this class draw a picture mode the IBM VGA does not have.
        /// </summary>
        /// <param name="width">
        /// The picture's width in dots.
        /// </param>
        /// <param name="height">
        /// The picture's height in lines.
        /// </param>
        /// <param name="colourDepth">
        /// Bits per dot.
        /// </param>
        /// <param name="modeName">
        /// The mode as shown to the user.
        /// </param>
        /// <returns>
        /// True when the subclass draws the picture (<see cref="RenderExtendedPicture"/>);
        /// false for the VGA's own text, 16-colour and 256-colour paths.
        /// </returns>
        protected virtual bool TryGetExtendedPicture(out int width, out int height, out int colourDepth, out string modeName)
        {
            width = 0;
            height = 0;
            colourDepth = 0;
            modeName = string.Empty;
            return false;
        }

        /// <summary>
        /// Draws the picture of a mode <see cref="TryGetExtendedPicture"/> claimed.
        /// </summary>
        /// <param name="buffer">
        /// The frame, one 0xAARRGGBB value per dot, row after row.
        /// </param>
        /// <param name="width">
        /// The frame's width in dots.
        /// </param>
        /// <param name="height">
        /// The frame's height in lines.
        /// </param>
        protected virtual void RenderExtendedPicture(uint[] buffer, int width, int height)
        {
        }

        /// <summary>
        /// Draws on top of the finished frame, for a chip built on this class with something
        /// the IBM VGA does not have (a hardware mouse pointer). The IBM VGA draws nothing.
        /// </summary>
        /// <param name="buffer">
        /// The frame, one 0xAARRGGBB value per dot, row after row.
        /// </param>
        /// <param name="width">
        /// The frame's width in dots.
        /// </param>
        /// <param name="height">
        /// The frame's height in lines.
        /// </param>
        protected virtual void RenderOverlay(uint[] buffer, int width, int height)
        {
        }

        // ── Private — configuration ──────────────────────────────────────────────────

        /// <summary>
        /// Recompute every derived memory-engine value from the raw register files.
        /// Called after any write that can change addressing or raster-op behaviour; a chip
        /// built on this class calls it after a write to one of its own registers that does.
        /// </summary>
        protected void RecomputeConfig()
        {
            byte mapMask = (byte)(_seq[(int)VgaSequencerRegister.MapMask] & 0x0F);
            byte setReset = (byte)(_gfx[(int)VgaGraphicsRegister.SetReset] & 0x0F);
            byte enableSetReset = (byte)(_gfx[(int)VgaGraphicsRegister.EnableSetReset] & 0x0F);
            byte dataRotate = _gfx[(int)VgaGraphicsRegister.DataRotate];
            byte mode = _gfx[(int)VgaGraphicsRegister.Mode];
            byte misc = _gfx[(int)VgaGraphicsRegister.Miscellaneous];
            byte bitMask = _gfx[(int)VgaGraphicsRegister.BitMask];
            byte seqMemMode = _seq[(int)VgaSequencerRegister.MemoryMode];

            _fullMapMask = s_fillTable[mapMask];
            _fullSetReset = s_fillTable[setReset];
            _fullEnableSetReset = s_fillTable[enableSetReset];
            _fullNotEnableSetReset = ~_fullEnableSetReset;
            _fullEnableAndSetReset = _fullSetReset & _fullEnableSetReset;
            _fullBitMask = s_expandTable[bitMask];

            _dataRotate = dataRotate & 0x07;
            _rasterOp = (dataRotate >> 3) & 0x03;
            _writeMode = mode & 0x03;
            _readMode = (mode >> 3) & 0x01;
            _colorDontCare = _gfx[(int)VgaGraphicsRegister.ColorDontCare] & 0x0F;
            _colorCompare = _gfx[(int)VgaGraphicsRegister.ColorCompare] & 0x0F;

            // Chain-4 from the Sequencer, or the packed-pixel addressing of a chip built on this
            // class (ExtendedPackedAddressing; never on the IBM VGA).
            _chain4 = (seqMemMode & (byte)VgaSequencerMemoryModeBits.Chain4) != 0 || ExtendedPackedAddressing;
            bool oddEvenDisable = (seqMemMode & (byte)VgaSequencerMemoryModeBits.OddEvenDisable) != 0;
            bool chainOddEven = (misc & (byte)VgaGraphicsMiscBits.ChainOddEven) != 0;
            // Odd/even host addressing is three separate switches on the real card (IBM text as
            // quoted by FreeVGA, "VGA Sequencer Registers" and "Graphics Registers"):
            //  - SR04 bit 2, "When this bit is set to 0, even system addresses access maps 0
            //    and 2, while odd system addresses access maps 1 and 3" - the WRITE plane pick;
            //  - GR05 bit 4, "Host Odd/Even Memory Read Addressing Enable" - the READ plane pick;
            //  - GR06 bit 1, "directs the system address bit, A0, to be replaced by a
            //    higher-order bit" - the plane ADDRESS. The address is never shifted down: the
            //    character of text cell n sits at plane 0 offset 2n, and the CRT controller's
            //    word mode (CR17 bit 6) fetches it there (see ToMemoryAddress).
            _oddEvenWrite = !_chain4 && !oddEvenDisable;
            _oddEvenRead = !_chain4 && (mode & (byte)VgaGraphicsModeBits.OddEven) != 0;
            _chainOddEven = !_chain4 && chainOddEven;
            _graphicsMode = (misc & (byte)VgaGraphicsMiscBits.GraphicsMode) != 0;

            // Aperture (memory map select, GR06 bits 2-3).
            int mapSelect = (misc & (byte)VgaGraphicsMiscBits.MemoryMapMask) >> 2;
            switch (mapSelect)
            {
                case 0: _apertureBase = 0xA0000; _apertureLimit = 0xBFFFF; break; // 128 KB
                case 1: _apertureBase = 0xA0000; _apertureLimit = 0xAFFFF; break; // 64 KB
                case 2: _apertureBase = 0xB0000; _apertureLimit = 0xB7FFF; break; // 32 KB
                default: _apertureBase = 0xB8000; _apertureLimit = 0xBFFFF; break; // 32 KB
            }

            // NOTE: capabilities + framebuffer sizing are deliberately NOT done here.
            // RecomputeConfig runs on every register write; allocating a framebuffer on
            // each one would thrash (and a BIOS that spams a video port could OOM the
            // host). The framebuffer is sized lazily in RenderFrame instead.
        }

        /// <summary>
        /// Load a standard power-on VGA palette so 256-colour modes are not all-black
        /// before the BIOS programs the DAC. The first 16 entries are the CGA colours;
        /// 16-31 a grey ramp; 32-255 a coarse colour ramp.
        /// </summary>
        private void InitDefaultDacPalette()
        {
            // First 16 = CGA / EGA default colours (6-bit components).
            byte[] cga = new byte[]
            {
                0,0,0,   0,0,42,  0,42,0,  0,42,42,
                42,0,0,  42,0,42, 42,21,0, 42,42,42,
                21,21,21,21,21,63,21,63,21,21,63,63,
                63,21,21,63,21,63,63,63,21,63,63,63
            };
            for (int i = 0; i < cga.Length; i++)
            {
                _dac[i] = cga[i];
            }

            // 16-31: grey ramp.
            for (int i = 16; i < 32; i++)
            {
                byte g = (byte)(((i - 16) * 63) / 15);
                _dac[i * 3 + 0] = g;
                _dac[i * 3 + 1] = g;
                _dac[i * 3 + 2] = g;
            }

            // 32-255: a coarse 6/6/6-ish colour spread so default 256-colour output
            // is at least non-uniform; the BIOS replaces this with the real ramp.
            for (int i = 32; i < DacEntryCount; i++)
            {
                _dac[i * 3 + 0] = (byte)((i & 0x07) * 9);
                _dac[i * 3 + 1] = (byte)(((i >> 3) & 0x07) * 9);
                _dac[i * 3 + 2] = (byte)(((i >> 6) & 0x03) * 21);
            }

            for (int i = 0; i < DacEntryCount; i++)
            {
                RefreshDacArgb(i);
            }
        }

        /// <summary>
        /// Resolve the cached ARGB colour for one DAC entry from its three 6-bit
        /// components (scaled 6-bit to 8-bit by replicating the high bits).
        /// </summary>
        /// <param name="index">
        /// DAC entry to refresh (0-255).
        /// </param>
        private void RefreshDacArgb(int index)
        {
            int r6 = _dac[index * 3 + 0] & 0x3F;
            int g6 = _dac[index * 3 + 1] & 0x3F;
            int b6 = _dac[index * 3 + 2] & 0x3F;
            uint r = (uint)((r6 << 2) | (r6 >> 4));
            uint g = (uint)((g6 << 2) | (g6 >> 4));
            uint b = (uint)((b6 << 2) | (b6 >> 4));
            _dacArgb[index] = 0xFF000000u | (r << 16) | (g << 8) | b;
        }

        private void RecordFrameRendered()
        {
            _frameTracker.RecordFrame();
            _displayStats.FrameCount = _frameTracker.FrameCount;
            _displayStats.CurrentFPS = _frameTracker.CurrentFPS;
            _displayStats.LastFrameTime = _frameTracker.LastFrameTimeMs;
            _displayStats.DroppedFrames = _frameTracker.DroppedFrames;
            _capabilities.FrameCount = (int)_frameTracker.FrameCount;
        }
    }
}
