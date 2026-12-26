# Plan — first-class memory mirroring in MachineBuilder, applied to Mac IIci

## Why
MAME models incomplete address decoding with `.mirror(mask)` (don't-care address
bits → a device/RAM appears at many addresses). Our Mac IIci needs this for:
- **I/O** — every IIci I/O device is mirrored by `0x00F00000` (VIA/SCC/SCSI/ASC/IWM/RBV
  appear at `0x500xxxxx` AND `0x50Fxxxxx`). Today we do this with **post-`Build()` raw
  `bus.AttachMirroredMemoryDevice(...)` calls** (MacIIciMachine.cs ~707-724), bypassing the
  fluent `MachineBuilder`.
- **RAM** — the IIci RAM banking is currently faked with a **dual-window hack** (Bank B at
  both `0x00400000` contiguous AND `0x04000000`). The post-POST boot stall traces to a
  Memory-Manager walk dereferencing a 24-bit-masked (`Lo3Bytes 0x031A`) pointer that our
  RAM doesn't mirror the way the real machine does. MAME installs RAM **contiguous
  `0..ramsize-1` only** and fills it with **0xFF** (`ram.cpp:127`); we zero-fill and
  triple-map.

So: expose mirroring in the fluent builder, then re-express the IIci memory map cleanly
(I/O mirror + correct RAM), and verify it unblocks the heap-walk stall.

## What already exists (no need to build)
- `SystemBus.AttachMirroredMemoryDevice(IMemoryDevice, uint mirrorMask)` → installs a
  `MirrorDecoder` (slow path / `MemoryMapper`). MAME-semantics mirror mask.
- `MirrorDecoder` (`SystemBus/src/MirrorDecoder.cs`) — `ToCanonical(addr) = (addr & ~mask) |
  (innerStart & mask)`; `StartAddress = innerStart & ~mask`, `EndAddress = innerEnd | mask`.
- `FastMemoryRange.AddressMask` — fast-path WRAP mirror (backing array smaller than region).
- `MemoryBase._mirrorStartAddress/_mirrorEndAddress/EnableMirrorAddress` — per-device mirror
  region (currently used by some chips).
- `MachineBuilder.TrackFastMemory(start,end,data,isReadOnly,name)` — fast-path RAM/ROM.

## The gap
`MemoryBuilder.Ram(...)`, `.Device(...)`, `.Chip<T>(...)`, `ROMBuilder` accept **no mirror
mask**. There is no fluent way to say "this region is mirrored by mask M".

## Plan

### Phase 1 — Fluent mirror API (SystemBus package; additive, no breakage) — ✅ DONE (commits 68e9825a3, 7ae536bf6)
Implemented `.Device(...).Mirror(mask)` + `ChipBuilder.Mirror(mask)` (MAME `map(...).mirror(mask)`
via the existing `MirrorDecoder`); `MachineBuilder.ApplyMirrorToLast` re-installs the last device
wrapped, with a clear throw if `.Mirror()` doesn't follow a `Device()/Chip()`. RAM mirroring stays
the fast-path wrap (region > backing array). 5 new tests in `MachineBuilderMirrorTests`; SystemBus
55/55; MacIIci 40/40 unaffected; strict XML docs, 0 warnings.

Original Phase 1 detail (for reference):
1. Add a fluent **`.Mirror(uint mirrorMask)`** that applies to the *just-declared* item.
   Cleanest shape: have `Ram`/`Device`/`Chip`/`ROM` return builders that expose
   `.Mirror(mask)`, e.g.:
   - `MemoryBuilder.Device(device, name)` already returns `MemoryBuilder`; change to return a
     small `DeviceBuilder` with `.Mirror(mask)` + `.Memory()` continuation (mirror-aware).
   - `ChipBuilder<T>` (already returned by `.Chip`) gains `.Mirror(mask)`.
   - Add `RamBuilder` returned by `.Ram(...)` with `.Mirror(mask)` + `.Memory()` continuation.
   Each `.Mirror(mask)` records the mask against the pending region so `Build()` installs it
   via `MirrorDecoder` (slow path) instead of a bare device, or sets the fast-path
   `AddressMask` for wrap-mirror RAM.
2. **Decide fast-path vs slow-path for mirrored RAM.** MAME-style sparse mirror needs
   `MirrorDecoder` (slow path). Wrap mirror (smaller array) is fast-path `AddressMask`.
   - Add `MachineBuilder.TrackFastMemory(..., uint mirrorMask)` overload that records the
     mask so the fast-path range mirrors (`AddressMask`), for the common contiguous-wrap case.
   - For sparse masks on RAM, fall back to installing the RAM as an `IMemoryDevice` behind a
     `MirrorDecoder` (slow path) — document the perf trade-off.
3. Unit tests in `SystemBus.Tests`: a RAM/device declared with `.Mirror(M)` is readable at
   `base` and `base | M`; non-mirror bits still select the region; writes alias correctly.

### Phase 2 — Re-express the Mac IIci memory map through the builder
**RAM part — ✅ DONE (2026-06-10).** Dropped the `0x04000000` Bank-B window entirely; RAM is now ONE
contiguous block `0x00000000..ramTop-1` (Bank A array then Bank B array contiguously above it, the
`RAM-BankB-contig` attach). `RamBankBStart` constant removed. `Reset()` fills RAM with `0xFF`
(`Array.Fill(_ram, 0xFF)` + Bank B) matching MAME `ram.cpp:127`. **RESULT:** the post-POST
Memory-Manager heap-walk bus-error loop at `ROM+0xDB50` is GONE — `RealRom_Boot_CaptureBusErrorProbeAddresses`
reports `0xDB50` hits = 0 (was ~1.15M); the corrupt heap-link `0x06DB6DB6` (RAM-test pattern deref'd
past RAM) no longer occurs because RAM is contiguous. Suite 40/40 green, no regression. **NEW STALL
(next, separate issue):** boot runs ~48M instructions then HALTS at PC `0x00000030` (Boot_AttemptBoot
not yet reached) — a downstream fault to chase, not a mirroring problem.

**I/O-mirror part — ✅ DONE (2026-06-10).** Moved the post-`Build()`
`bus.AttachMirroredMemoryDevice(...)` block into the fluent `.Device(...).Mirror(0x00F00000)` chain
(VIA1, VIA1-Alt, SCC, ASC, SCSI, both SCSI-DRQ windows, RBV, SWIM1). The memory map is now fully
builder-expressed (no raw post-Build bus mutation). Behavior-neutral: suite 40/40 green, boot
unchanged (the `.Device().Mirror()` path installs the same `MirrorDecoder`, proven by
`MachineBuilderMirrorTests`).

4. Move the I/O mirroring into the fluent chain: declare VIA1/SCC/SCSI/ASC/IWM/RBV with
   `.Mirror(0x00F00000)` (and the extra VIA1 `+0x40000` alias) inside `MachineBuilder`,
   deleting the post-`Build()` `bus.AttachMirroredMemoryDevice(...)` block (lines ~707-724).
   Keep the open-bus-`0x00`-except-NuBus unmapped policy.
5. **Fix the RAM model to match MAME:**
   - Present RAM **contiguous `0x00000000..ramTop-1`** (Bank A array then Bank B array), no
     `0x04000000` window (the agent audit showed nothing reads it — framebuffer uses Bank A
     only). Drop `RamBankBStart`/the `RAM-BankB` attach.
   - **Fill RAM with `0xFF`** at construction (match MAME `ram.cpp:127`), via the new
     mirror/fill plumbing or an explicit `Array.Fill`.
   - If the IIci genuinely needs RAM to appear in the **24-bit address space** (the heap walk
     masks pointers with `Lo3Bytes 0x00FFFFFF`), express that as a RAM `.Mirror(...)` so RAM
     `0..ramTop` also decodes under 24-bit addressing — this is the candidate root of the
     heap-walk garbage deref and the thing to verify against MAME's 24-bit behaviour.
6. Keep `MachineBuilder` the single source of truth (per `feedback_use_machinebuilder_for_all_machines`);
   no raw post-Build bus mutation for memory/IO.

### Phase 3 — Verify
7. Re-run boot instruments: `RealRom_Boot_CaptureBusErrorProbeAddresses` (the heap-link
   `0x06DB6DB6` fault must clear), `RealRom_Boot_ProgressPastPOST`, `RealRom_Boot_ReachesOsBoot_2MB`,
   and the full MacIIci suite (must stay 40/40, incl. the classifier regression + framebuffer
   test). Confirm `MemTop(0x108)`/`TheZone(0x0DD0)` get real values (not RAM-test patterns).
8. Cross-check the other Mac-family machines (SE/30 etc., if present) compile/behave — the
   builder change is additive so existing callers are unaffected.

## Open questions to resolve while implementing
- Does the IIci heap stall need (a) contiguous RAM, (b) `0xFF` fill, (c) a 24-bit RAM mirror,
  or some combination? Phase 3 step 7 isolates which, by toggling one at a time.
- Is the NuBus bus-error (vs MAME's open-bus `0`) on the empty-slot probe also a divergence to
  fix? (Separate from mirroring; tracked in MAME_TestManager_Divergence_Investigation.md.)

## Risk / sequencing
Phase 1 is additive and unit-tested in isolation — low risk. Phase 2 changes the IIci memory
map; gate it behind the green suite + the boot instruments. Do RAM changes (5) one toggle at a
time so we attribute any boot progress to the right cause.
