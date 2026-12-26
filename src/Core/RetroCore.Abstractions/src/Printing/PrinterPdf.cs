//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace RetroCore.Abstractions.Printing
{
    /// <summary>
    /// Our own small PDF writer, with no outside library (Ronny's decision, 2026-11-16): printed
    /// pages of the page model, any number and any paper size, and the older single-page text and
    /// strip layouts.
    /// </summary>
    /// <remarks>
    /// <para><b>Pages</b> (<see cref="Build(IReadOnlyList{PrinterPage})"/>): one PDF page per
    /// <see cref="PrinterPage"/>, its MediaBox the page's paper size in points. Text runs are drawn
    /// with the standard PDF Courier fonts (Courier, Courier-Bold, Courier-Oblique,
    /// Courier-BoldOblique, picked by the run's style) whatever font the run names: embedding a
    /// printer's own font comes with the Epson and LaserJet models, so until then every text is in
    /// that stand-in font. Underline is a thin filled rectangle under the run. Bit images are 1-bit
    /// image objects, one per item; filled rectangles are filled paths.</para>
    /// <para><b>The file</b> is PDF 1.4, all ASCII: image data is written as hex
    /// (ASCIIHexDecode), nothing is compressed, and the cross-reference table gives the byte
    /// offset of every object.</para>
    /// </remarks>
    public static class PrinterPdf
    {
        private const int PageWidth = 612;   // 8.5" at 72 dpi
        private const int PageHeight = 792;  // 11"
        private const int FontSize = 10;
        private const int Leading = 12;
        private const int Margin = 50;

        private const double DotSize = 1.2;   // PDF points per dot in a bit-image strip

        // The four standard Courier fonts, as objects 3 to 6 of a page-model document, in the order
        // of FontIndex: plain, bold, oblique, bold oblique.
        private static readonly string[] s_courierFonts = { "Courier", "Courier-Bold", "Courier-Oblique", "Courier-BoldOblique" };

        /// <summary>
        /// Builds a PDF document with one page per printed page, each the page's own paper size.
        /// </summary>
        /// <param name="pages">
        /// The pages, in print order.
        /// </param>
        /// <returns>
        /// The PDF document bytes.
        /// </returns>
        /// <exception cref="ArgumentException">
        /// Thrown when <paramref name="pages"/> is empty: a PDF needs at least one page.
        /// </exception>
        public static byte[] Build(IReadOnlyList<PrinterPage> pages)
        {
            if (pages == null || pages.Count == 0) throw new ArgumentException("A PDF needs at least one page.", nameof(pages));

            // Objects: 1 catalog, 2 page tree, 3-6 the Courier fonts, then for each page its page
            // object, its content stream and its images. Numbers are given out as the pages are
            // written, so the page tree (written last, into slot 2) can list the page objects.
            List<string> objects = new List<string>();
            objects.Add("<< /Type /Catalog /Pages 2 0 R >>");
            objects.Add(string.Empty);
            for (int f = 0; f < s_courierFonts.Length; f++)
            {
                objects.Add("<< /Type /Font /Subtype /Type1 /BaseFont /" + s_courierFonts[f] + " /Encoding /WinAnsiEncoding >>");
            }

            StringBuilder kids = new StringBuilder();
            for (int p = 0; p < pages.Count; p++)
            {
                PrinterPage page = pages[p];
                int pageObj = objects.Count + 1;
                int contentObj = pageObj + 1;
                objects.Add(string.Empty);
                objects.Add(string.Empty);

                StringBuilder content = new StringBuilder();
                StringBuilder images = new StringBuilder();
                int imageIndex = 0;
                IReadOnlyList<PrinterPageItem> items = page.Items;
                for (int i = 0; i < items.Count; i++)
                {
                    PrinterPageItem item = items[i];
                    switch (item.Kind)
                    {
                        case PrinterPageItemKind.Text:
                            AppendText(content, page, item);
                            break;

                        case PrinterPageItemKind.BitImage:
                        {
                            string resName = "Im" + imageIndex.ToString(CultureInfo.InvariantCulture);
                            int imageObj = objects.Count + 1;
                            objects.Add(BuildBitImageObject(item));
                            images.Append('/').Append(resName).Append(' ').Append(imageObj.ToString(CultureInfo.InvariantCulture)).Append(" 0 R ");
                            double bottom = page.Height - item.Y - item.Height;
                            content.Append("q ").Append(F(item.Width)).Append(" 0 0 ").Append(F(item.Height)).Append(' ')
                                   .Append(F(item.X)).Append(' ').Append(F(bottom)).Append(" cm /").Append(resName).Append(" Do Q\n");
                            imageIndex++;
                            break;
                        }

                        case PrinterPageItemKind.FilledRectangle:
                            AppendRectangle(content, page, item.X, item.Y, item.Width, item.Height);
                            break;
                    }
                }

                string resources = "<< /Font << /F1 3 0 R /F2 4 0 R /F3 5 0 R /F4 6 0 R >>"
                    + (imageIndex > 0 ? " /XObject << " + images.ToString().TrimEnd() + " >>" : string.Empty) + " >>";
                objects[pageObj - 1] = "<< /Type /Page /Parent 2 0 R /MediaBox [0 0 " + F(page.Width) + " " + F(page.Height) + "] "
                    + "/Resources " + resources + " /Contents " + contentObj.ToString(CultureInfo.InvariantCulture) + " 0 R >>";
                string stream = content.ToString();
                objects[contentObj - 1] = "<< /Length " + stream.Length.ToString(CultureInfo.InvariantCulture) + " >>\nstream\n" + stream + "\nendstream";
                kids.Append(pageObj.ToString(CultureInfo.InvariantCulture)).Append(" 0 R ");
            }

            objects[1] = "<< /Type /Pages /Kids [" + kids.ToString().TrimEnd() + "] /Count " + pages.Count.ToString(CultureInfo.InvariantCulture) + " >>";
            return Assemble(objects);
        }

        /// <summary>
        /// Build a single-page PDF from an ordered mix of text lines and bit-image
        /// graphics strips, rendered top-to-bottom in order. Graphics strips are
        /// embedded as 1-bit image XObjects (Commodore MPS bit-image output).
        /// </summary>
        /// <param name="segments">The printout segments, in print order.</param>
        /// <returns>The PDF document bytes.</returns>
        public static byte[] Build(IReadOnlyList<PrinterSegment> segments)
        {
            // Count graphics strips first — each becomes its own image XObject, so the
            // object numbering (and the page's /Resources) depends on the count.
            int imageCount = 0;
            for (int i = 0; i < segments.Count; i++)
            {
                if (segments[i].Kind == PrinterSegmentKind.Graphics && segments[i].Columns != null && segments[i].Columns!.Length > 0)
                {
                    imageCount++;
                }
            }

            // Fixed objects: 1 catalog, 2 pages, 3 page, 4 font. Then N image XObjects
            // (5 .. 4+N). Then the content stream (5+N).
            const int firstImageObj = 5;
            int contentObj = firstImageObj + imageCount;

            // Build the content stream and the image objects together (the content
            // references each image by its /ImK resource name and object number).
            StringBuilder content = new StringBuilder();
            List<string> imageObjects = new List<string>(imageCount);
            StringBuilder xobjectRes = new StringBuilder();

            double y = PageHeight - Margin;
            int imgIndex = 0;
            for (int s = 0; s < segments.Count; s++)
            {
                PrinterSegment seg = segments[s];
                if (seg.Kind == PrinterSegmentKind.Graphics && seg.Columns != null && seg.Columns.Length > 0)
                {
                    int cols = seg.Columns.Length;
                    double w = cols * DotSize;
                    double h = PrinterSegment.GraphicsHeight * DotSize;
                    double bottom = y - h;
                    string resName = "Im" + imgIndex.ToString(CultureInfo.InvariantCulture);
                    int objNum = firstImageObj + imgIndex;

                    // Place the image: cm maps the unit square to a w x h box at (Margin, bottom).
                    content.Append("q ");
                    content.Append(F(w)).Append(" 0 0 ").Append(F(h)).Append(' ');
                    content.Append(F(Margin)).Append(' ').Append(F(bottom)).Append(" cm /");
                    content.Append(resName).Append(" Do Q\n");

                    imageObjects.Add(BuildImageObject(seg.Columns));
                    xobjectRes.Append('/').Append(resName).Append(' ')
                              .Append(objNum.ToString(CultureInfo.InvariantCulture)).Append(" 0 R ");

                    y = bottom - Leading * 0.5;
                    imgIndex++;
                }
                else
                {
                    // Text line — show it at the current baseline.
                    content.Append("BT /F1 ").Append(FontSize.ToString(CultureInfo.InvariantCulture)).Append(" Tf ");
                    content.Append(F(Margin)).Append(' ').Append(F(y - FontSize)).Append(" Td (");
                    content.Append(Escape(seg.Text ?? string.Empty));
                    content.Append(") Tj ET\n");
                    y -= Leading;
                }
            }

            string resources = "<< /Font << /F1 4 0 R >>" +
                (imageCount > 0 ? " /XObject << " + xobjectRes.ToString().TrimEnd() + " >>" : string.Empty) +
                " >>";

            List<string> objects = new List<string>(contentObj);
            objects.Add("<< /Type /Catalog /Pages 2 0 R >>");
            objects.Add("<< /Type /Pages /Kids [3 0 R] /Count 1 >>");
            objects.Add($"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 {PageWidth} {PageHeight}] " +
                        $"/Resources {resources} /Contents {contentObj.ToString(CultureInfo.InvariantCulture)} 0 R >>");
            objects.Add("<< /Type /Font /Subtype /Type1 /BaseFont /Courier >>");
            for (int i = 0; i < imageObjects.Count; i++)
            {
                objects.Add(imageObjects[i]);
            }
            string contentStr = content.ToString();
            objects.Add($"<< /Length {contentStr.Length} >>\nstream\n{contentStr}\nendstream");

            return Assemble(objects);
        }

        /// <summary>Build a single-page PDF from the given text lines.</summary>
        /// <param name="lines">The lines to render.</param>
        /// <returns>The PDF document bytes.</returns>
        public static byte[] Build(IReadOnlyList<string> lines)
        {
            string content = BuildContentStream(lines);

            // Five PDF objects: catalog, pages, page, font, content stream.
            string[] objects =
            {
                "<< /Type /Catalog /Pages 2 0 R >>",
                "<< /Type /Pages /Kids [3 0 R] /Count 1 >>",
                $"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 {PageWidth} {PageHeight}] " +
                    "/Resources << /Font << /F1 4 0 R >> >> /Contents 5 0 R >>",
                "<< /Type /Font /Subtype /Type1 /BaseFont /Courier >>",
                $"<< /Length {content.Length} >>\nstream\n{content}\nendstream"
            };

            return Assemble(new List<string>(objects));
        }

        // Serialize a list of PDF object bodies (1-based) into a complete document with
        // an xref table and trailer. Shared by both Build overloads.
        private static byte[] Assemble(List<string> objects)
        {
            StringBuilder pdf = new StringBuilder();
            List<int> offsets = new List<int>();

            pdf.Append("%PDF-1.4\n");
            for (int i = 0; i < objects.Count; i++)
            {
                offsets.Add(pdf.Length);
                pdf.Append((i + 1).ToString(CultureInfo.InvariantCulture));
                pdf.Append(" 0 obj\n");
                pdf.Append(objects[i]);
                pdf.Append("\nendobj\n");
            }

            int xrefStart = pdf.Length;
            pdf.Append("xref\n");
            pdf.Append("0 ");
            pdf.Append((objects.Count + 1).ToString(CultureInfo.InvariantCulture));
            pdf.Append('\n');
            pdf.Append("0000000000 65535 f \n");
            for (int i = 0; i < offsets.Count; i++)
            {
                pdf.Append(offsets[i].ToString("D10", CultureInfo.InvariantCulture));
                pdf.Append(" 00000 n \n");
            }

            pdf.Append("trailer\n<< /Size ");
            pdf.Append((objects.Count + 1).ToString(CultureInfo.InvariantCulture));
            pdf.Append(" /Root 1 0 R >>\nstartxref\n");
            pdf.Append(xrefStart.ToString(CultureInfo.InvariantCulture));
            pdf.Append("\n%%EOF\n");

            return Encoding.ASCII.GetBytes(pdf.ToString());
        }

        // Build a 1-bit image XObject from a run of bit-image columns. The image is
        // GraphicsHeight (7) rows tall and columns.Length wide. Each column byte's bit
        // y is the dot at row y (bit 0 = top). In 1-bit DeviceGray 0 = black (ink), so a
        // set dot packs as 0. Rows are MSB-first and byte-padded; the data is
        // ASCIIHexDecode-filtered so the whole PDF stays ASCII.
        private static string BuildImageObject(byte[] columns)
        {
            int width = columns.Length;
            int rowBytes = (width + 7) / 8;
            StringBuilder hex = new StringBuilder(rowBytes * PrinterSegment.GraphicsHeight * 2);
            for (int y = 0; y < PrinterSegment.GraphicsHeight; y++)
            {
                int bitPos = 0;
                int acc = 0;
                for (int x = 0; x < width; x++)
                {
                    bool ink = ((columns[x] >> y) & 1) != 0;
                    // 1-bit DeviceGray: 0 = black. Ink -> 0, background -> 1.
                    acc = (acc << 1) | (ink ? 0 : 1);
                    bitPos++;
                    if (bitPos == 8)
                    {
                        hex.Append(acc.ToString("X2", CultureInfo.InvariantCulture));
                        acc = 0;
                        bitPos = 0;
                    }
                }
                if (bitPos > 0)
                {
                    acc <<= (8 - bitPos);   // pad the last byte of the row with background bits
                    hex.Append(acc.ToString("X2", CultureInfo.InvariantCulture));
                }
            }
            string data = hex.ToString();
            return "<< /Type /XObject /Subtype /Image /Width " + width.ToString(CultureInfo.InvariantCulture) +
                   " /Height " + PrinterSegment.GraphicsHeight.ToString(CultureInfo.InvariantCulture) +
                   " /BitsPerComponent 1 /ColorSpace /DeviceGray /Filter /ASCIIHexDecode /Length " +
                   (data.Length + 1).ToString(CultureInfo.InvariantCulture) + " >>\nstream\n" + data + ">\nendstream";
        }

        // Draws one text run: the Courier stand-in picked by its style, at its baseline, and a thin
        // rectangle under it when it is underlined.
        private static void AppendText(StringBuilder content, PrinterPage page, PrinterPageItem item)
        {
            int font = 1;
            if ((item.Style & PrinterTextStyle.Bold) != 0) font += 1;
            if ((item.Style & PrinterTextStyle.Italic) != 0) font += 2;
            double baseline = page.Height - item.Y;
            content.Append("BT /F").Append(font.ToString(CultureInfo.InvariantCulture)).Append(' ').Append(F(item.FontSize)).Append(" Tf ");
            content.Append(F(item.X)).Append(' ').Append(F(baseline)).Append(" Td (");
            content.Append(EscapeWinAnsi(item.Text));
            content.Append(") Tj ET\n");
            // The underline is the same rectangle the drawn printer window puts there.
            if (PrinterPageDrawing.TryGetUnderline(item, out double x, out double top, out double width, out double height))
            {
                AppendRectangle(content, page, x, top, width, height);
            }
        }

        // Draws a filled rectangle given from the top left of the page.
        private static void AppendRectangle(StringBuilder content, PrinterPage page, double x, double top, double width, double height)
        {
            double bottom = page.Height - top - height;
            content.Append(F(x)).Append(' ').Append(F(bottom)).Append(' ').Append(F(width)).Append(' ').Append(F(height)).Append(" re f\n");
        }

        // Builds a 1-bit image object from a bit image item. The item's rows are already packed
        // MSB-first with 1 = ink; /Decode [1 0] tells the reader a 1 is black.
        private static string BuildBitImageObject(PrinterPageItem item)
        {
            byte[] dots = item.Dots!;
            int rowBytes = (item.DotColumns + 7) / 8;
            int count = rowBytes * item.DotRows;
            StringBuilder hex = new StringBuilder(count * 2 + 1);
            for (int i = 0; i < count; i++)
            {
                hex.Append(dots[i].ToString("X2", CultureInfo.InvariantCulture));
            }
            hex.Append('>');
            return "<< /Type /XObject /Subtype /Image /Width " + item.DotColumns.ToString(CultureInfo.InvariantCulture) +
                   " /Height " + item.DotRows.ToString(CultureInfo.InvariantCulture) +
                   " /BitsPerComponent 1 /ColorSpace /DeviceGray /Decode [1 0] /Filter /ASCIIHexDecode /Length " +
                   hex.Length.ToString(CultureInfo.InvariantCulture) + " >>\nstream\n" + hex.ToString() + "\nendstream";
        }

        // Format a double for the PDF content stream (invariant, no exponent).
        private static string F(double v)
        {
            return v.ToString("0.###", CultureInfo.InvariantCulture);
        }

        private static string BuildContentStream(IReadOnlyList<string> lines)
        {
            StringBuilder sb = new StringBuilder();
            sb.Append("BT\n");
            sb.Append($"/F1 {FontSize} Tf\n");
            sb.Append($"{Margin} {PageHeight - Margin} Td\n");
            sb.Append($"{Leading} TL\n");
            for (int i = 0; i < lines.Count; i++)
            {
                sb.Append('(');
                sb.Append(Escape(lines[i]));
                sb.Append(") Tj T*\n");
            }
            sb.Append("ET");
            return sb.ToString();
        }

        // Escape the PDF string delimiters, for a font in WinAnsiEncoding: the characters 0xA0-0xFF
        // are the same in WinAnsi and Latin-1, so they go out as octal escapes and the file stays
        // ASCII; anything else outside 0x20-0x7E (for example the peseta sign) becomes a space.
        private static string EscapeWinAnsi(string text)
        {
            StringBuilder sb = new StringBuilder(text.Length);
            for (int i = 0; i < text.Length; i++)
            {
                char c = text[i];
                if (c == '(' || c == ')' || c == '\\')
                {
                    sb.Append('\\');
                    sb.Append(c);
                }
                else if (c >= 0x20 && c < 0x7F)
                {
                    sb.Append(c);
                }
                else if (c >= 0xA0 && c <= 0xFF)
                {
                    sb.Append('\\');
                    sb.Append(Convert.ToString((int)c, 8).PadLeft(3, '0'));
                }
                else
                {
                    sb.Append(' ');
                }
            }
            return sb.ToString();
        }

        // Escape the PDF string delimiters.
        private static string Escape(string text)
        {
            StringBuilder sb = new StringBuilder(text.Length);
            for (int i = 0; i < text.Length; i++)
            {
                char c = text[i];
                if (c == '(' || c == ')' || c == '\\')
                {
                    sb.Append('\\');
                }
                sb.Append(c >= 0x20 && c < 0x7F ? c : ' ');
            }
            return sb.ToString();
        }
    }
}
