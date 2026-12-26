//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Runtime.CompilerServices;

// Expose internal pipeline helpers (CalculateAbsoluteAddress, fetch, store, Push,
// Pop, Push16, Pop16) to the test assembly so pipeline regression tests can call
// them directly without promoting them to public API. External consumers go
// through the ExecuteOne path and never touch these helpers directly.
[assembly: InternalsVisibleTo("RetroCore.CPU.MOS6502.Tests")]
