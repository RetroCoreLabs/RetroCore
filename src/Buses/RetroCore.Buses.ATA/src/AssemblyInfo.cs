//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// Buses.ATA exposes its internal transfer surface (AtaDevice register / data
// hooks) to the test fixtures and to the concrete Devices.ATA drives so the
// task-file and PIO behaviour can be exercised without widening the public API.
//

using System.Runtime.CompilerServices;

[assembly: InternalsVisibleTo("RetroCore.Buses.ATA.Tests")]
[assembly: InternalsVisibleTo("RetroCore.Devices.ATA")]
[assembly: InternalsVisibleTo("RetroCore.Devices.ATA.Tests")]
