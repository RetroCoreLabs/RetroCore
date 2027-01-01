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

namespace RetroCore.Chips.MOS.Video.VICII
{
    /// <summary>
    /// The VIC-II: the video chip of the Commodore 64. This part holds what the outside sees of it, the registers and the
    /// lines to the other chips.
    /// </summary>
    /// <remarks>
    /// <para>The centre of the chip is the raster line, a table with one step for each clock: <see cref="VicLine"/>. The part
    /// of this class in <c>Vic2Base.Clock.cs</c> carries the steps out. Around it stand small parts with one job each:</para>
    /// <list type="bullet">
    /// <item><description><see cref="RasterCounter"/>: the line number and the raster interrupt;
    /// <see cref="VicInterrupts"/>: flags, mask, output.</description></item>
    /// <item><description><see cref="BadLineDetector"/>, <see cref="RowCounters"/>, <see cref="CharacterPointers"/>: when the
    /// video matrix is read, where, and the store for one row of it.</description></item>
    /// <item><description><see cref="BusRequest"/>: BA and AEC; <see cref="MemoryAddresses"/>: the
    /// addresses.</description></item>
    /// <item><description><see cref="GraphicsSequencer"/>, <see cref="SpriteCounters"/>, <see cref="SpriteSequencers"/>,
    /// <see cref="BorderUnit"/>: what a dot shows; <see cref="CollisionDetector"/>, <see cref="LightPen"/>;
    /// <see cref="PictureOutput"/>: colours and the finished picture.</description></item>
    /// </list>
    /// <para>In each clock of the machine the chip is called first (<see cref="Tick"/>), then the machine looks at
    /// <see cref="BaActive"/>, and then the processor makes its access, which can be one to these registers.</para>
    /// <para>The sources named in the comments are listed at <see cref="VicLine"/>.</para>
    /// </remarks>
    public abstract partial class Vic2Base : DisplayChipBase, IMemoryDevice, IInterruptSource, ISchedulableDevice
    {
        private const uint RegisterMask = VicRegisters.Count - 1;
        private const byte NobodyAnswers = 0xFF;

        // State at power-on. The chip has no reset pin and no document gives register values: [no document].
        private const byte ControlYAtStart = 0x9B;
        private const byte ControlXAtStart = 0x08;

        // The bits a register does not have read 1 ([B] 3.2).
        private static readonly byte[] s_unusedBits = MakeUnusedBits();

        private readonly VicRegisters _registers = new VicRegisters();
        private VicMemoryFetch _readFirstHalf = NoMemory;
        private VicMemoryFetch _readSecondHalf = NoMemory;

        // The same two for a look from outside, which is not a read of the chip.
        private VicMemoryFetch _lookInFirstHalf = NoMemory;
        private VicMemoryFetch _lookInSecondHalf = NoMemory;
        private VicProcessorBus _processorBus = NoProcessor;

        // The wire on BA, and the level it was last told.
        private VicBaOutput? _baOutput;
        private bool _baOutputLow;

        // The byte on the chip's data pins in the second half, when the chip does not have the bus: $FF, or the byte of the
        // processor's access to one of the chip's own registers.
        private int _pins = NobodyAnswers;
        private bool _isLaterChip;

        /// <summary>
        /// Makes a chip.
        /// </summary>
        /// <param name="startAddress">
        /// Address of the first register.
        /// </param>
        /// <param name="timing">
        /// The line, the frame and the picture.
        /// </param>
        /// <param name="name">
        /// The name shown to the user.
        /// </param>
        protected Vic2Base(uint startAddress, VicTiming timing, string name)
            : base(startAddress, VicRegisters.Count, name)
        {
            Timing = timing;
            _steps = timing.Line.StepArray;
            _raster = new RasterCounter(timing.Lines, _interrupts);
            _pen = new LightPen(_interrupts);
            _collisions = new CollisionDetector(_interrupts);
            _spriteDots = new SpriteSequencers(timing.Line);
            _picture = new PictureOutput(timing);
            _displayBuffer = _picture.Picture;
            _interrupts.OutputChanged += on => OnInterruptChanged?.Invoke(on);
            _capabilities = new DisplayCapabilities
            {
                Width = timing.VisibleW,
                Height = timing.VisibleH,
                ScaleFactor = 2,
                RefreshRate = timing.RefreshRate,
                ColorDepth = 16,
                DisplayName = name,
                Type = DisplayType.Primary,
                IsActive = true,
                Priority = 100,
                VideoMode = "Standard Text",
                RenderingMode = DisplayRenderingMode.Pixel,
            };
            Reset();
        }

        /// <inheritdoc/>
        public event InterruptLineChanged? OnInterruptChanged;

        /// <summary>
        /// The line, the frame and the picture of this chip.
        /// </summary>
        public VicTiming Timing { get; }

        /// <summary>
        /// The interrupt output: true while the chip asks for an interrupt ([B] 3.12).
        /// </summary>
        public bool FlagIrq => _interrupts.Output;

        /// <summary>
        /// True while BA is low: the processor stops at its next read ([B] 2.4.3).
        /// </summary>
        public bool BaActive => _bus.BaLow;

        /// <summary>
        /// True if the first half of the next clock is a refresh read ([B] 3.13).
        /// </summary>
        public bool RefreshIsNext => _steps[_index + 1 == _steps.Length ? 0 : _index + 1].First == FirstHalf.Refresh;

        /// <summary>
        /// False for the 6567 and 6569, true for the later 8562 and 8565, which show some register changes at other dots. It
        /// can be changed at any time.
        /// </summary>
        public bool IsLaterChip
        {
            get => _isLaterChip;
            set
            {
                _isLaterChip = value;
                _addresses.IsLaterChip = value;
                _graphics.IsLaterChip = value;
                _spriteDots.IsLaterChip = value;
                _picture.IsLaterChip = value;
            }
        }

        /// <summary>
        /// True while a C128 runs at 2 MHz: the processor has both halves of the clock, and the chip gets the processor's
        /// bytes ([T] 2mhztest). BA stays high then [no document].
        /// </summary>
        public bool CpuHasWholeBus { get; set; }

        /// <summary>
        /// The test bit of the C128 chips: while it is set the line number goes up in every clock ([T] c128/interlace,
        /// d030tester).
        /// </summary>
        public bool TestBit { get; set; }

        /// <summary>
        /// The step of the line that was done last.
        /// </summary>
        public VicStep CurrentStep => _steps[_index];

        /// <summary>
        /// The inside of the chip now, for the debugger. Reading it changes nothing.
        /// </summary>
        public VicState State => new VicState
        {
            Step = _steps[_index],
            RasterLine = _raster.Line,
            InterruptLine = _raster.InterruptLine,
            BadLine = _badLine.Condition,
            DisplayState = _rows.Display,
            Vc = _rows.Vc,
            VcBase = _rows.VcBase,
            Rc = _rows.Rc,
            Vmli = _rows.Vmli,
            GraphicsShiftRegister = _graphics.ShiftRegister,
            BaLow = _bus.BaLow,
            AecLow = _aecLow,
            MainBorder = _border.Main,
            VerticalBorder = _border.Vertical,
            SpriteDma = _sprites.Dma,
            SpriteDisplay = _spriteDots.Display,
            SpritesRunning = _spriteDots.Running,
            SpriteAdvanceLine = _sprites.AdvanceLine,
        };

        /// <summary>
        /// Gives the chip the machine's function for reading its 16 K.
        /// </summary>
        /// <remarks>
        /// A machine can tell its bus of each read of the chip. For such a machine there are two more functions, which give the
        /// same bytes without being a read: the chip uses them where somebody only looks at it.
        /// </remarks>
        /// <param name="fetcher">
        /// The function for reads in the first half of a clock.
        /// </param>
        /// <param name="secondHalf">
        /// The function for reads in the second half; without it the first one is used for both.
        /// </param>
        /// <param name="look">
        /// Gives what <paramref name="fetcher"/> gives, without a read; without it <paramref name="fetcher"/> is used.
        /// </param>
        /// <param name="lookInSecondHalf">
        /// Gives what <paramref name="secondHalf"/> gives, without a read; without it the function for reads in the second half is
        /// used.
        /// </param>
        public void SetMemoryFetcher(VicMemoryFetch fetcher, VicMemoryFetch? secondHalf = null, VicMemoryFetch? look = null,
            VicMemoryFetch? lookInSecondHalf = null)
        {
            _readFirstHalf = fetcher;
            _readSecondHalf = secondHalf ?? fetcher;
            _lookInFirstHalf = look ?? fetcher;
            _lookInSecondHalf = lookInSecondHalf ?? _readSecondHalf;
        }

        /// <summary>
        /// Gives the chip two more functions of the machine.
        /// </summary>
        /// <param name="characterRom">
        /// Tells whether an address is in the character ROM.
        /// </param>
        /// <param name="cpuData">
        /// Gives the byte on the data bus of the processor.
        /// </param>
        public void SetBusCallbacks(VicAddressCheck characterRom, VicProcessorBus cpuData)
        {
            _addresses.SetCharacterRom(characterRom);
            _processorBus = cpuData;
        }

        /// <summary>
        /// Connects the BA output, which a board wires to the RDY pin of its processor ([B] 2.4.3).
        /// </summary>
        /// <param name="output">
        /// Called with the level now, and after that in the clock in which the level changes.
        /// </param>
        public void SetBaOutput(VicBaOutput output)
        {
            _baOutput = output;
            _baOutputLow = _bus.BaLow;
            output(_baOutputLow);
        }

        /// <summary>
        /// Sets the level of the light pen input ([B] 3.11).
        /// </summary>
        /// <param name="low">
        /// True for low. The change from high to low keeps the place of the beam.
        /// </param>
        public void SetLightPen(bool low)
        {
            _pen.SetLevel(low, BeamXAtEndOfClock(), BeamLineAtEndOfClock(), !IsPenShutOff());
        }

        /// <summary>
        /// Gives the byte the chip read in the first half of this clock. A processor that reads where nothing answers finds it
        /// on the bus ([B] 4).
        /// </summary>
        /// <remarks>
        /// Asking is not a read of the chip.
        /// </remarks>
        /// <returns>
        /// The byte.
        /// </returns>
        public byte FirstHalfByte()
        {
            if (!_firstHalfWasRead)
            {
                _firstHalfByte = (byte)_lookInFirstHalf((ushort)_firstHalfAddress);
                _firstHalfWasRead = true;
            }
            return _firstHalfByte;
        }

        /// <summary>
        /// Puts the chip into its state at power-on: clock 2 of line 0 is just done.
        /// </summary>
        public override void Reset()
        {
            ResetVideoChip();
            ResetParts();
            _registers.Reset();
            for (int register = 0; register < VicRegisters.Count; register++)
            {
                Store((VReg)register, 0);
            }
            Store(VReg.SCROLY_ctrl_1, ControlYAtStart);
            Store(VReg.SCROLX_ctrl_2, ControlXAtStart);
            ResetParts();
            _raster.Reset(((ControlYAtStart & 0x80) << 1));
            _interrupts.Reset();
        }

        /// <summary>
        /// Reads a register as the processor does. Reading $D01E or $D01F clears it ([B] 3.8.2).
        /// </summary>
        /// <param name="address">
        /// The address; the low 6 bits count.
        /// </param>
        /// <returns>
        /// The value.
        /// </returns>
        public override byte Read(uint address)
        {
            VReg register = (VReg)(address & RegisterMask);
            byte value = register switch
            {
                VReg.SPSPCL_mcm => (byte)_collisions.TakeWithSprites(),
                VReg.SPFGCL_mcd => (byte)_collisions.TakeWithForeground(),
                _ => PeekByte(address),
            };
            _pins = value;
            return value;
        }

        /// <summary>
        /// Reads a register without changing anything, for the debugger.
        /// </summary>
        /// <param name="address">
        /// The address; the low 6 bits count.
        /// </param>
        /// <returns>
        /// The value.
        /// </returns>
        public byte PeekByte(uint address)
        {
            VReg register = (VReg)(address & RegisterMask);
            int value = register switch
            {
                VReg.SCROLY_ctrl_1 => (_registers[register] & 0x7F) | ((_raster.Line >> 1) & 0x80),
                VReg.RASTER => _raster.Line & 0xFF,
                VReg.LPENX => _pen.X,
                VReg.LPENY => _pen.Y,
                VReg.VICIRQ_int_latch => _interrupts.Flags,
                VReg.IRQMSK_int_mask => _interrupts.Mask,
                VReg.SPSPCL_mcm => _collisions.WithSprites,
                VReg.SPFGCL_mcd => _collisions.WithForeground,
                _ => _registers[register],
            };
            return (byte)(value | s_unusedBits[(int)register]);
        }

        /// <summary>
        /// Writes a register as the processor does, in the second half of the clock just done.
        /// </summary>
        /// <param name="address">
        /// The address; the low 6 bits count.
        /// </param>
        /// <param name="value">
        /// The value.
        /// </param>
        public override void Write(uint address, byte value)
        {
            _pins = value;
            Store((VReg)(address & RegisterMask), value);
        }

        // Keeps a value and tells the parts it is for. When a part shows the change is its own business.
        private void Store(VReg register, byte value)
        {
            int number = (int)register;
            if (number >= (int)VReg.EXTCOL_ec)
            {
                if (number <= (int)VReg.SP7COL)
                {
                    _registers[register] = (byte)(value & 0x0F);
                    _picture.SetColour(number, value & 0x0F);
                }
                return;
            }
            if (register == VReg.VICIRQ_int_latch)
            {
                _interrupts.Acknowledge(value);
                return;
            }
            if (register == VReg.IRQMSK_int_mask)
            {
                _interrupts.SetMask(value);
                return;
            }
            _registers[register] = value;
            if (number < (int)VReg.MSIGX_mx8)
            {
                if ((number & 1) == 0)
                {
                    StoreSpriteX(number >> 1);
                }
                else
                {
                    _sprites.SetY(number >> 1, value);
                }
                return;
            }
            switch (register)
            {
                case VReg.MSIGX_mx8:
                    for (int sprite = 0; sprite < SpriteCounters.Count; sprite++)
                    {
                        StoreSpriteX(sprite);
                    }
                    break;
                case VReg.SCROLY_ctrl_1:
                    bool displayEnabled = (value & (int)Ctrl1Bits.DEN) != 0;
                    _raster.SetHigh((value & (int)Ctrl1Bits.RST8) != 0);
                    _badLine.SetControl(value & (int)Ctrl1Bits.YSCROLL, displayEnabled);
                    _border.SetRows((value & (int)Ctrl1Bits.RSEL) != 0, displayEnabled);
                    StoreMode();
                    break;
                case VReg.RASTER:
                    _raster.SetLow(value);
                    break;
                case VReg.SPENA_me:
                    _sprites.SetEnabled(value);
                    break;
                case VReg.SCROLX_ctrl_2:
                    _graphics.SetScroll(value & (int)Ctrl2Bits.XSCROLL);
                    _border.SetColumns((value & (int)Ctrl2Bits.CSEL) != 0);
                    StoreMode();
                    break;
                case VReg.XPAND_mye:
                    _sprites.SetExpandY(value, (_steps[_index].Actions & StepActions.ExpansionWriteDisturbs) != 0);
                    break;
                case VReg.VMCSB_mem_ptrs:
                    _addresses.SetPointers(value);
                    break;
                case VReg.SPBGPR_mdp:
                    _spriteDots.SetBehind(value);
                    break;
                case VReg.SPMC_mmc:
                    _spriteDots.SetMulticolour(value);
                    break;
                case VReg.XXPAND_mxe:
                    _spriteDots.SetExpandX(value);
                    break;
                default:
                    break;
            }
        }

        private void StoreSpriteX(int sprite)
        {
            int high = (_registers[VReg.MSIGX_mx8] >> sprite) & 1;
            _spriteDots.SetX(sprite, _registers[(VReg)(2 * sprite)] | (high << 8));
        }

        private void StoreMode()
        {
            GraphicsMode mode = Mode;
            _addresses.SetMode(mode);
            _graphics.SetMode(mode);
        }

        private GraphicsMode Mode
        {
            get
            {
                GraphicsMode mode = GraphicsMode.Text;
                int controlY = _registers[VReg.SCROLY_ctrl_1];
                mode |= (controlY & (int)Ctrl1Bits.ECM) != 0 ? GraphicsMode.Ecm : 0;
                mode |= (controlY & (int)Ctrl1Bits.BMM) != 0 ? GraphicsMode.Bmm : 0;
                mode |= (_registers[VReg.SCROLX_ctrl_2] & (int)Ctrl2Bits.MCM) != 0 ? GraphicsMode.Mcm : 0;
                return mode;
            }
        }

        private static byte[] MakeUnusedBits()
        {
            byte[] bits = new byte[VicRegisters.Count];
            bits[(int)VReg.SCROLX_ctrl_2] = 0xC0;
            bits[(int)VReg.VMCSB_mem_ptrs] = 0x01;
            bits[(int)VReg.VICIRQ_int_latch] = 0x70;
            bits[(int)VReg.IRQMSK_int_mask] = 0xF0;
            Array.Fill(bits, (byte)0xF0, (int)VReg.EXTCOL_ec, VReg.SP7COL - VReg.EXTCOL_ec + 1);
            Array.Fill(bits, (byte)0xFF, (int)VReg.XSCAN, VReg.Unused3F - VReg.XSCAN + 1);
            return bits;
        }

        private static ushort NoMemory(ushort address) => 0;

        private static byte NoProcessor() => NobodyAnswers;
    }
}
