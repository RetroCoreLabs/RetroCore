//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

namespace RetroCore.Abstractions.Persistence
{
    /// <summary>
    /// Implemented by any chip or device that holds <b>battery-backed non-volatile memory</b> whose
    /// contents must survive across emulator runs — for example the Macintosh PRAM (Apple RTC), the
    /// Sun / Mostek 48T0x NVRAM + IDPROM, or a PC CMOS.
    /// </summary>
    /// <remarks>
    /// <para>
    /// On real hardware this memory is kept alive by a coin cell, so the guest's settings (sound
    /// volume, clock, network/AppleTalk config, boot device, ...) persist when the machine is powered
    /// off. In the emulator the equivalent of that coin cell is a file in the machine's home folder.
    /// </para>
    /// <para>
    /// A machine registers each of its non-volatile regions with the framework (see
    /// <c>MachineBase.RegisterNonVolatileMemory</c>). The framework then transparently:
    /// </para>
    /// <list type="bullet">
    ///   <item>
    ///     <description>
    ///     restores the contents from <c>&lt;machine-home&gt;/Nvram/&lt;NvramId&gt;.bin</c> when the
    ///     machine is created (via <see cref="LoadNvramSnapshot"/>), and
    ///     </description>
    ///   </item>
    ///   <item>
    ///     <description>
    ///     writes the contents back to that file when the machine is stopped / detached, or
    ///     periodically while <see cref="NvramDirty"/> is set (via <see cref="GetNvramSnapshot"/>).
    ///     </description>
    ///   </item>
    /// </list>
    /// <para>
    /// The framework always snapshots the whole region when it saves, so an implementation does NOT
    /// have to track per-byte changes for correctness. <see cref="NvramDirty"/> is purely an
    /// optimisation hint that lets the framework skip writing an unchanged file.
    /// </para>
    /// </remarks>
    public interface IBatteryBackedMemory
    {
        /// <summary>
        /// Stable, filesystem-safe identifier used as the persistence filename stem (for example
        /// <c>"pram"</c>, <c>"nvram"</c>, <c>"cmos"</c>). Must be unique within a single machine when
        /// that machine has more than one non-volatile region.
        /// </summary>
        string NvramId { get; }

        /// <summary>
        /// Size of the non-volatile region in bytes. The framework uses this to validate the length
        /// of a snapshot loaded from disk.
        /// </summary>
        int NvramSize { get; }

        /// <summary>
        /// True when the contents have changed since the region was constructed or since the last
        /// <see cref="ClearNvramDirty"/>. A guest write sets this; <see cref="LoadNvramSnapshot"/>
        /// must NOT. The framework reads this to decide whether the on-disk copy needs rewriting.
        /// </summary>
        bool NvramDirty { get; }

        /// <summary>
        /// Copy the current non-volatile contents into a freshly allocated array, for saving.
        /// </summary>
        /// <returns>
        /// A new array of length <see cref="NvramSize"/> holding the current contents.
        /// </returns>
        byte[] GetNvramSnapshot();

        /// <summary>
        /// Restore the non-volatile contents from a previously saved snapshot.
        /// </summary>
        /// <remarks>
        /// Implementations copy at most <see cref="NvramSize"/> bytes and MUST NOT raise
        /// <see cref="NvramDirty"/> — restoring the coin-cell state is not a guest write.
        /// </remarks>
        /// <param name="data">The saved snapshot (may be shorter or longer than the region).</param>
        void LoadNvramSnapshot(ReadOnlySpan<byte> data);

        /// <summary>
        /// Clear the dirty flag once the framework has successfully persisted the contents.
        /// </summary>
        void ClearNvramDirty();

        /// <summary>
        /// Clears, in a saved image of this region, the bits the chip changes by itself while it
        /// runs: a clock's time of day and date, and status bits such as "update in progress".
        /// What is left are the settings a user or a program chose (BIOS setup values, alarms,
        /// the clock's rate and format bits).
        /// </summary>
        /// <remarks>
        /// A host uses this to tell whether saved settings differ from the running ones: a
        /// battery-backed clock writes a new second into its own memory every second, so two
        /// images taken a second apart always differ, although nothing a user set has changed
        /// (found 2026-11-22: the settings window of a PC/AT always said the setup had unsaved
        /// changes). The default clears nothing, right for a memory without a clock.
        /// </remarks>
        /// <param name="image">A saved image of this region (the length it was saved with).</param>
        void ClearClockBits(System.Span<byte> image)
        {
        }
    }
}
