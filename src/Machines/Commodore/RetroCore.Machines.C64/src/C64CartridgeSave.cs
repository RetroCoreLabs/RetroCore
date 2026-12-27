//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Machines.C64.Cartridges;

namespace RetroCore.Machines.C64
{
    /// <summary>
    /// Keeps what a program writes into the flash memory of a cartridge. It goes into a copy beside the .crt
    /// file: game.crt gets game.saved.crt. The file itself never changes.
    /// </summary>
    /// <remarks>
    /// The copy is a whole .crt file and is used in place of the original as soon as it is there. Taking
    /// it away gives the original back.
    /// </remarks>
    internal sealed class C64CartridgeSave
    {
        private const string Ending = ".saved.crt";

        // A program writes many bytes after each other. The file is written when it has left the memory
        // alone for this long, in nanoseconds of the machine's time.
        private const long QuietTime = 1_000_000_000;

        private readonly C64CartridgeBoard _board;
        private readonly string _path;
        private long _saved;
        private long _seen;
        private long _seenAt;

        /// <summary>Starts watching a cartridge.</summary>
        /// <param name="board">The cartridge.</param>
        /// <param name="path">The file to save into, from <see cref="PathFor"/>.</param>
        internal C64CartridgeSave(C64CartridgeBoard board, string path)
        {
            _board = board;
            _path = path;
        }

        /// <summary>Gets what became of the last save, for the host, or <see langword="null"/> when nothing was written.</summary>
        internal string? Outcome { get; private set; }

        /// <summary>Gives the name of the copy that belongs to a .crt file.</summary>
        /// <param name="crtPath">The .crt file; a copy is its own copy.</param>
        /// <returns>The path of the copy.</returns>
        internal static string PathFor(string crtPath)
        {
            return crtPath.EndsWith(Ending, StringComparison.OrdinalIgnoreCase) ? crtPath : Path.ChangeExtension(crtPath, null) + Ending;
        }

        /// <summary>Saves when something was written and the program has left it alone for a while.</summary>
        /// <param name="now">The machine's time in nanoseconds.</param>
        internal void SaveWhenQuiet(long now)
        {
            long changes = _board.LastingChanges;
            if (changes != _seen)
            {
                _seen = changes;
                _seenAt = now;
            }
            else if (changes != _saved && now - _seenAt >= QuietTime)
            {
                Save();
            }
        }

        /// <summary>Saves now if anything was written since the last time.</summary>
        internal void Save()
        {
            long changes = _board.LastingChanges;
            byte[]? file = changes == _saved ? null : _board.MakeFile();
            if (file == null)
            {
                return;
            }
            _saved = changes;   // also after a failure: the next change tries again, not every moment
            string half = _path + ".part";
            try
            {
                // Through a second name, so that a stop halfway leaves the old copy whole.
                File.WriteAllBytes(half, file);
                File.Move(half, _path, overwrite: true);
                Outcome = "saved in " + _path;
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
            {
                Outcome = "NOT saved: " + e.Message;
            }
        }
    }
}
