//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Chips;
using RetroCore.Chips.Base;

namespace RetroCore.Chips.Sinclair
{
    /// <summary>
    /// The ZX Spectrum ULA (Uncommitted Logic Array) — the Ferranti gate array
    /// that drives video, the 50 Hz interrupt, the keyboard read multiplexer,
    /// the border-colour latch, and the beeper bit shadow.
    /// </summary>
    /// <remarks>
    /// The ULA is both:
    ///  - an <see cref="IDisplayChip"/> (via <see cref="DisplayChipBase"/>) that
    ///    owns the 16 KB screen bank ($4000-$7FFF on 48K) and rasterises the
    ///    256x192 attribute-cell image into an ARGB framebuffer, and
    ///  - an <see cref="IIODevice"/> on port $FE — the ULA decodes any port whose
    ///    A0 line is low (every even port), reading the keyboard / EAR-in and
    ///    latching border colour + the beeper (MIC/EAR) bits on write.
    ///
    /// Timing is hand-ticked one T-state per <see cref="Tick"/> by the machine's
    /// Run loop (the canonical Z80 micro pattern — see Tiki100Machine). One frame
    /// of T-states (69888 on 48K, 70908 on 128K) raises a single IM 1 interrupt
    /// and a VSYNC. Rasterisation happens lazily in <see cref="GetDisplayBuffer"/>
    /// (re-using the cached framebuffer — no per-frame allocation).
    ///
    /// Contended-memory timing is deliberately NOT modelled in this version
    /// (matches the legacy emulator). See the package README "Known limitations".
    ///
    /// Datasheet / layout sources (preserved from the legacy port):
    ///  - Screen layout: http://www.breakintoprogram.co.uk/computers/zx-spectrum/screen-memory-layout
    ///  - 48K timing:    http://rk.nvg.ntnu.no/sinclair/faq/tech_48.html#48K
    ///  - 128K timing:   http://rk.nvg.ntnu.no/sinclair/faq/tech_128.html
    /// </remarks>
    [Chip(50,
        Name = "ULA",
        Manufacturer = "Ferranti / Sinclair Research",
        PartNumber = "ULA 5C/6C",
        Year = 1982,
        Description = "ZX Spectrum Uncommitted Logic Array — 256x192 attribute-cell video, 50 Hz IM 1 interrupt, port $FE keyboard / border / beeper multiplexer.")]
    [ChipRegisterMap(typeof(UlaRegister), OnPorts = true)]
    [ChipIndirectRegisterMap(typeof(UlaWrittenRegister), RegionName = "Written")]
    public sealed class Ula : DisplayChipBase, IIODevice, IIndirectRegisterFile
    {
        // ── Delegates ───────────────────────────────────────────────────────

        /// <summary>
        /// Handler the machine wires to its keyboard matrix. Given the high
        /// address byte (A8-A15, the active-low row selector placed on the bus by
        /// the IN A,($FE) / IN r,(C) instruction), returns the 5 active-low column
        /// bits (bits 0-4) for every selected row ANDed together.
        /// </summary>
        /// <param name="rowSelect">High address byte selecting one or more rows (active low).</param>
        /// <returns>5-bit active-low column data in bits 0-4 (1 = key up, 0 = key down).</returns>
        public delegate byte UlaKeyboardScanHandler(byte rowSelect);

        /// <summary>Raised once per video frame at vertical retrace — the IM 1 interrupt source.</summary>
        public delegate void UlaInterruptHandler();

        /// <summary>Raised when the port $FE beeper bits change (MIC = bit 3, EAR/speaker = bit 4).</summary>
        /// <param name="earBit">EAR / speaker bit (port $FE bit 4) — the audible beeper line.</param>
        /// <param name="micBit">MIC bit (port $FE bit 3) — tape output.</param>
        public delegate void UlaBeeperHandler(bool earBit, bool micBit);

        // ── Events ──────────────────────────────────────────────────────────

        /// <summary>Fires once per frame (50 Hz) — the machine bridges this to the Z80 INT line.</summary>
        public event UlaInterruptHandler? OnInterruptRaised;

        /// <summary>
        /// Fires <see cref="UlaConstants.InterruptTStates"/> T-states after
        /// <see cref="OnInterruptRaised"/>, when the ULA lets go of the INT line. The Z80 has no
        /// memory for the request, so one that ends while interrupts are off is lost.
        /// </summary>
        public event UlaInterruptHandler? OnInterruptEnded;

        /// <summary>Fires when the beeper MIC/EAR bits change — the machine bridges this to the Beeper chip.</summary>
        public event UlaBeeperHandler? OnBeeperBitsChanged;

        // ── Fields ──────────────────────────────────────────────────────────

        private readonly UlaVariant _variant;
        private readonly int _tStatesPerFrame;

        // Owned 16 KB screen bank (48K: $4000-$7FFF). Also the default rasterise source.
        private readonly byte[] _ram;

        // Rasterise source — defaults to the owned RAM. The 128K machine repoints
        // this to whichever bank array holds the active (shadow) screen.
        private byte[] _screenSource;
        private int _screenSourceOffset;

        // Framebuffer geometry (inner screen + symmetric border).
        private readonly int _border;
        private readonly int _width;
        private readonly int _height;

        // Precomputed non-linear bitmap row offsets (one per visible scanline).
        private readonly int[] _rowOffset = new int[UlaConstants.ScreenHeight];

        // Port $FE state.
        private int _borderColour;          // 0..7
        private bool _micBit;               // port $FE bit 3
        private bool _earBit;               // port $FE bit 4 (speaker)
        private bool _earInput;             // port $FE read bit 6 (tape in)

        // Frame timing + FLASH.
        private int _frameTStateCounter;
        private bool _interruptActive;      // the ULA holds the Z80's INT line low
        private int _flashFrameCounter;
        private bool _flashState;

        /// <summary>The keyboard scan handler the machine wires up (live read — advances the paste queue). Null until set.</summary>
        public UlaKeyboardScanHandler? OnKeyboardScan;

        /// <summary>
        /// Optional non-advancing keyboard scan for debug-safe peeks (the Cli
        /// <c>chip.read</c> browser). Returns the same columns as
        /// <see cref="OnKeyboardScan"/> but must NOT advance the paste queue or any
        /// scan state. Null falls back to <see cref="OnKeyboardScan"/>.
        /// </summary>
        public UlaKeyboardScanHandler? OnKeyboardPeek;

        // ── Constructor ─────────────────────────────────────────────────────

        /// <summary>
        /// Construct the ULA. The chip owns a 16 KB screen bank mapped at
        /// <paramref name="screenBankBase"/> (typically $4000) and rasterises the
        /// first 6912 bytes of it.
        /// </summary>
        /// <param name="variant">Timing / decoding variant (48K vs 128K).</param>
        /// <param name="screenBankBase">Bus base address of the owned 16 KB screen bank (default $4000).</param>
        /// <param name="border">Border width on every side, in pixels (default 20).</param>
        /// <param name="name">Diagnostic instance label.</param>
        public Ula(UlaVariant variant, uint screenBankBase = 0x4000, int border = UlaConstants.DefaultBorder, string name = "ULA")
            : base(screenBankBase, 0x4000, name)
        {
            _variant = variant;
            _tStatesPerFrame = variant == UlaVariant.Ula128K
                ? UlaConstants.TStatesPerFrame128K
                : UlaConstants.TStatesPerFrame48K;

            _ram = new byte[0x4000];
            _screenSource = _ram;
            _screenSourceOffset = 0;

            _border = border;
            _width = UlaConstants.ScreenWidth + (border * 2);
            _height = UlaConstants.ScreenHeight + (border * 2);
            _displayBuffer = new uint[_width * _height];

            for (int y = 0; y < UlaConstants.ScreenHeight; y++)
                _rowOffset[y] = UlaConstants.RowOffset(y);

            // FLASH counter must start at the full period; the machine calls
            // Reset() too, but a freshly-constructed ULA (e.g. in chip unit
            // tests) must not toggle FLASH on its very first frame.
            _flashFrameCounter = UlaConstants.FlashPeriodFrames;

            _capabilities = new DisplayCapabilities
            {
                Width = _width,
                Height = _height,
                XFactor = 0,
                YFactor = 0,
                ScaleFactor = 1,
                RefreshRate = 50.0,
                ColorDepth = UlaPalette.ColourCount,
                DisplayName = "ZX Spectrum ULA",
                Type = DisplayType.Primary,
                IsActive = true,
                Priority = 100,
                VideoMode = "256x192 attribute colour",
                RenderingMode = DisplayRenderingMode.Frame,
                // Single fixed hardware mode (256x192, 32x24 attribute cells).
                SupportedVideoModes = new[] { "256x192 — 32x24 attribute cells, 2-of-16 colours per cell + BRIGHT + FLASH" },
                // PAL master crystal: /2 = 7 MHz ULA dot clock, /4 = 3.5 MHz CPU (48K);
                // the 128K uses a 17.7345 MHz crystal.
                CrystalHz = variant == UlaVariant.Ula128K ? 17_734_475 : 14_000_000
            };
        }

        // ── Public surface ──────────────────────────────────────────────────

        /// <summary>Current border colour (0..7).</summary>
        public int BorderColour => _borderColour;

        /// <summary>Current FLASH phase — true when FLASH cells show inverted INK/PAPER.</summary>
        public bool FlashState => _flashState;

        /// <summary>EAR / speaker bit last written to port $FE bit 4.</summary>
        public bool EarBit => _earBit;

        /// <summary>MIC bit last written to port $FE bit 3.</summary>
        public bool MicBit => _micBit;

        /// <summary>The owned 16 KB screen bank — exposed so the 128K machine can treat it as RAM bank 5.</summary>
        public byte[] ScreenRam => _ram;

        /// <summary>
        /// The screen the ULA shows now: the 6144-byte bitmap followed by the 768 attribute bytes,
        /// from the bank it rasterises (bank 5, or bank 7 while a 128K shows its shadow screen).
        /// A debug view for reading the screen back; it changes nothing.
        /// </summary>
        public System.ReadOnlySpan<byte> DisplayedScreen => new System.ReadOnlySpan<byte>(_screenSource, _screenSourceOffset, 6144 + 768);

        /// <summary>T-states in one frame for this variant (69888 on 48K, 70908 on 128K).</summary>
        public int TStatesPerFrame => _tStatesPerFrame;

        /// <summary>Set the tape EAR-in level sampled on port $FE bit 6 reads.</summary>
        public void SetEarInput(bool level) => _earInput = level;

        /// <summary>Set the border colour (0..7) directly, without the port $FE beeper side effects. Used by snapshot restore.</summary>
        public void SetBorderColour(int colour) => _borderColour = colour & 0x07;

        /// <summary>
        /// Repoint the rasterise source (128K shadow-screen select). The machine
        /// supplies the bank array and the byte offset of the screen within it.
        /// </summary>
        public void SetScreenSource(byte[] ram, int offset)
        {
            _screenSource = ram;
            _screenSourceOffset = offset;
        }

        // ── DisplayChipBase / MemoryBase ────────────────────────────────────

        /// <inheritdoc/>
        public override void Reset()
        {
            for (int i = 0; i < _ram.Length; i++) _ram[i] = 0;
            _borderColour = 0;
            _micBit = false;
            _earBit = false;
            _earInput = false;
            _frameTStateCounter = 0;
            if (_interruptActive)
            {
                _interruptActive = false;
                OnInterruptEnded?.Invoke();
            }
            _flashFrameCounter = UlaConstants.FlashPeriodFrames;
            _flashState = false;
            ResetVideoChip();
        }

        /// <summary>Read a byte from the owned screen bank.</summary>
        public override byte Read(uint address)
        {
            uint offset = address - _startAddress;
            if (offset < _ram.Length) return _ram[offset];
            return 0xFF;
        }

        /// <summary>Write a byte to the owned screen bank.</summary>
        public override void Write(uint address, byte value)
        {
            uint offset = address - _startAddress;
            if (offset < _ram.Length) _ram[offset] = value;
        }

        /// <summary>Rasterise the current frame (lazy) and return the cached framebuffer.</summary>
        public override uint[]? GetDisplayBuffer()
        {
            Rasterise();
            return _displayBuffer;
        }

        /// <summary>
        /// Advance the ULA by one T-state. Counts to one full frame, then raises
        /// the IM 1 interrupt + VSYNC, advances the FLASH phase, and flags a new
        /// frame for the host.
        /// </summary>
        public override void Tick()
        {
            _frameTStateCounter++;
            if (_interruptActive && _frameTStateCounter == UlaConstants.InterruptTStates)
            {
                _interruptActive = false;
                OnInterruptEnded?.Invoke();
            }
            if (_frameTStateCounter < _tStatesPerFrame) return;

            _frameTStateCounter -= _tStatesPerFrame;

            // FLASH attribute toggles every 16 frames.
            if (--_flashFrameCounter <= 0)
            {
                _flashFrameCounter = UlaConstants.FlashPeriodFrames;
                _flashState = !_flashState;
            }

            _interruptActive = true;
            OnInterruptRaised?.Invoke();   // -> Z80 INT (IM 1, vector $0038)
            VSync(true);                   // base DisplayChipBase event -> machine FlagVSYNC
            HasFrame(true);
            RecordFrameRendered();
        }

        // ── IIODevice (port $FE) ────────────────────────────────────────────

        /// <inheritdoc/>
        public uint StartPort => 0x0000;

        /// <inheritdoc/>
        public uint EndPort => 0xFFFF;

        /// <summary>The ULA decodes any port with A0 low (every even port).</summary>
        public bool IsMappedPort(uint port) => (port & 0x0001) == 0;

        /// <summary>
        /// Read port $FE: keyboard column data (bits 0-4) for the rows selected by
        /// the high address byte, EAR-in on bit 6, unused bits 5/7 high. The live
        /// read scans the keyboard (which advances the paste queue) — see
        /// <see cref="PeekPort"/> for the debug-safe variant.
        /// </summary>
        public byte ReadPort(uint port) => ReadPortImpl(port, peek: false);

        /// <summary>
        /// Peek port $FE WITHOUT advancing the paste queue / scan state — used by
        /// the Cli <c>chip.read</c> browser so inspecting the port doesn't disturb
        /// a paste in progress.
        /// </summary>
        public byte PeekPort(uint port) => ReadPortImpl(port, peek: true);

        // Single source of truth for the $FE read — only the keyboard-scan path
        // differs between live (advances the queue) and peek (does not).
        private byte ReadPortImpl(uint port, bool peek)
        {
            byte high = (byte)(port >> 8);
            UlaKeyboardScanHandler? scan = peek ? (OnKeyboardPeek ?? OnKeyboardScan) : OnKeyboardScan;
            byte cols = scan != null ? scan(high) : (byte)0x1F;

            byte value = (byte)(cols & 0x1F);       // bits 0-4: keyboard columns (active low)
            value |= 0x20;                          // bit 5 unused -> 1
            if (_earInput) value |= 0x40;           // bit 6 EAR-in (tape)
            value |= 0x80;                          // bit 7 -> 1 (issue 3 distinction)
            return value;
        }

        /// <summary>
        /// Write port $FE: bits 0-2 border colour, bit 3 MIC (tape out), bit 4
        /// EAR (speaker). A change on either beeper bit fires
        /// <see cref="OnBeeperBitsChanged"/>.
        /// </summary>
        public void WritePort(uint port, byte value)
        {
            _borderColour = value & 0x07;

            bool mic = (value & 0x08) != 0;
            bool ear = (value & 0x10) != 0;
            if (mic != _micBit || ear != _earBit)
            {
                _micBit = mic;
                _earBit = ear;
                OnBeeperBitsChanged?.Invoke(ear, mic);
            }
        }

        /// <inheritdoc/>
        /// <remarks>
        /// What was last written to port $FE; a read of the port gives the keyboard and the tape instead.
        /// </remarks>
        public byte PeekIndirectRegister(int channel, int registerIndex)
        {
            if (channel != 0 || registerIndex != (int)UlaWrittenRegister.PortFE) return 0;
            return (byte)(_borderColour | (_micBit ? (int)UlaPortWriteBits.Mic : 0) | (_earBit ? (int)UlaPortWriteBits.Ear : 0));
        }

        // ── Rasterisation ───────────────────────────────────────────────────

        /// <summary>
        /// Render the full frame into the cached framebuffer in place: fill the
        /// border, then draw the 256x192 inner image from the bitmap + attribute
        /// bytes, honouring BRIGHT and the FLASH phase. Zero allocation.
        /// </summary>
        private void Rasterise()
        {
            uint[] fb = _displayBuffer!;

            // Border fill (no mid-frame border timing in this version).
            uint borderArgb = UlaPalette.Argb(_borderColour, bright: false);
            for (int i = 0; i < fb.Length; i++) fb[i] = borderArgb;

            byte[] src = _screenSource;
            int baseOff = _screenSourceOffset;

            for (int y = 0; y < UlaConstants.ScreenHeight; y++)
            {
                int bitmapRow = baseOff + _rowOffset[y];
                int attrRow = baseOff + UlaConstants.AttributeOffset + ((y >> 3) * UlaConstants.CellsWide);
                int fbRow = ((_border + y) * _width) + _border;

                for (int cx = 0; cx < UlaConstants.CellsWide; cx++)
                {
                    byte bitmap = src[bitmapRow + cx];
                    byte attr = src[attrRow + cx];

                    int ink = attr & 0x07;
                    int paper = (attr >> 3) & 0x07;
                    bool bright = (attr & 0x40) != 0;
                    bool flash = (attr & 0x80) != 0;

                    // FLASH swaps INK/PAPER on the inverted phase.
                    if (flash && _flashState)
                    {
                        int tmp = ink;
                        ink = paper;
                        paper = tmp;
                    }

                    uint inkArgb = UlaPalette.Argb(ink, bright);
                    uint paperArgb = UlaPalette.Argb(paper, bright);

                    int fbCell = fbRow + (cx * 8);
                    for (int bit = 0; bit < 8; bit++)
                    {
                        bool on = (bitmap & (0x80 >> bit)) != 0;
                        fb[fbCell + bit] = on ? inkArgb : paperArgb;
                    }
                }
            }
        }
    }
}
