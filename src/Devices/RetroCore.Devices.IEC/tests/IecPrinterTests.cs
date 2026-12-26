//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using System.Text;
using RetroCore.Abstractions.Printing;
using RetroCore.Devices.IEC;
using NUnit.Framework;

namespace RetroCore.Devices.IEC.Tests
{
    /// <summary>
    /// Validation of the MPS-801/803 HLE printer: PETSCII text capture, line
    /// completion on carriage return, uppercase/business mode selection, bit-image
    /// graphics capture, and the text / PDF output.
    /// </summary>
    [TestFixture]
    public class IecPrinterTests
    {
        private static byte[] Ascii(string s) => Encoding.ASCII.GetBytes(s);

        // ── Text capture ──

        /// <summary>Printable bytes accumulate and a carriage return finishes a line.</summary>
        [Test]
        public void Text_CarriageReturnFinishesLine()
        {
            IECPrinter printer = new IECPrinter(4);
            printer.AcceptBytes(Ascii("HELLO"));
            printer.AcceptByte(0x0D);
            printer.AcceptBytes(Ascii("WORLD"));
            printer.AcceptByte(0x0D);

            Assert.That(printer.Lines, Has.Count.EqualTo(2));
            Assert.That(printer.Lines[0], Is.EqualTo("HELLO"));
            Assert.That(printer.Lines[1], Is.EqualTo("WORLD"));
        }

        /// <summary>A finished line raises the line event.</summary>
        [Test]
        public void Text_LineEventFires()
        {
            IECPrinter printer = new IECPrinter(4);
            List<string> printed = new List<string>();
            printer.OnLinePrinted += line => printed.Add(line);

            printer.AcceptBytes(Ascii("LINE1"));
            printer.AcceptByte(0x0D);
            Assert.That(printed, Is.EqualTo(new[] { "LINE1" }));
        }

        /// <summary>An unterminated current line is still included in the text output.</summary>
        [Test]
        public void Text_UnterminatedLineIncluded()
        {
            IECPrinter printer = new IECPrinter(4);
            printer.AcceptBytes(Ascii("DONE"));
            printer.AcceptByte(0x0D);
            printer.AcceptBytes(Ascii("PARTIAL"));
            Assert.That(printer.GetText(), Is.EqualTo("DONE\nPARTIAL"));
        }

        /// <summary>Control codes (cursor / colour) are dropped from the text.</summary>
        [Test]
        public void Text_ControlCodesDropped()
        {
            IECPrinter printer = new IECPrinter(4);
            printer.AcceptByte(0x12); // RVS ON
            printer.AcceptBytes(Ascii("AB"));
            printer.AcceptByte(0x91); // cursor up
            printer.AcceptBytes(Ascii("CD"));
            Assert.That(printer.GetText(), Is.EqualTo("ABCD"));
        }

        // ── Mode ──

        /// <summary>Secondary address 7 selects the lowercase/business set.</summary>
        [Test]
        public void Mode_BusinessLowercasesLetters()
        {
            IECPrinter printer = new IECPrinter(4);
            printer.SelectChannel(7);
            Assert.That(printer.Mode, Is.EqualTo(PrinterMode.LowercaseBusiness));

            // $41-$5A print as a-z in business mode.
            printer.AcceptBytes(new byte[] { 0x41, 0x42, 0x43 });
            Assert.That(printer.GetText(), Is.EqualTo("abc"));
        }

        /// <summary>Business mode prints $C1-$DA as uppercase A-Z.</summary>
        [Test]
        public void Mode_BusinessUppercaseRange()
        {
            IECPrinter printer = new IECPrinter(4);
            printer.SelectChannel(7);
            printer.AcceptBytes(new byte[] { 0xC1, 0xC2 });
            Assert.That(printer.GetText(), Is.EqualTo("AB"));
        }

        /// <summary>The default mode prints $41-$5A as uppercase A-Z.</summary>
        [Test]
        public void Mode_DefaultUppercase()
        {
            IECPrinter printer = new IECPrinter(4);
            Assert.That(printer.Mode, Is.EqualTo(PrinterMode.UppercaseGraphics));
            printer.AcceptBytes(new byte[] { 0x41, 0x42 });
            Assert.That(printer.GetText(), Is.EqualTo("AB"));
        }

        // ── Graphics ──

        /// <summary>
        /// CHR$(8) enters bit-image mode; bytes with bit 7 set become 7-dot columns
        /// (stored as their low 7 bits); CR finishes the strip. No text is produced.
        /// </summary>
        [Test]
        public void Graphics_BitImageColumnsAreCaptured()
        {
            IECPrinter printer = new IECPrinter(4);
            printer.AcceptByte(0x08); // enter bit-image mode
            printer.AcceptBytes(new byte[] { 0xFF, 0xC0, 0xD5 }); // bit7-set columns
            printer.AcceptByte(0x0D); // CR flushes the graphics band

            Assert.That(printer.Segments.Count, Is.EqualTo(1));
            Assert.That(printer.Segments[0].Kind, Is.EqualTo(PrinterSegmentKind.Graphics));
            Assert.That(printer.Segments[0].Columns, Is.EqualTo(new byte[] { 0x7F, 0x40, 0x55 }));
            Assert.That(printer.Lines, Is.Empty, "graphics don't become text");
        }

        /// <summary>Bytes without bit 7 set are ignored while in bit-image mode.</summary>
        [Test]
        public void Graphics_NonGraphicsBytesIgnoredInBitMode()
        {
            IECPrinter printer = new IECPrinter(4);
            printer.AcceptByte(0x08);
            printer.AcceptBytes(new byte[] { 0x41, 0xFF, 0x30 }); // only 0xFF is a column
            printer.AcceptByte(0x0D);

            Assert.That(printer.Segments[0].Columns, Is.EqualTo(new byte[] { 0x7F }));
        }

        /// <summary>CHR$(26) N repeats the next bit-image column N times.</summary>
        [Test]
        public void Graphics_RepeatDuplicatesColumn()
        {
            IECPrinter printer = new IECPrinter(4);
            printer.AcceptByte(0x08);
            printer.AcceptByte(0x1A); // CHR$(26) repeat
            printer.AcceptByte(0x03); // count = 3
            printer.AcceptByte(0xFF); // the column to repeat
            printer.AcceptByte(0x0D);

            Assert.That(printer.Segments[0].Columns, Is.EqualTo(new byte[] { 0x7F, 0x7F, 0x7F }));
        }

        /// <summary>CHR$(15) leaves bit-image mode; following bytes are text again, in order.</summary>
        [Test]
        public void Graphics_StandardModeExitsBitImage_TextFollows()
        {
            IECPrinter printer = new IECPrinter(4);
            printer.AcceptByte(0x08);
            printer.AcceptByte(0xC1);   // one column
            printer.AcceptByte(0x0F);   // CHR$(15) -> standard mode, flushes strip
            printer.AcceptBytes(Ascii("AB"));
            printer.AcceptByte(0x0D);

            Assert.That(printer.Segments.Count, Is.EqualTo(2));
            Assert.That(printer.Segments[0].Kind, Is.EqualTo(PrinterSegmentKind.Graphics));
            Assert.That(printer.Segments[1].Kind, Is.EqualTo(PrinterSegmentKind.Text));
            Assert.That(printer.Segments[1].Text, Is.EqualTo("AB"));
        }

        /// <summary>Text then graphics on one line render as a text segment then a graphics segment.</summary>
        [Test]
        public void Graphics_TextThenGraphicsPreservesOrder()
        {
            IECPrinter printer = new IECPrinter(4);
            printer.AcceptBytes(Ascii("HI"));
            printer.AcceptByte(0x08);   // enter bit-image -> flushes "HI" as text
            printer.AcceptByte(0xFF);
            printer.AcceptByte(0x0D);

            Assert.That(printer.Segments.Count, Is.EqualTo(2));
            Assert.That(printer.Segments[0].Kind, Is.EqualTo(PrinterSegmentKind.Text));
            Assert.That(printer.Segments[0].Text, Is.EqualTo("HI"));
            Assert.That(printer.Segments[1].Kind, Is.EqualTo(PrinterSegmentKind.Graphics));
        }

        /// <summary>A PDF with captured graphics embeds a 1-bit image XObject.</summary>
        [Test]
        public void Graphics_PdfEmbedsImageXObject()
        {
            IECPrinter printer = new IECPrinter(4);
            printer.AcceptByte(0x08);
            printer.AcceptBytes(new byte[] { 0xFF, 0xC0 });
            printer.AcceptByte(0x0D);

            byte[] pdf = printer.ToPdf();
            string text = Encoding.ASCII.GetString(pdf);

            Assert.That(text, Does.StartWith("%PDF-1.4"));
            Assert.That(text, Does.Contain("/Subtype /Image"));
            Assert.That(text, Does.Contain("/BitsPerComponent 1"));
            Assert.That(text, Does.Contain("/ASCIIHexDecode"));
            Assert.That(text.TrimEnd(), Does.EndWith("%%EOF"));
        }

        // ── Output ──

        /// <summary>The PDF output is a well-formed PDF containing the printed text.</summary>
        [Test]
        public void Pdf_IsValidAndContainsText()
        {
            IECPrinter printer = new IECPrinter(4);
            printer.AcceptBytes(Ascii("COMMODORE"));
            printer.AcceptByte(0x0D);

            byte[] pdf = printer.ToPdf();
            string text = Encoding.ASCII.GetString(pdf);

            Assert.That(text, Does.StartWith("%PDF-1.4"));
            Assert.That(text, Does.Contain("/Type /Catalog"));
            Assert.That(text, Does.Contain("(COMMODORE)"), "printed line embedded in the content stream");
            Assert.That(text, Does.Contain("startxref"));
            Assert.That(text.TrimEnd(), Does.EndWith("%%EOF"));
        }

        /// <summary>Parentheses and backslashes in text are escaped in the PDF.</summary>
        [Test]
        public void Pdf_EscapesStringDelimiters()
        {
            IECPrinter printer = new IECPrinter(4);
            printer.AcceptBytes(Ascii("A(B)C"));
            byte[] pdf = printer.ToPdf();
            string text = Encoding.ASCII.GetString(pdf);
            Assert.That(text, Does.Contain(@"A\(B\)C"));
        }

        // ── Reset ──

        /// <summary>Reset clears captured output and returns to the default mode.</summary>
        [Test]
        public void Reset_ClearsEverything()
        {
            IECPrinter printer = new IECPrinter(4);
            printer.SelectChannel(7);
            printer.AcceptBytes(Ascii("X"));
            printer.AcceptByte(0x0D);

            printer.Reset();
            Assert.That(printer.Lines, Is.Empty);
            Assert.That(printer.GetText(), Is.Empty);
            Assert.That(printer.Mode, Is.EqualTo(PrinterMode.UppercaseGraphics));
        }
    }
}
