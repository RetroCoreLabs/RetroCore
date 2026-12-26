//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;
using System.Text;

namespace RetroCore.Devices.S370.UnitRecord
{
    /// <summary>
    /// The paper of a line printer as a host text file (UTF-8).
    /// </summary>
    /// <remarks>
    /// The host file is the host's view of the paper, so its layout is a chosen convention:
    ///  - a printed line is its characters with trailing blanks removed.
    ///  - each line the carriage moves down writes LF; moving from the last line of a form to line
    ///    1 of the next writes FF instead.
    ///  - printing again on a line that already has text (a write without spacing, then another
    ///    write) writes CR first, so the second line overprints the first in a viewer that honours
    ///    CR.
    ///  - EBCDIC null (0x00) prints as a blank (GA24-3543-0 page 10: null and space are space
    ///    characters); other control codes appear as blanks (see <see cref="S370CodePage"/>).
    /// </remarks>
    public sealed class S370PrinterOutput : IDisposable
    {
        private readonly StringBuilder _text = new StringBuilder();
        private Stream? _stream;
        private bool _lineHasText;

        /// <summary>
        /// Gets or sets the code page for the translation to host text.
        /// </summary>
        public S370CodePage CodePage { get; set; } = S370CodePage.Default;

        /// <summary>
        /// Gets or sets a value indicating whether printed text is also kept in memory for
        /// <see cref="Text"/> (off by default, so a long run does not grow without end).
        /// </summary>
        public bool KeepText { get; set; }

        /// <summary>
        /// Gets everything printed since the last <see cref="ClearText"/>, as written to the host
        /// file.
        /// </summary>
        public string Text => _text.ToString();

        /// <summary>
        /// Gets or sets a TCP port the paper is also sent to (<see cref="S370PrinterSocket"/>), or
        /// null for none.
        /// </summary>
        public S370PrinterSocket? Socket { get; set; }

        /// <summary>
        /// Write the paper to a host file from now on (created or replaced).
        /// </summary>
        /// <param name="path">
        /// The host file.
        /// </param>
        public void Attach(string path)
        {
            ArgumentNullException.ThrowIfNull(path);
            Detach();
            _stream = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.Read);
        }

        /// <summary>
        /// Close the host file, if any.
        /// </summary>
        public void Detach()
        {
            _stream?.Dispose();
            _stream = null;
        }

        /// <summary>
        /// Close the host file.
        /// </summary>
        public void Dispose() => Detach();

        /// <summary>
        /// Forget the text kept in <see cref="Text"/>.
        /// </summary>
        public void ClearText() => _text.Clear();

        /// <summary>
        /// Print one line of EBCDIC at the current paper position.
        /// </summary>
        /// <param name="line">
        /// The print positions, position 1 first.
        /// </param>
        public void PrintLine(ReadOnlySpan<byte> line)
        {
            int end = line.Length;
            byte space = CodePage.Space;
            while (end > 0 && (line[end - 1] == space || line[end - 1] == 0x00))
            {
                end--;
            }

            var sb = new StringBuilder(end + 1);
            if (_lineHasText && end > 0)
            {
                sb.Append('\r');
            }

            for (int i = 0; i < end; i++)
            {
                byte b = line[i];
                sb.Append(b == 0x00 ? ' ' : CodePage.ToPrintable(b));
            }

            if (end > 0)
            {
                _lineHasText = true;
            }

            Emit(sb.ToString());
        }

        /// <summary>
        /// The carriage moved down one line.
        /// </summary>
        /// <param name="newForm">
        /// True when the move went to line 1 of the next form.
        /// </param>
        public void LineMoved(bool newForm)
        {
            _lineHasText = false;
            Emit(newForm ? "\f" : "\n");
        }

        /// <summary>
        /// Append text to the kept copy and the host file.
        /// </summary>
        /// <param name="s">
        /// The text.
        /// </param>
        private void Emit(string s)
        {
            if (s.Length == 0)
            {
                return;
            }

            if (KeepText)
            {
                _text.Append(s);
            }

            if (_stream != null)
            {
                byte[] bytes = Encoding.UTF8.GetBytes(s);
                _stream.Write(bytes, 0, bytes.Length);
                _stream.Flush();
            }

            Socket?.Send(s);
        }
    }
}
