//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// Devices.SCSI is the Phase 2 sibling to Buses.SCSI: target-side device
// classes (configurable HDD, floppy, CD-ROM, tape) that subclass
// SCSIFullDevice from Buses.SCSI. The tests assembly needs visibility of
// the internal helpers exposed by Buses.SCSI (ByteStore, HdInfo internals,
// MainStore, State) — that visibility is granted in Buses.SCSI's own
// AssemblyInfo.cs.
//

using System.Runtime.CompilerServices;

[assembly: InternalsVisibleTo("RetroCore.Devices.SCSI.Tests")]
