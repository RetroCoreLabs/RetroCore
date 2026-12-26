//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Abstractions.Machines
{
    /// <summary>
    /// A machine whose ROM cannot be installed by its constructor and must be loaded from disk
    /// after it exists.
    /// </summary>
    /// <remarks>
    /// <para>Most machines resolve their ROMs during construction through
    /// <c>[MachineRom]</c> + <c>RomManager</c>. A few cannot: the Mac IIci installs its ROM through
    /// a bus trigger that has to be built first, so the bytes arrive afterwards and the CPU's reset
    /// vector only resolves into the ROM mirror once they have.</para>
    ///
    /// <para>Without a shared contract for that, each host had to know which machines needed the
    /// extra step — and only one ever did. The Mac IIci worked in the SDL demo, which had a
    /// hand-written attach hook for it, and showed a black window in every other front end, where
    /// it attached with an empty ROM region and the 68030 ran garbage from a zeroed bus. Declaring
    /// the need here lets the shared attach path do it for any machine, and stops the next such
    /// machine repeating the same silent failure.</para>
    ///
    /// <para>A host calls <see cref="TryLoadRomFromDirectory"/> once, straight after construction,
    /// and resets the machine when it returns <see langword="true"/>.</para>
    /// </remarks>
    public interface IDeferredRomMachine
    {
        /// <summary>
        /// Whether the ROM has already been installed.
        /// </summary>
        /// <value><see langword="true"/> once bytes are in place.</value>
        /// <remarks>
        /// Hosts must check this before loading: a startup path may already have supplied the ROM,
        /// and the loaders are typically not safe to run twice.
        /// </remarks>
        bool IsRomLoaded { get; }

        /// <summary>
        /// Locate and install this machine's ROM from a filesystem root.
        /// </summary>
        /// <param name="romsRoot">
        /// The machine's home directory. The implementation appends its own firmware subfolder
        /// (from <see cref="MediaDirectoryAttribute"/>) and searches there.
        /// </param>
        /// <returns><see langword="true"/> when a usable ROM was found and installed.</returns>
        bool TryLoadRomFromDirectory(string romsRoot);
    }
}
