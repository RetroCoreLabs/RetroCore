//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Abstractions.Scheduling;

namespace RetroCore.Chips.Atari.Shifter
{
    /// <summary>
    /// The display enable line changed: high while the chips fetch and show a line of the picture.
    /// It is also the count input of the MFP's Timer B.
    /// </summary>
    /// <param name="active">True at the start of a line's data, false at its end.</param>
    public delegate void AtariSTDisplayEnable(bool active);

    /// <summary>
    /// The beam: line and dot counting, the video address counter, and the drawing of each line at the
    /// moment it is shown.
    /// </summary>
    /// <remarks>
    /// <para>Everything is counted in clocks of the 68000 (8 MHz): a line is 512 of them at 50 Hz, 508 at
    /// 60 Hz and 224 in high resolution, and one word of the picture is fetched every 4.</para>
    /// <para>The rules are those of Alien (ST Connexion), "Overscan Techniques", ST Magazine 51 and 52,
    /// 1991, in English in Alive 9 and 11 (alive.atari.org/alive9/ovrscn1.php and
    /// alive11/oscan2a.php). The chip looks at its position and starts or stops the line only when the
    /// position fits the frequency chosen at that moment. So a program that changes the frequency just
    /// then misses a start or a stop, and the picture goes on into the border. The article counts in
    /// steps of 4 clocks from an unknown start; its positions 13/14 and 93/94 are 52/56 and 372/376
    /// here, and its 0 and 40 are 4 and 164, which gives the 186 bytes it prints for a line that starts
    /// at the high-resolution place and stops at the 50 Hz one.</para>
    /// <para><b>Assumed:</b> the interrupts come at clock 0 of a line; a high-resolution picture has 501
    /// lines and starts at line 34 (the article says "approximately 500"); the first pixel of a word is
    /// shown 16 clocks after its fetch began, 4 in high resolution.</para>
    /// <para><b>Fitted to a program:</b> the first word is fetched 4 clocks after display enable goes
    /// high. No document gives this delay. The main menu of The Cuddly Demos (1989) finds its place in
    /// the line with the address counter and then opens both borders of four lines; with this delay each
    /// of its changes falls between the right two positions and the lines have the 230 bytes it needs,
    /// without it the line stops at the right border.</para>
    /// <para>The words are read from memory when the chip is clocked, at the latest at the end of the
    /// line's data, so a program that overwrites a line right behind the beam shows it up to one line
    /// early.</para>
    /// </remarks>
    public partial class AtariSTShifter : IWakeableDevice
    {
        private const byte SyncFrequency50 = 0x02;   // $FF820A bit 1: 1 = 50 Hz, 0 = 60 Hz
        private const byte HighResolution = 2;

        private const int ClocksPerWord = 4;
        private const int LowGroupClocks = 4 * ClocksPerWord;
        private const int FetchDelay = 4;            // from display enable to the first fetch
        private const int PictureLines = 200;
        private const int MostLines = 501;

        // The clocks of a line at which the chip compares its position (see Compare).
        private const int StartHigh = 4;
        private const int Start60 = 52;
        private const int Start50 = 56;
        private const int StopHigh = 164;
        private const int EndHigh = 224;
        private const int Stop60 = 372;
        private const int Stop50 = 376;
        private const int Sync60 = 460;
        private const int Sync50 = 464;
        private const int End60 = 508;
        private const int End50 = 512;
        private static readonly int[] Positions = { StartHigh, Start60, Start50, StopHigh, EndHigh, Stop60, Stop50, Sync60, Sync50, End60, End50 };

        private DeviceWake? _wake;
        private byte _syncMode;            // $FF820A
        private int _lineClock;
        private int _line;
        private bool _lineInPicture;       // this line is one of the picture's
        private bool _displayEnable;       // and its data is being fetched now
        private uint _addressCounter;      // $FF8205/07/09

        // The words fetched for this line, and how far the line is drawn.
        private readonly ushort[] _lineWords = new ushort[End50 / ClocksPerWord];
        private int _lineWordCount;
        private int _startClock;           // where display enable of this line began and ended
        private int _stopClock;
        private int _drawnClock;
        private int _row;                  // row of the picture, or -1 above and below it

        // Where the shown part starts: the place of a normal picture in the mode the picture began
        // with. A program that opens a border changes the mode for a moment on many lines, and the
        // picture must not jump with it.
        private bool _highPicture;
        private int _topLine;
        private int _leftClock;

        private readonly uint[] _colours = new uint[16];

        // The picture being drawn; Framebuffer holds the last one that was finished.
        private uint[] _drawing = new uint[320 * PictureLines];
        private byte _drawingResolution;

        /// <summary>
        /// Raised when the display enable line changes.
        /// </summary>
        public event AtariSTDisplayEnable? DisplayEnableChanged;

        private bool IsHigh => _resolution == HighResolution;

        private int PictureHeight => IsHigh ? 2 * PictureLines : PictureLines;

        private bool Is50Hz => (_syncMode & SyncFrequency50) != 0;

        private int LineEnd => IsHigh ? EndHigh : Is50Hz ? End50 : End60;

        private int DisplayStart => IsHigh ? StartHigh : Is50Hz ? Start50 : Start60;

        private int DisplayStop => IsHigh ? StopHigh : Is50Hz ? Stop50 : Stop60;

        // A line whose stop was missed ends here at the latest.
        private int HorizontalSync => Is50Hz ? Sync50 : Sync60;

        private int FirstLine => IsHigh || !Is50Hz ? 34 : 63;

        private int LinesAFrame => IsHigh ? MostLines : Is50Hz ? 313 : 263;

        /// <inheritdoc/>
        public void AttachWake(DeviceWake wake, double clockHz) => _wake = wake;

        /// <summary>
        /// Moves the beam by the clocks of the 68000 that passed.
        /// </summary>
        /// <param name="tick">The scheduler's time, with the number of clocks.</param>
        public override void Clock(in SchedulerTick tick) => Advance(tick.Clocks);

        /// <summary>
        /// Moves the beam by one clock of the 68000.
        /// </summary>
        public override void Tick() => Advance(1);

        /// <inheritdoc/>
        public long ClocksUntilWork()
        {
            // The next thing the machine can see: a change of display enable, or the end of the line.
            int next = After(LineEnd, End50);
            if (_lineInPicture)
            {
                int change = _displayEnable ? After(DisplayStop, After(HorizontalSync, Sync50)) : After(DisplayStart, next);
                next = Math.Min(next, change);
            }
            return next - _lineClock - 1;
        }

        // The given clock of the line, or the other one when it has passed.
        private int After(int clock, int otherwise) => clock > _lineClock ? clock : otherwise;

        private void Advance(long clocks)
        {
            while (clocks > 0)
            {
                int next = NextPosition();
                int step = (int)Math.Min(clocks, next - _lineClock);
                clocks -= step;
                _lineClock += step;
                Fetch();
                if (_lineClock == next) Compare();
            }
        }

        private int NextPosition()
        {
            int i = 0;
            while (Positions[i] <= _lineClock) i++;
            return Positions[i];
        }

        // What the chip does at the position it has come to, if that position is the one for the
        // frequency chosen now.
        private void Compare()
        {
            if (_lineClock == LineEnd || _lineClock == End50)
            {
                EndLine();
            }
            else if (_lineInPicture && !_displayEnable && _lineClock == DisplayStart)
            {
                _startClock = _lineClock;
                _stopClock = End50;
                SetDisplayEnable(true);
            }
            else if (_displayEnable && (_lineClock == DisplayStop || _lineClock == HorizontalSync || _lineClock == Sync50))
            {
                _stopClock = _lineClock;
                SetDisplayEnable(false);
            }
        }

        private void SetDisplayEnable(bool active)
        {
            _displayEnable = active;
            DisplayEnableChanged?.Invoke(active);
        }

        // The words whose 4 clocks have passed. The last one comes after the end of display enable.
        private void Fetch()
        {
            int words = (Math.Min(_lineClock - FetchDelay, _stopClock) - _startClock) / ClocksPerWord;
            while (_lineWordCount < words)
            {
                _lineWords[_lineWordCount++] = _ramRead(_addressCounter);
                _addressCounter = (_addressCounter + 2) & 0xFFFFFF;
            }
        }

        private void EndLine()
        {
            DrawTo(End50);
            if (_displayEnable) SetDisplayEnable(false);

            _lineClock = 0;
            _line++;
            if (_line == LinesAFrame || _line >= MostLines) StartPicture();
            CompareLine();
            StartDrawing();
            HSync(true);
            HSync(false);
        }

        // The start and the stop of the picture are looked at in the first clocks of a line.
        private void CompareLine()
        {
            if (_line == FirstLine) _lineInPicture = true;
            else if (_line == FirstLine + PictureHeight) _lineInPicture = false;
        }

        private void StartPicture()
        {
            PublishPicture();
            _line = 0;
            _lineInPicture = false;
            _addressCounter = _videoBaseAddress;
            PlaceShownPart();
            VSync(true);
            VSync(false);
        }

        private void PlaceShownPart()
        {
            _highPicture = IsHigh;
            _topLine = FirstLine;
            _leftClock = DisplayStart;
        }

        private void PublishPicture()
        {
            uint[] finished = _drawing;
            _drawing = Framebuffer != null && Framebuffer.Length == finished.Length ? Framebuffer : new uint[finished.Length];
            Framebuffer = finished;
            PublishLayout(_drawingResolution);
            RecordFrameRendered();
            HasFrame(true);
        }

        private void StartDrawing()
        {
            _startClock = End50;
            _stopClock = End50;
            _lineWordCount = 0;
            _drawnClock = 0;
            _row = _line - _topLine;
            if (_row < 0 || _row >= (_highPicture ? 2 * PictureLines : PictureLines)) _row = -1;
            else if (_row == 0 || (_drawingResolution == 0 && ShownResolution == 1)) SetDrawingResolution();
        }

        // High resolution for a moment within a colour picture opens a border; it is not shown.
        private byte ShownResolution => _highPicture ? HighResolution : _resolution == 1 ? (byte)1 : (byte)0;

        // The size of a picture follows its first line. A picture that goes on in medium resolution
        // below low resolution becomes 640 dots wide, with the lines drawn so far doubled.
        private void SetDrawingResolution()
        {
            byte resolution = ShownResolution;
            uint[] old = _drawing;
            int size = WidthOf(resolution) * HeightOf(resolution);
            if (old.Length != size) _drawing = new uint[size];
            if (_row > 0 && _drawingResolution == 0 && resolution == 1)
            {
                for (int i = 0; i < _row * 320; i++)
                {
                    _drawing[2 * i] = old[i];
                    _drawing[(2 * i) + 1] = old[i];
                }
            }
            _drawingResolution = resolution;
        }

        // Draws the line up to a clock, with the colours and the resolution of now. Called before
        // either changes, and at the end of the line.
        private void DrawTo(int clock)
        {
            if (_row < 0) return;

            int width = WidthOf(_drawingResolution);
            int delay = FetchDelay + (_highPicture ? ClocksPerWord : LowGroupClocks);
            int left = _leftClock + delay;
            int clocks = _highPicture ? StopHigh - StartHigh : Stop50 - Start50;
            int end = Math.Min(clock, left + clocks);
            int from = Math.Max(_drawnClock, left);
            _drawnClock = Math.Max(_drawnClock, clock);
            if (from >= end) return;

            int dotsPerClock = width / clocks;
            Span<uint> line = _drawing.AsSpan(_row * width, width);
            int planes = ShownResolution == HighResolution ? 1 : ShownResolution == 1 ? 2 : 4;
            int groupClocks = planes * ClocksPerWord;
            int data = _startClock + delay;                                      // where the first group is shown
            int dataEnd = data + (_lineWordCount / planes * groupClocks);        // and where the last one ends
            if (_lineWordCount == 0 || dataEnd <= from || data >= end)
            {
                line.Slice((from - left) * dotsPerClock, (end - from) * dotsPerClock).Fill(Border());
                return;
            }
            if (from < data)
            {
                line.Slice((from - left) * dotsPerClock, (data - from) * dotsPerClock).Fill(Border());
                from = data;
            }
            while (from < end && from < dataEnd)
            {
                int group = (from - data) / groupClocks;
                int groupStart = data + (group * groupClocks);
                int to = Math.Min(end, groupStart + groupClocks);
                DrawGroup(line.Slice((from - left) * dotsPerClock, (to - from) * dotsPerClock),
                    group * planes, planes, from - groupStart, dotsPerClock);
                from = to;
            }
            if (from < end) line.Slice((from - left) * dotsPerClock, (end - from) * dotsPerClock).Fill(Border());
        }

        // One group of 16 pixels, or the part of it from a clock on. The place in the group is counted
        // in half pixels, as a low-resolution pixel is two dots wide in a picture of 640 dots.
        private void DrawGroup(Span<uint> dots, int word, int planes, int fromClock, int dotsPerClock)
        {
            int halfPixelsPerClock = 32 / (planes * ClocksPerWord);
            int step = halfPixelsPerClock / dotsPerClock;
            int place = fromClock * halfPixelsPerClock;
            uint clear = _highPicture ? Monochrome(false) : 0;
            uint set = _highPicture ? Monochrome(true) : 0;
            for (int i = 0; i < dots.Length; i++, place += step)
            {
                int bit = 15 - (place >> 1);
                int colour = 0;
                for (int plane = 0; plane < planes; plane++)
                {
                    colour |= ((_lineWords[word + plane] >> bit) & 1) << plane;
                }
                dots[i] = !_highPicture ? _colours[colour] : colour != 0 ? set : clear;
            }
        }

        private uint Border() => _highPicture ? 0xFF000000u : _colours[0];

        // Palette entry 0 bit 0 is "Inverted/_Normal Monochrome" (Atari, Engineering Hardware
        // Specification of the ST, 7 January 1986, register $FF8240). TOS sets it, and a clear bit of
        // the picture is then white.
        private uint Monochrome(bool set)
        {
            bool inverted = (_palette[0] & 1) != 0;
            return set != inverted ? 0xFFFFFFFFu : 0xFF000000u;
        }

        private static int WidthOf(byte resolution) => resolution == 0 ? 320 : 640;

        private static int HeightOf(byte resolution) => resolution == HighResolution ? 2 * PictureLines : PictureLines;

        private void ResetRaster()
        {
            _wake?.Invoke();
            _syncMode = 0;
            _lineClock = 0;
            _line = 0;
            _lineInPicture = false;
            _displayEnable = false;
            _addressCounter = 0;
            PlaceShownPart();
            _drawingResolution = 0;
            _drawing = new uint[320 * PictureLines];
            Framebuffer = new uint[320 * PictureLines];
            SetColours();
            StartDrawing();
        }

        private void SetColours()
        {
            for (int i = 0; i < _colours.Length; i++) _colours[i] = PaletteToArgb(_palette[i]);
        }
    }
}
