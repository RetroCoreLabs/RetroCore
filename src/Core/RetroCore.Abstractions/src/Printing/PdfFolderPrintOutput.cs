//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace RetroCore.Abstractions.Printing
{
    /// <summary>
    /// A print output that writes every print job as its own PDF file in a folder, named
    /// <c>machine-printer-NNNN.pdf</c> with the number counting up.
    /// </summary>
    /// <remarks>
    /// <para><b>Names.</b> The machine's id and the printer port's id, with every character that is not
    /// a letter, a digit, a dash or an underscore turned into a dash, then a dash and the job's
    /// number with at least four digits: <c>pcat486-parallel1-0001.pdf</c>. The number is
    /// one more than the highest number already in the folder for the same machine and printer, so
    /// it goes on counting after a restart and never writes over a file.</para>
    /// <para><b>Pages.</b> All the pages the printer model finished in the job, written with
    /// <see cref="PrinterPdf.Build(IReadOnlyList{PrinterPage})"/>. A job that finished no page (only
    /// control codes) writes no file.</para>
    /// <para>The folder is made when it does not exist.</para>
    /// </remarks>
    public sealed class PdfFolderPrintOutput : IPrintOutput
    {
        // ── Fields ──

        private readonly List<PrinterPage> _pages = new List<PrinterPage>();

        // ── Constants ──

        /// <summary>
        /// The folder a machine's PDF files go to when nothing else is set, inside the machine's
        /// folder.
        /// </summary>
        public const string DefaultFolderName = "Printouts";

        // ── Constructors ──

        /// <summary>
        /// Builds the output.
        /// </summary>
        /// <param name="folder">
        /// The folder the files go to (a full path).
        /// </param>
        /// <exception cref="ArgumentException">
        /// Thrown when <paramref name="folder"/> is empty.
        /// </exception>
        public PdfFolderPrintOutput(string folder)
        {
            if (string.IsNullOrWhiteSpace(folder)) throw new ArgumentException("A PDF folder needs a path.", nameof(folder));
            Folder = folder;
        }

        // ── Properties ──

        /// <summary>
        /// Gets the folder the files go to.
        /// </summary>
        public string Folder { get; }

        /// <summary>
        /// Gets the last file written, or null when none was.
        /// </summary>
        public string? LastFile { get; private set; }

        /// <inheritdoc/>
        public string Description => "PDF folder " + Folder;

        // ── Public methods ──

        /// <summary>
        /// Builds the start of a file name: the machine and printer names with every character
        /// other than a letter, a digit, a dash or an underscore turned into a dash.
        /// </summary>
        /// <param name="machineName">
        /// The machine's id.
        /// </param>
        /// <param name="printerName">
        /// The printer's name.
        /// </param>
        /// <returns>
        /// The start of the name, without the number (for example <c>pcat486-parallel1</c>).
        /// </returns>
        public static string FilePrefix(string machineName, string printerName)
        {
            StringBuilder sb = new StringBuilder();
            AppendSafe(sb, string.IsNullOrEmpty(machineName) ? "machine" : machineName);
            sb.Append('-');
            AppendSafe(sb, string.IsNullOrEmpty(printerName) ? "printer" : printerName);
            return sb.ToString();
        }

        /// <summary>
        /// Gets the number the next file in a folder gets: one more than the highest number already
        /// there for the same name start, or 1.
        /// </summary>
        /// <param name="folder">
        /// The folder; one that does not exist holds no files.
        /// </param>
        /// <param name="prefix">
        /// The start of the name (<see cref="FilePrefix"/>).
        /// </param>
        /// <returns>
        /// The number.
        /// </returns>
        public static int NextNumber(string folder, string prefix)
        {
            if (!Directory.Exists(folder))
            {
                return 1;
            }
            string[] files = Directory.GetFiles(folder, prefix + "-*.pdf");
            int highest = 0;
            for (int i = 0; i < files.Length; i++)
            {
                string name = System.IO.Path.GetFileNameWithoutExtension(files[i]);
                if (name.Length <= prefix.Length + 1 || !name.StartsWith(prefix + "-", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }
                string digits = name.Substring(prefix.Length + 1);
                if (!AllDigits(digits))
                {
                    // A different printer whose name only starts the same ("printer-1" and
                    // "printer-1-old"), or a file someone named by hand.
                    continue;
                }
                if (int.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out int number) && number > highest)
                {
                    highest = number;
                }
            }
            return highest + 1;
        }

        /// <inheritdoc/>
        public void JobStarted(PrintJob job)
        {
            _pages.Clear();
        }

        /// <inheritdoc/>
        public void ByteReceived(byte value)
        {
            // The PDF is made of pages, not bytes.
        }

        /// <inheritdoc/>
        public void PageDone(PrinterPage page)
        {
            _pages.Add(page);
        }

        /// <inheritdoc/>
        /// <exception cref="IOException">
        /// Thrown when the file cannot be written.
        /// </exception>
        public void JobDone(PrintJob job)
        {
            if (_pages.Count == 0)
            {
                return;
            }
            byte[] pdf = PrinterPdf.Build(_pages);
            _pages.Clear();
            Directory.CreateDirectory(Folder);
            string prefix = FilePrefix(job.MachineName, job.PrinterName);
            int number = NextNumber(Folder, prefix);
            string path = System.IO.Path.Combine(Folder, prefix + "-" + number.ToString("D4", CultureInfo.InvariantCulture) + ".pdf");
            // CreateNew: never write over a file, even one made between the scan and now.
            using (FileStream file = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.Read))
            {
                file.Write(pdf, 0, pdf.Length);
            }
            LastFile = path;
        }

        // ── Private methods ──

        // Appends a name with the characters a file name should not have turned into dashes,
        // never two dashes in a row and none at the ends.
        private static void AppendSafe(StringBuilder sb, string name)
        {
            int start = sb.Length;
            for (int i = 0; i < name.Length; i++)
            {
                char c = name[i];
                bool keep = (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9') || c == '_';
                if (keep)
                {
                    sb.Append(c);
                }
                else if (sb.Length > start && sb[sb.Length - 1] != '-')
                {
                    sb.Append('-');
                }
            }
            while (sb.Length > start && sb[sb.Length - 1] == '-')
            {
                sb.Length--;
            }
            if (sb.Length == start)
            {
                sb.Append('x');
            }
        }

        // True when the text is one or more of 0-9.
        private static bool AllDigits(string text)
        {
            if (text.Length == 0) return false;
            for (int i = 0; i < text.Length; i++)
            {
                if (text[i] < '0' || text[i] > '9') return false;
            }
            return true;
        }
    }
}
