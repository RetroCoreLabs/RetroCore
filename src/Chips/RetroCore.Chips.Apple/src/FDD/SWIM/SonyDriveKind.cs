//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Chips.Apple.FDD.SWIM
{
    /// <summary>
    /// Which Sony 3.5-inch drive hangs on the controller's drive port.
    /// </summary>
    /// <remarks>
    /// The two drives differ in what the Macintosh must do for them (Guide to the Macintosh
    /// Family Hardware, chapter 2, "Disk-speed control"; Inside Macintosh III, "The Disk
    /// Interface"):
    ///  - the 400K single-sided drive has no speed control of its own: the Macintosh's logic
    ///    reads the low byte of each sound-buffer word once per scan line and turns it into a
    ///    pulse train that powers the spindle motor, so the ROM sets the speed per track zone and
    ///    measures it back on TACH. Its SIDES sense reads 0.
    ///  - the 800K double-sided drive regulates its own speed per zone and ignores that pulse
    ///    train. Its SIDES sense reads 1.
    /// </remarks>
    public enum SonyDriveKind
    {
        /// <summary>
        /// The 800K double-sided drive (Macintosh 512Ke, Plus, SE, II family): speed set by the
        /// drive itself from the track, SIDES = 1.
        /// </summary>
        DoubleSided800K,

        /// <summary>
        /// The 400K single-sided drive (Macintosh 128K, 512K): speed set by the Macintosh through
        /// the disk-speed pulse train, SIDES = 0, one head.
        /// </summary>
        SingleSided400K,
    }
}
