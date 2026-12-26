//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;
using System.Threading;
using RetroCore.Hosting.Machines.Config;
using NUnit.Framework;

namespace RetroCore.Hosting.Machines.Tests
{
    /// <summary>
    /// A folder whose file is still held (as the virus scanner holds a file just written) is moved
    /// once it is let go, within the wait; held past the wait, the original error comes through.
    /// </summary>
    [TestFixture]
    [Platform("Win")]
    public sealed class FolderMoveTests
    {
        private string _temp = string.Empty;

        [SetUp]
        public void SetUp()
        {
            _temp = Path.Combine(Path.GetTempPath(), "FolderMoveTests-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Path.Combine(_temp, "from"));
            File.WriteAllText(Path.Combine(_temp, "from", "disk.img"), "data");
        }

        [TearDown]
        public void TearDown()
        {
            if (Directory.Exists(_temp)) Directory.Delete(_temp, recursive: true);
        }

        [Test]
        public void A_held_file_let_go_within_the_wait_lets_the_folder_move()
        {
            string from = Path.Combine(_temp, "from");
            string to = Path.Combine(_temp, "to");
            FileStream held = HoldFresh(Path.Combine(from, "disk.img"));

            // Without the wait the move is refused: this proves the file really blocks it.
            Assert.Catch<Exception>(() => Directory.Move(from, to));

            using Timer letGo = new Timer(_ => held.Dispose(), null, 200, Timeout.Infinite);
            FolderMove.Move(from, to);

            Assert.That(File.Exists(Path.Combine(to, "disk.img")), Is.True);
            Assert.That(Directory.Exists(from), Is.False);
        }

        [Test]
        public void A_file_held_past_the_wait_gives_the_original_error()
        {
            string from = Path.Combine(_temp, "from");
            using FileStream held = HoldFresh(Path.Combine(from, "disk.img"));

            Assert.Catch<Exception>(() => FolderMove.Move(from, Path.Combine(_temp, "to")));
            Assert.That(Directory.Exists(from), Is.True);
        }

        // Opens the file just written by SetUp with no sharing. The virus scanner may still hold the
        // brand-new file for a moment (sharing violation 32 or lock violation 33): try again every
        // 20 ms for up to 2 s, then pass the error on.
        private static FileStream HoldFresh(string path)
        {
            DateTime until = DateTime.UtcNow.AddSeconds(2);
            while (true)
            {
                try
                {
                    return new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None);
                }
                catch (IOException e) when (((e.HResult & 0xFFFF) == 32 || (e.HResult & 0xFFFF) == 33) && DateTime.UtcNow < until)
                {
                    Thread.Sleep(20);
                }
            }
        }
    }
}
