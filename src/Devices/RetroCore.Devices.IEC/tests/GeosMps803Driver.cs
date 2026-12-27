//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Devices.IEC.Tests
{
    /// <summary>
    /// Says whether one dot of a picture is ink.
    /// </summary>
    /// <param name="x">
    /// The dot column, 0 at the left.
    /// </param>
    /// <param name="y">
    /// The dot row, 0 at the top.
    /// </param>
    /// <returns>
    /// True when the dot is ink.
    /// </returns>
    public delegate bool GeosPicturePixel(int x, int y);

    /// <summary>
    /// Takes what the GEOS printer driver puts on the serial bus, one bus action at a time.
    /// </summary>
    public interface IGeosDriverBus
    {
        /// <summary>
        /// The driver called the KERNAL's LISTEN.
        /// </summary>
        /// <param name="device">
        /// The device number.
        /// </param>
        void Listen(int device);

        /// <summary>
        /// The driver called the KERNAL's SECOND with a secondary address byte.
        /// </summary>
        /// <param name="value">
        /// The byte as sent: F0h + n opens channel n, E0h + n closes it, 60h + n is data for it.
        /// </param>
        void Secondary(byte value);

        /// <summary>
        /// The driver called the KERNAL's CIOUT with a data byte.
        /// </summary>
        /// <param name="value">
        /// The byte.
        /// </param>
        void Data(byte value);

        /// <summary>
        /// The driver called the KERNAL's UNLSN.
        /// </summary>
        void Unlisten();
    }

    /// <summary>
    /// What the GEOS printer driver "MPS-803" does on the serial bus, written out again in C# from
    /// the driver's own 6502 code, so a test can print a known picture the way GEOS does.
    /// </summary>
    /// <remarks>
    /// <para><b>Source.</b> The file <c>MPS-803</c> on the GEOS 128 system disk (GEOS file type 9,
    /// class "Printdriver V2.1", author "David Durran", 817 bytes, loaded at 7900h). The numbers in
    /// the comments are addresses in that file as loaded (file offset = address - 7900h). The disk
    /// is not in the repository; nothing of the driver's bytes is copied here.</para>
    /// <para><b>Checked against the real code.</b> The driver's bytes were run in a small 6502
    /// interpreter with the KERNAL and GEOS calls replaced by recorders, printing the picture of
    /// <c>CommodoreMpsPrinterGeosTests.TestPicture</c>; the test
    /// <c>The_Port_Of_The_Geos_Driver_Sends_The_Bytes_The_Real_Driver_Sent</c> holds the hash of
    /// the data bytes that run sent.</para>
    /// <para><b>Calls the driver makes.</b> FFB1h LISTEN, FF93h SECOND, FFA8h CIOUT and FFAEh UNLSN
    /// are the Commodore KERNAL jump table (read in the C64 and C128 KERNAL ROMs: four jumps, and
    /// the C64's own OPEN at F3D5h calls the first two for the device and F0h + channel). C2B0h
    /// SetDevice, C25Ch InitForIO, C25Fh DoneWithIO and
    /// C178h ClearRam are the GEOS jump table (GEOS source, <c>inc/jumptab.inc</c>); they send
    /// nothing on the bus.</para>
    /// <para><b>What goes on the bus:</b></para>
    /// The calls:
    ///  - StartPrint (7974h): LISTEN 4, F7h (open channel 7), UNLISTEN; then LISTEN 4, 67h, the
    ///    byte 9Fh, UNLISTEN.
    ///  - PrintBuffer (79C4h): LISTEN 4, 67h, one or two graphics lines, UNLISTEN. A line (7AABh)
    ///    is 08h, eight column bytes for every card up to the last card with ink in it, 0Dh, 0Fh.
    ///    A line with no ink is 08h 0Dh 0Fh. A column byte has bit 7 set and the top dot in bit 0
    ///    (7C1Eh, 7BD1h).
    ///  - StopPrint (7A05h): LISTEN 4, 67h, the rows still held as one more line, then 08h, one
    ///    0Ah for every line left on the page, 0Fh (7BEEh), UNLISTEN; then LISTEN 4, E7h (close
    ///    channel 7), UNLISTEN.
    /// <para><b>Eight rows in, seven rows out.</b> GEOS hands PrintBuffer 8 dot rows at a time (80
    /// cards of 8 bytes; the driver uses the first 60, 480 dots); the printer prints 7 rows per
    /// pass. The driver keeps the rows not yet printed in the caller's work buffer and counts in
    /// 7928h how many it holds (79D9h, 7AF1h, 7B20h, 7B44h).</para>
    /// </remarks>
    public sealed class GeosMps803Driver
    {
        // ── Fields ──

        private readonly IGeosDriverBus _bus;

        // The rows not printed yet, 8 bytes for each of the 60 cards: the work buffer the caller of
        // PrintBuffer passes in r1.
        private readonly byte[] _work = new byte[Cards * 8];

        private byte _rowCounter;   // 7928h: how many rows are held over, 0 to 7
        private byte _linesLeft;    // 792Dh: lines left on this page
        private byte _pageToggle;   // 792Eh: 00h or FFh, turned over at every end of page

        // ── Constants ──

        /// <summary>
        /// The cards (8 dots each) of one line: 60, so 480 dots (3Ch at 7A50h, 7AFDh, 7ACBh).
        /// </summary>
        public const int Cards = 60;

        /// <summary>
        /// The dots of one line: 480.
        /// </summary>
        public const int LineDots = Cards * 8;

        /// <summary>
        /// The lines the driver counts for one page of graphics: 113 (71h at 7981h).
        /// </summary>
        public const int LinesPerPage = 0x71;

        /// <summary>
        /// The printer's device number: 4 (7979h and every LISTEN).
        /// </summary>
        public const int Device = 4;

        // 7B18h: how many rows to move over before a line is printed, by the rows already held.
        private static readonly byte[] s_rowsToMove = { 8, 7, 6, 5, 4, 3, 2, 1 };

        // ── Constructors ──

        /// <summary>
        /// Builds the driver, as after InitForPrint (796Eh), which clears the page toggle.
        /// </summary>
        /// <param name="bus">
        /// Where the bus actions go.
        /// </param>
        public GeosMps803Driver(IGeosDriverBus bus)
        {
            _bus = bus;
            _pageToggle = 0;
        }

        // ── Public methods ──

        /// <summary>
        /// Prints a picture of 480 dots across as one GEOS page: StartPrint, one PrintBuffer for
        /// every 8 dot rows, StopPrint.
        /// </summary>
        /// <param name="picture">
        /// The picture.
        /// </param>
        /// <param name="bands">
        /// The number of 8-row bands, so of PrintBuffer calls.
        /// </param>
        public void PrintPage(GeosPicturePixel picture, int bands)
        {
            StartPrint();
            byte[] cards = new byte[80 * 8];
            for (int band = 0; band < bands; band++)
            {
                FillBand(cards, picture, band);
                PrintBuffer(cards);
            }
            StopPrint();
        }

        /// <summary>
        /// StartPrint (7974h) for graphics: opens channel 7 and sends 9Fh.
        /// </summary>
        public void StartPrint()
        {
            _linesLeft = LinesPerPage;   // 7981h
            _rowCounter = 0;             // 798Dh
            // 792Fh: LISTEN 4, SECOND F7h, UNLSN.
            _bus.Listen(Device);
            _bus.Secondary(0xF7);
            _bus.Unlisten();
            // 799Bh: LISTEN 4, SECOND 67h (794Bh), CIOUT 9Fh, UNLSN.
            _bus.Listen(Device);
            _bus.Secondary(0x67);
            _bus.Data(0x9F);
            _bus.Unlisten();
        }

        /// <summary>
        /// PrintBuffer (79C4h): takes 8 more dot rows and prints the lines that are full.
        /// </summary>
        /// <param name="cards">
        /// The rows in GEOS card order: 8 bytes for each card, top row first, the left dot in bit 7.
        /// Only the first 60 cards are used. The array is not changed (the driver itself shifts
        /// the caller's buffer).
        /// </param>
        public void PrintBuffer(byte[] cards)
        {
            _bus.Listen(Device);
            _bus.Secondary(0x67);
            PrintRows(cards);
            _bus.Unlisten();
        }

        /// <summary>
        /// StopPrint (7A05h) for graphics: prints the rows still held, feeds to the end of the
        /// page and closes channel 7.
        /// </summary>
        public void StopPrint()
        {
            _bus.Listen(Device);
            _bus.Secondary(0x67);
            // 7A15h-7A40h: ClearRam on the caller's 640 byte buffer, then the same as PrintBuffer.
            PrintRows(new byte[80 * 8]);
            FormFeed();
            _bus.Unlisten();
            // 793Dh: LISTEN 4, SECOND E7h, UNLSN.
            _bus.Listen(Device);
            _bus.Secondary(0xE7);
            _bus.Unlisten();
        }

        /// <summary>
        /// Fills a PrintBuffer block with one 8-row band of a picture.
        /// </summary>
        /// <param name="cards">
        /// The 640 byte block to fill.
        /// </param>
        /// <param name="picture">
        /// The picture.
        /// </param>
        /// <param name="band">
        /// The band, 0 for dot rows 0 to 7.
        /// </param>
        public static void FillBand(byte[] cards, GeosPicturePixel picture, int band)
        {
            for (int card = 0; card < 80; card++)
            {
                for (int row = 0; row < 8; row++)
                {
                    int value = 0;
                    for (int bit = 0; bit < 8; bit++)
                    {
                        int x = card * 8 + bit;
                        if (x < LineDots && picture(x, band * 8 + row))
                        {
                            value |= 0x80 >> bit;
                        }
                    }
                    cards[card * 8 + row] = (byte)value;
                }
            }
        }

        // ── Private methods ──

        // 79D9h: move rows over, print a line, move the rest over; when 7 rows were already held,
        // 8 are held now and a second line is printed.
        private void PrintRows(byte[] cards)
        {
            byte[] data = (byte[])cards.Clone();
            MoveRows(data, s_rowsToMove[_rowCounter]);   // 7AF1h
            PrintLine();                                 // 7AABh
            MoveRows(data, _rowCounter);                 // 7B20h
            if (_rowCounter == 7)                        // 79EAh
            {
                PrintLine();
                _rowCounter = 0;
            }
            _rowCounter++;
        }

        // 7B44h, for every card: take the card's top row out of the new data (the rows below move
        // up, 7BB3h) and put it in at the bottom of the held rows (which move up, 7BA1h), count
        // times. The count is tested after it is lowered (7B4Ch), so 0 runs 256 times.
        private void MoveRows(byte[] data, int count)
        {
            int times = count == 0 ? 256 : count;
            for (int card = 0; card < Cards; card++)
            {
                int at = card * 8;
                for (int n = 0; n < times; n++)
                {
                    byte top = data[at];
                    for (int y = 0; y < 7; y++)
                    {
                        data[at + y] = data[at + y + 1];
                        _work[at + y] = _work[at + y + 1];
                    }
                    _work[at + 7] = top;
                }
            }
        }

        // 7AABh: one graphics line from the top 7 of the held rows.
        private void PrintLine()
        {
            // 7B67h: count the cards at the right end whose rows 0 to 6 are all blank.
            int blank = 0;
            for (int card = Cards - 1; card >= 0; card--)
            {
                bool ink = false;
                for (int y = 0; y < 7; y++)
                {
                    if (_work[card * 8 + y] != 0)
                    {
                        ink = true;
                    }
                }
                if (ink)
                {
                    break;
                }
                blank++;
            }

            _bus.Data(0x08);                             // 7BC5h
            for (int card = 0; card < Cards - blank; card++)
            {
                // 7C1Eh: turn the card's 8 row bytes into 8 column bytes, row 0 in bit 0.
                // 7BD1h: send each with bit 7 set, which also hides row 7.
                for (int x = 0; x < 8; x++)
                {
                    int column = 0;
                    for (int y = 0; y < 8; y++)
                    {
                        if ((_work[card * 8 + y] & (0x80 >> x)) != 0)
                        {
                            column |= 1 << y;
                        }
                    }
                    _bus.Data((byte)(column | 0x80));
                }
            }
            _linesLeft--;                                // 7BE5h
            _bus.Data(0x0D);
            _bus.Data(0x0F);                             // 7BCBh
        }

        // 7BEEh, graphics: 08h, a line feed for every line left on the page, 0Fh. Every second
        // page is one line shorter.
        private void FormFeed()
        {
            _bus.Data(0x08);
            _pageToggle ^= 0xFF;
            bool feed = true;
            if (_pageToggle == 0)
            {
                _linesLeft--;
                feed = _linesLeft != 0;
            }
            while (feed)
            {
                _bus.Data(0x0A);
                _linesLeft--;
                feed = _linesLeft != 0;
            }
            _bus.Data(0x0F);
        }
    }
}
