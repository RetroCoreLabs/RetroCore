//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;
using RetroCore.Testing;

namespace RetroCore.Machines.C64.Tests
{
    /// <summary>GET# and INPUT# on the C64, from the built-in drives and a PC folder.</summary>
    [TestFixture]
    public sealed class C64BasicFileReadTests : BasicFileReadTests<C64Machine>
    {
        /// <inheritdoc/>
        /// <remarks>The 4 KB of RAM from $C000 that BASIC does not use.</remarks>
        protected override int Buffer => 0xC000;

        /// <inheritdoc/>
        protected override C64Machine BuildMachine()
        {
            C64Machine machine = C64TestSupport.BuildBootMachine();
            machine.Cpu.TurboMode = true;
            return machine;
        }

        /// <inheritdoc/>
        protected override byte Peek(C64Machine machine, int address) => machine.Peek((uint)address);

        /// <inheritdoc/>
        protected override bool Mount(C64Machine machine, string path) => machine.MountDrive(0, path);
    }
}
