//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;
using RetroCore.Testing;

namespace RetroCore.Machines.C128.Tests
{
    /// <summary>GET# and INPUT# on the C128, from the built-in drives and a PC folder.</summary>
    [TestFixture]
    public sealed class C128BasicFileReadTests : BasicFileReadTests<C128Machine>
    {
        /// <inheritdoc/>
        /// <remarks>The RAM at $1300-$1BFF, below the BASIC program, which the ROMs leave to programs.</remarks>
        protected override int Buffer => 0x1300;

        /// <inheritdoc/>
        protected override C128Machine BuildMachine()
        {
            C128Machine machine = C128TestSupport.BuildBootMachine();
            machine.Cpu.TurboMode = true;
            return machine;
        }

        /// <inheritdoc/>
        protected override byte Peek(C128Machine machine, int address) => machine.Peek((uint)address);

        /// <inheritdoc/>
        protected override bool Mount(C128Machine machine, string path) => machine.MountDrive(0, path);
    }
}
