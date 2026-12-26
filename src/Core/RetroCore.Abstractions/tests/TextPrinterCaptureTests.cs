//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using RetroCore.Abstractions.Printing;
using NUnit.Framework;

namespace RetroCore.Abstractions.Tests
{
    /// <summary>
    /// Covers the reusable <see cref="TextPrinterCapture"/>: line assembly (CR+LF
    /// collapses to one break), text/PDF rendering, the line-printed event, and clear.
    /// </summary>
    [TestFixture]
    public sealed class TextPrinterCaptureTests
    {
        private static void Feed(TextPrinterCapture p, string s)
        {
            for (int i = 0; i < s.Length; i++) p.AcceptByte((byte)s[i]);
        }

        [Test]
        public void Lf_Finishes_A_Line_And_Cr_Is_Ignored()
        {
            TextPrinterCapture p = new TextPrinterCapture("LPT1");
            // CP/M list devices emit CR+LF; that must produce exactly one line break.
            Feed(p, "HELLO\r\nWORLD\r\n");

            Assert.That(p.Lines.Count, Is.EqualTo(2));
            Assert.That(p.Lines[0], Is.EqualTo("HELLO"));
            Assert.That(p.Lines[1], Is.EqualTo("WORLD"));
        }

        [Test]
        public void GetText_Includes_An_Unterminated_Trailing_Line()
        {
            TextPrinterCapture p = new TextPrinterCapture("LPT1");
            Feed(p, "DONE\r\nTAIL");

            Assert.That(p.GetText(), Is.EqualTo("DONE\nTAIL"));
        }

        [Test]
        public void Non_Printable_Control_Codes_Are_Dropped()
        {
            TextPrinterCapture p = new TextPrinterCapture("LPT1");
            p.AcceptByte((byte)'A');
            p.AcceptByte(0x1B); // ESC
            p.AcceptByte(0x09); // TAB
            p.AcceptByte((byte)'B');

            Assert.That(p.GetText(), Is.EqualTo("AB"));
        }

        [Test]
        public void LinePrinted_Fires_Per_Completed_Line()
        {
            TextPrinterCapture p = new TextPrinterCapture("LPT1");
            List<string> fired = new List<string>();
            p.LinePrinted += line => fired.Add(line);

            Feed(p, "ONE\nTWO\n");

            Assert.That(fired, Is.EqualTo(new[] { "ONE", "TWO" }));
        }

        [Test]
        public void ToPdf_Emits_A_Pdf_Document()
        {
            TextPrinterCapture p = new TextPrinterCapture("LPT1");
            Feed(p, "HELLO\n");

            byte[] pdf = p.ToPdf();

            Assert.That(pdf.Length, Is.GreaterThan(4));
            // "%PDF" magic header.
            Assert.That(pdf[0], Is.EqualTo((byte)'%'));
            Assert.That(pdf[1], Is.EqualTo((byte)'P'));
            Assert.That(pdf[2], Is.EqualTo((byte)'D'));
            Assert.That(pdf[3], Is.EqualTo((byte)'F'));
        }

        [Test]
        public void Clear_Empties_All_Captured_Output()
        {
            TextPrinterCapture p = new TextPrinterCapture("LPT1");
            Feed(p, "A\nB");

            p.Clear();

            Assert.That(p.Lines, Is.Empty);
            Assert.That(p.GetText(), Is.EqualTo(string.Empty));
        }
    }
}
