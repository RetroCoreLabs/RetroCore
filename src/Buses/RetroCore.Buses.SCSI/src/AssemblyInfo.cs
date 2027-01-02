//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// Buses.SCSI exposes internal helpers (SenseDetails, TargetStep, ByteStore) to its
// test fixtures so the byte-level packing and FIFO behaviour can be asserted
// without widening the public API surface.
//

using System.Runtime.CompilerServices;

[assembly: InternalsVisibleTo("RetroCore.Buses.SCSI.Tests")]
[assembly: InternalsVisibleTo("RetroCore.Devices.SCSI")]
[assembly: InternalsVisibleTo("RetroCore.Devices.SCSI.Tests")]
[assembly: InternalsVisibleTo("RetroCore.Chips.Ncr")]
[assembly: InternalsVisibleTo("RetroCore.Chips.Ncr.Tests")]
[assembly: InternalsVisibleTo("RetroCore.Chips.Sun")]
[assembly: InternalsVisibleTo("RetroCore.Chips.Sun.Tests")]
[assembly: InternalsVisibleTo("RetroCore.Chips.WesternDigital")]
[assembly: InternalsVisibleTo("RetroCore.Chips.WesternDigital.Tests")]
[assembly: InternalsVisibleTo("RetroCore.Buses.NDBus")]
