//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Machines.PCXT
{
    /// <summary>
    /// Selects how the PC/XT services hard-disk INT 13h so the
    /// machine can boot an OS from its hard disk. GLaBIOS ships no fixed-disk
    /// INT 13h handler, so one of these strategies must provide it. Chosen with
    /// the <c>--hdd-bios=hle|rom</c> command-line switch (default
    /// <see cref="Hle"/>). See <c>docs/xt-hdd-boot-analysis.md</c>.
    /// </summary>
    public enum HddBiosMode
    {
        /// <summary>
        /// High-level emulation (the default): a synthetic option ROM tells the
        /// BIOS a fixed disk exists (sets BDA 40:75h), and a CPU software-INT
        /// trap on vector 0x13 routes every <c>DL &gt;= 0x80</c> call to a C#
        /// INT 13h servicer backed by the XT-IDE images. No external ROM needed.
        /// </summary>
        Hle = 0,

        /// <summary>
        /// Authentic option ROM: a user-supplied XT-IDE Universal BIOS option ROM
        /// (resolved via the <c>xtide</c> ROM slot) is installed in the adapter
        /// window and drives the real XT-IDE controller at port 0x300. No C# INT
        /// 13h trap is wired. Requires a correctly-configured XUB built for port
        /// 0x300; unverified without one.
        /// </summary>
        Rom = 1,
    }
}
