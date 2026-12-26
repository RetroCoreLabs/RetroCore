//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using System.Text;
using RetroCore.Abstractions.Printing;
using NUnit.Framework;

namespace RetroCore.Abstractions.Tests
{
    /// <summary>
    /// Covers <see cref="PrinterPdf"/>: the text-only overload and the segment overload
    /// that embeds bit-image graphics strips as 1-bit image XObjects.
    /// </summary>
    [TestFixture]
    public sealed class PrinterPdfTests
    {
        [Test]
        public void TextOnly_Build_Is_A_Wellformed_Pdf()
        {
            byte[] pdf = PrinterPdf.Build(new List<string> { "HELLO", "WORLD" });
            string s = Encoding.ASCII.GetString(pdf);

            Assert.That(s, Does.StartWith("%PDF-1.4"));
            Assert.That(s, Does.Contain("(HELLO)"));
            Assert.That(s, Does.Contain("(WORLD)"));
            Assert.That(s.TrimEnd(), Does.EndWith("%%EOF"));
        }

        [Test]
        public void Segments_With_Graphics_Emit_An_Image_XObject_Of_The_Right_Size()
        {
            List<PrinterSegment> segs = new List<PrinterSegment>
            {
                PrinterSegment.ForText("TITLE"),
                PrinterSegment.ForGraphics(new byte[] { 0x7F, 0x40, 0x55, 0x01 }), // 4 columns
            };

            byte[] pdf = PrinterPdf.Build(segs);
            string s = Encoding.ASCII.GetString(pdf);

            Assert.That(s, Does.Contain("(TITLE)"), "text segment rendered");
            Assert.That(s, Does.Contain("/Subtype /Image"));
            Assert.That(s, Does.Contain("/Width 4"), "one column per byte");
            Assert.That(s, Does.Contain("/Height 7"), "MPS bit-image is 7 dots tall");
            Assert.That(s, Does.Contain("/Im0 Do"), "image placed in the content stream");
            Assert.That(s.TrimEnd(), Does.EndWith("%%EOF"));
        }

        [Test]
        public void Multiple_Graphics_Segments_Get_Distinct_Image_Resources()
        {
            List<PrinterSegment> segs = new List<PrinterSegment>
            {
                PrinterSegment.ForGraphics(new byte[] { 0xFF }),
                PrinterSegment.ForGraphics(new byte[] { 0x81, 0x81 }),
            };

            string s = Encoding.ASCII.GetString(PrinterPdf.Build(segs));

            Assert.That(s, Does.Contain("/Im0 Do"));
            Assert.That(s, Does.Contain("/Im1 Do"));
        }
    }
}
