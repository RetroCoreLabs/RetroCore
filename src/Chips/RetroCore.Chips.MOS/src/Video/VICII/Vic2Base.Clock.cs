//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Runtime.CompilerServices;

namespace RetroCore.Chips.MOS.Video.VICII
{
    // One clock of the chip: carries out the step the table in Vic2Line gives for it.
    //
    //   first half    counters, bad line condition, one read; the chip always has the bus
    //   BA            low if a bad line or a sprite wants the second half
    //   second half   one read, if the chip has the bus
    //   processor     its access, between two calls of Tick
    //   end of clock  what depends on that access: bytes read without the bus, the eight dots, the border comparisons
    //
    // So Tick ends the clock before and then does both halves of the next.
    public abstract partial class Vic2Base
    {
        private readonly Vic2Step[] _steps;
        private readonly Vic2Interrupts _interrupts = new Vic2Interrupts();
        private readonly Vic2RasterCounter _raster;
        private readonly Vic2BadLineDetector _badLine = new Vic2BadLineDetector();
        private readonly Vic2RowCounters _rows = new Vic2RowCounters();
        private readonly Vic2CharacterPointers _pointers = new Vic2CharacterPointers();
        private readonly Vic2BusRequest _bus = new Vic2BusRequest();
        private readonly Vic2MemoryAddresses _addresses = new Vic2MemoryAddresses();
        private readonly Vic2GraphicsSequencer _graphics = new Vic2GraphicsSequencer();
        private readonly Vic2SpriteCounters _sprites = new Vic2SpriteCounters();
        private readonly Vic2SpriteSequencers _spriteDots;
        private readonly Vic2CollisionDetector _collisions;
        private readonly Vic2BorderUnit _border = new Vic2BorderUnit();
        private readonly Vic2LightPen _pen;
        private readonly Vic2PictureOutput _picture;

        // The step done last.
        private int _index = IndexAtStart;

        // The address of the first half. A byte nobody in the chip needs is only read when somebody asks for it.
        private int _firstHalfAddress;
        private byte _firstHalfByte;
        private bool _firstHalfWasRead;

        private bool _aecLow;

        // The character pointers of this line are being read: that goes on to the last one ([B] 3.7.2 rule 3).
        private bool _readingPointers;

        // The chip wanted to read in the second half and did not have the bus.
        private bool _readWithoutBus;

        // What the colour pins D11-D8 saw then. The processor's bus must be asked in the clock itself, before the access.
        private int _colourPins;

        // Steps done when the chip starts: clocks 1 and 2 of line 0.
        private const int IndexAtStart = 1;

        // X of the beam where a pen held low is taken again at the start of a frame, counted from the first dot of the second
        // half: $D1 in $D013 on the 63-clock chips, $D5 on the 65-clock chips ([T] lightpen); the 64-clock chip is not known.
        private const int PenAtFrameStart = 2;
        private const int DotsInHalf = 4;

        private const Vic2StepActions BorderComparisons =
            Vic2StepActions.LeftBorder38 | Vic2StepActions.LeftBorder40 | Vic2StepActions.RightBorder38 | Vic2StepActions.RightBorder40;

        private bool IsLastClockOfLine => _index == _steps.Length - 1;

        private bool IsLastLine => _raster.Line == Timing.Lines - 1;

        /// <summary>
        /// Does one clock.
        /// </summary>
        public override void Tick()
        {
            EndClock(in _steps[_index]);
            int next = _index + 1;
            if (next == _steps.Length)
            {
                next = 0;
            }
            _index = next;
            ref readonly Vic2Step step = ref _steps[next];
            FirstHalfOf(in step);
            SetBa(in step);
            SecondHalfOf(in step);
        }

        private void FirstHalfOf(in Vic2Step step)
        {
            if (step.Actions != Vic2StepActions.None || TestBit)
            {
                Count(step.Actions);
            }
            _raster.Compare();
            bool wasIdle = !_rows.Display;
            if (_badLine.Condition)
            {
                _rows.EnterDisplay();
            }
            if ((step.Actions & (Vic2StepActions.LoadVideoCounter | Vic2StepActions.EndTextLine)) != 0)
            {
                CountRows(step.Actions);
            }
            _border.CompareLine();
            _picture.WatchSync(_raster.Line);

            switch (step.First)
            {
                case Vic2FirstHalf.Graphics:
                    ReadGraphics(wasIdle);
                    break;
                case Vic2FirstHalf.Refresh:
                    PutOut(_addresses.NextRefresh());
                    break;
                case Vic2FirstHalf.SpritePointer:
                    _sprites.SetPointer(step.Sprite, ReadNow(_addresses.SpritePointer(step.Sprite)));
                    break;
                case Vic2FirstHalf.SpriteByte2:
                    bool dma = (_sprites.Dma & (1 << step.Sprite)) != 0;
                    _spriteDots.SetData(step.Sprite, 1, ReadNow(dma ? _sprites.NextAddress(step.Sprite) : Vic2MemoryAddresses.Idle));
                    break;
                default:
                    PutOut(Vic2MemoryAddresses.Idle);
                    break;
            }
            _addresses.EndClock();
        }

        // The counters and flip-flops of the first half, but those that need the bad line condition of this clock.
        private void Count(Vic2StepActions actions)
        {
            if ((actions & Vic2StepActions.NextLine) != 0)
            {
                _border.StartLine();
                _picture.NextLine();
                HSync();
            }
            if (TestBit || (actions & Vic2StepActions.NextLine) != 0)
            {
                CountLine();
            }
            else if ((actions & Vic2StepActions.StartFrame) != 0 && _raster.FrameEnds)
            {
                StartFrame();
            }
            if ((actions & Vic2StepActions.StartFrame) != 0 && _picture.Line == 0)
            {
                FinishPicture();
            }
            if ((actions & Vic2StepActions.AdvanceSprites) != 0)
            {
                _sprites.Advance();
            }
            if ((actions & Vic2StepActions.CheckSpriteDma) != 0)
            {
                _sprites.CheckDma(_raster.Line);
            }
            if ((actions & Vic2StepActions.CheckSpriteDisplay) != 0)
            {
                _spriteDots.CheckDisplay(_sprites.LoadMc(_raster.Line), _sprites.Dma);
            }
        }

        private void CountRows(Vic2StepActions actions)
        {
            if ((actions & Vic2StepActions.LoadVideoCounter) != 0)
            {
                _rows.Load(_badLine.Condition);
            }
            if ((actions & Vic2StepActions.EndTextLine) != 0)
            {
                _rows.EndLine(_badLine.Condition);
            }
        }

        // One line on. Between the last line and line 0 there is always one clock ([B] 3.12), with the test bit too
        // ([T] d030tester).
        private void CountLine()
        {
            if (_raster.FrameEnds)
            {
                StartFrame();
                return;
            }
            _raster.Next();
            TellLine();
        }

        private void StartFrame()
        {
            _raster.StartFrame();
            _rows.StartFrame();
            _addresses.StartFrame();
            _pen.StartFrame(_steps[_index].SecondX + PenAtFrameStart);
            TellLine();
        }

        private void TellLine()
        {
            _badLine.SetLine(_raster.Line);
            _border.SetLine(_raster.Line);
        }

        private void FinishPicture()
        {
            RecordFrameRendered();
            HasFrame();
            VSync();
        }

        // g-access ([B] 3.7.1 to 3.7.3). In the clock in which an idle line becomes a bad line the read is under way already: it
        // is still shown as idle state and does not count ([T] vsp-tester).
        private void ReadGraphics(bool wasIdle)
        {
            if (!_rows.Display)
            {
                _graphics.Read(ReadNow(_addresses.IdleGraphics()), 0);
                return;
            }
            if (wasIdle)
            {
                _graphics.Read(ReadNow(_addresses.GraphicsAtLateBadLine()), 0);
                return;
            }
            int pointer = _pointers.Read(_rows.Vmli);
            _graphics.Read(ReadNow(_addresses.Graphics(pointer, _rows.Vc, _rows.Rc)), pointer);
            _rows.NextColumn();
        }

        // BA is low for a bad line, for the pointer reads once they have begun, and for the sprites with their DMA on
        // ([B] 2.4.3, 3.7.2 rule 3, 3.8.1).
        private void SetBa(in Vic2Step step)
        {
            _readingPointers &= step.BaForBadLine;
            bool wanted = (step.BaForBadLine && (_badLine.Condition || _readingPointers)) || (_sprites.Dma & step.BaForSprites) != 0;
            _bus.Set(wanted && !CpuHasWholeBus);
            DriveBaOutput();
        }

        // Tells the wire on BA when its level has changed.
        private void DriveBaOutput()
        {
            if (_bus.BaLow == _baOutputLow)
            {
                return;
            }
            _baOutputLow = _bus.BaLow;
            _baOutput?.Invoke(_baOutputLow);
        }

        private void SecondHalfOf(in Vic2Step step)
        {
            _aecLow = false;
            switch (step.Second)
            {
                case Vic2SecondHalf.CharacterPointer:
                    _readingPointers |= _badLine.Condition;
                    if (_readingPointers)
                    {
                        ReadCharacterPointer();
                    }
                    break;
                case Vic2SecondHalf.SpriteByte1:
                    ReadSpriteByte(step.Sprite, 0);
                    break;
                case Vic2SecondHalf.SpriteByte3:
                    ReadSpriteByte(step.Sprite, 2);
                    break;
                default:
                    break;
            }
            if ((step.Actions & Vic2StepActions.TurnExpansion) != 0)
            {
                _sprites.TurnExpansion();
            }
        }

        // c-access ([B] 3.7.2 rule 3).
        private void ReadCharacterPointer()
        {
            if (!_bus.Granted)
            {
                _readWithoutBus = true;
                _colourPins = (_processorBus() & 0x0F) << 8;
                return;
            }
            _aecLow = true;
            _pointers.Write(_rows.Vmli, _readSecondHalf((ushort)_addresses.CharacterPointer(_rows.Vc)));
        }

        // s-access ([B] 3.8.1 rule 5). MC counts only with the DMA on, but it does so without the bus too [no document].
        private void ReadSpriteByte(int sprite, int number)
        {
            if ((_sprites.Dma & (1 << sprite)) == 0)
            {
                _readWithoutBus = true;
                return;
            }
            int address = _sprites.NextAddress(sprite);
            if (!_bus.Granted)
            {
                _readWithoutBus = true;
                return;
            }
            _aecLow = true;
            _spriteDots.SetData(sprite, number, _readSecondHalf((ushort)address));
        }

        private void EndClock(in Vic2Step step)
        {
            if (_readWithoutBus)
            {
                TakeFromPins(in step);
            }
            _pins = NobodyAnswers;
            ShowCell(in step);
        }

        // What the chip gets when it reads without the bus. Its data pins D7-D0 are cut off from the memory and give $FF, or the
        // byte of an access to one of its own registers ([B] 3.14.3, [T] spritetrash, sb_sprite_fetch, 2mhztest). The colour
        // pins D11-D8 see the low four bits of the processor's bus ([B] 3.14.6). For a character pointer at 1 MHz [B] 3.14.3 names
        // only $FF; that a register byte would be taken there as well is [no document].
        private void TakeFromPins(in Vic2Step step)
        {
            _readWithoutBus = false;
            switch (step.Second)
            {
                case Vic2SecondHalf.CharacterPointer:
                    _pointers.Write(_rows.Vmli, _pins | _colourPins);
                    break;
                case Vic2SecondHalf.SpriteByte1:
                    _spriteDots.SetData(step.Sprite, 0, _pins);
                    break;
                default:
                    _spriteDots.SetData(step.Sprite, 2, _pins);
                    break;
            }
        }

        // The eight dots of this clock: graphics, over them the sprites, over all the border ([B] 3.8.2, 3.9).
        private void ShowCell(in Vic2Step step)
        {
            ulong dots = _graphics.NextCell(_border.Vertical);
            int pointerSprite = step.First == Vic2FirstHalf.SpritePointer ? step.Sprite : -1;
            int dataSprite = step.First == Vic2FirstHalf.SpriteByte2 ? step.Sprite : -1;
            if (_spriteDots.NextCell(_index, pointerSprite, dataSprite))
            {
                _collisions.NoteCell(_spriteDots.Cells, _spriteDots.Shown, _graphics.ForegroundDots);
                dots = _spriteDots.Over(dots, _graphics.ForegroundDots);
            }
            else
            {
                _collisions.SkipCell();
            }
            ulong covered = _border.Main ? Vic2Dots.All : 0;
            if ((step.Actions & BorderComparisons) != 0)
            {
                covered = CompareBorder(step.Actions, covered);
            }
            dots = (dots & ~covered) | (Vic2Dots.Fill((uint)Vic2Register.EXTCOL_ec) & covered);
            _picture.ShowCell(_index, dots);
        }

        // X 31 and 335 are the last dot of a cell, X 24 and 344 the first of the next one ([B] 3.9).
        private ulong CompareBorder(Vic2StepActions actions, ulong covered)
        {
            if ((actions & Vic2StepActions.LeftBorder38) != 0)
            {
                _border.CompareLeft(columns40: false);
            }
            if ((actions & Vic2StepActions.RightBorder38) != 0)
            {
                _border.CompareRight(columns40: false);
            }
            covered = _border.Main ? covered | Vic2Dots.Last : covered & ~Vic2Dots.Last;
            if ((actions & Vic2StepActions.LeftBorder40) != 0)
            {
                _border.CompareLeft(columns40: true);
            }
            if ((actions & Vic2StepActions.RightBorder40) != 0)
            {
                _border.CompareRight(columns40: true);
            }
            return covered;
        }

        // Reads in the first half and keeps the byte for the processor's bus.
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private int ReadNow(int address)
        {
            _firstHalfAddress = address;
            _firstHalfByte = (byte)_readFirstHalf((ushort)address);
            _firstHalfWasRead = true;
            return _firstHalfByte;
        }

        // Puts out an address whose byte the chip does not need.
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private void PutOut(int address)
        {
            _firstHalfAddress = address;
            _firstHalfWasRead = false;
        }

        // The place a light pen edge in this clock keeps ([B] 3.11). The later chips give one step of two dots less: read from a
        // real 6569 and a real 8565 with the program "lightpen" ([T]).
        private int BeamXAtEndOfClock()
        {
            int x = _steps[_index].SecondX + DotsInHalf;
            return _isLaterChip ? x - 2 : x;
        }

        // X at the end of the last clock belongs to the next line, and so does Y; line 0 has its number one clock later.
        private int BeamLineAtEndOfClock()
        {
            return IsLastClockOfLine && !IsLastLine ? _raster.Line + 1 : _raster.Line;
        }

        // In the last line the input is not looked at. That is [no document].
        private bool IsPenShutOff()
        {
            return IsLastLine && !_raster.FrameEnds && !IsLastClockOfLine;
        }

        private void ResetParts()
        {
            _index = IndexAtStart;
            _badLine.Reset();
            _rows.Reset();
            _pointers.Reset();
            _bus.Reset();
            DriveBaOutput();
            _addresses.Reset();
            _graphics.Reset();
            _sprites.Reset();
            _spriteDots.Reset();
            _collisions.Reset();
            _border.Reset();
            _pen.Reset();
            _picture.Reset();
            _aecLow = false;
            _readingPointers = false;
            _readWithoutBus = false;
            _pins = NobodyAnswers;
            PutOut(Vic2MemoryAddresses.Idle);
        }
    }
}
