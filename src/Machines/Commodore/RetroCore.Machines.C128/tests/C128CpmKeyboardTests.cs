//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;

using RetroCore.Abstractions.Input;
using RetroCore.Machines.Base;

namespace RetroCore.Machines.C128.Tests
{
    /// <summary>
    /// Letters under CP/M 3.0: a key gives a small letter and SHIFT a capital, the other way round from
    /// the BASIC screen. Queued text has to come out as it was written.
    /// </summary>
    [TestFixture]
    public sealed class C128CpmKeyboardTests
    {
        [Test]
        [Explicit("Starts CP/M: about 25 seconds of machine time. Needs the C128 and 1571 ROMs and the disk cpm.turbo-pascal.d64 in the data folder.")]
        public void QueuedLetters_ComeAsWritten_LikePressedKeys()
        {
            string disk = Path.Combine(Path.GetTempPath(), "rc-c128-keys-" + Guid.NewGuid().ToString("N") + ".d64");
            File.Copy(C128CpmConsole.FindDisk(), disk);
            File.SetAttributes(disk, FileAttributes.Normal);
            try
            {
                using C128Machine c128 = C128CpmConsole.Start(disk);
                IInputMachine keyboard = c128;

                C128CpmConsole.Press(c128, HostKey.Q, 1);
                keyboard.KeyDown(HostKey.LeftShift);
                C128CpmConsole.Run(c128, 0.05);
                C128CpmConsole.Press(c128, HostKey.Q, 1);
                keyboard.KeyUp(HostKey.LeftShift);
                C128CpmConsole.Run(c128, 0.05);
                C128CpmConsole.WaitFor(c128, "A>qQ", 1);

                const string text = " AbCdEfGhIjKlMnOpQrStUvWxYz aBcDeFgHiJkLmNoPqRsTuVwXyZ AAaaZZ";
                C128CpmConsole.Type(c128, text);
                C128CpmConsole.WaitFor(c128, "A>qQ" + text, 1);
            }
            finally
            {
                File.Delete(disk);
            }
        }
    }
}
