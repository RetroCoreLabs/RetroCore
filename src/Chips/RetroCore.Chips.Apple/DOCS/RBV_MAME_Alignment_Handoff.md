# Handoff — Align the RBV (RAM-Based Video / pseudo-VIA) with MAME

**Owner needed:** an LLM to resolve the RBV pseudo-VIA register-read semantics and
make code + tests **consistent with MAME**, leaving the suite green.
**Date opened:** 2026-06-09.
**Scope:** `RetroCore.Chips.Apple` RBV only. This is a **correctness**
task, **not** a boot-fix (see §6 — the Mac IIci monitor stall is NOT caused by RBV).

---

## 1. The problem in one sentence

Two committed RBV unit tests are **red in HEAD** because a recent "align with MAME"
commit removed two pseudo-VIA read behaviours (Port-B `vMode32` bit and reg-`0x01`
monitor-sense) **without updating the tests** — so code and tests now disagree, and
nobody has verified which one MAME actually supports.

### The two failing tests
File: `src/Chips/RetroCore.Chips.Apple/tests/RBVTests.cs`

1. **`Reset_PortB_HasVMode32_BitSet`** (line ~136):
   ```csharp
   // Per legacy/MAME: _regs[0x00] = 0x08 — bit 3 = vMode32 = 1 (IIci always 32-bit clean).
   byte portB = ReadVia(rbv, 0x00);
   Assert.That(portB & 0x08, Is.EqualTo(0x08));   // EXPECTS 0x08, GETS 0x00
   ```
2. **`MonitorSense_ReturnsConfiguredType_AtViaReg01_And10`** (line ~428):
   ```csharp
   RBV rgb = CreateRbv(6);                          // montype 6 = 13" RGB
   Assert.That(ReadVia(rgb, 0x01), Is.EqualTo((byte)0x30)); // EXPECTS 0x30, GETS 0x00
   Assert.That(ReadVia(rgb, 0x10), Is.EqualTo((byte)0x30)); // PASSES (0x10 works)
   RBV portrait = CreateRbv(1);                     // montype 1 = portrait/mono
   Assert.That(ReadVia(portrait, 0x01), Is.EqualTo((byte)0x08)); // montype<<3 = 0x08
   Assert.That(portrait.IsMonochrome, Is.True);
   ```
   So the tests assert **reg 0x01 returns `montype << 3`** (the *same* value as reg
   0x10), and **reg 0x00 bit 3 = vMode32**.

---

## 2. Why they're red — the in-flight half-fix

The commit **`1d61db52d` "Chips.Apple RBV: align pseudo-VIA register reads with MAME
pseudovia"** changed `RBV.cs` to drop the sense values. The smoking-gun comment is
still in the source:

`src/Chips/RetroCore.Chips.Apple/src/Video/RBV.cs:482-483`
```
// unbound on the IIci, returning 0). Previously this was forced to 0x08
// (bit 3 = vMode32); that was a divergence from MAME and is removed.
```

Current `ReadPseudoVia` (`RBV.cs:~591`):
- reg `0x00` → returns `_regs[0x00]` (reset no longer seeds `0x08`) → **0**.
- reg `0x01` → returns `_regs[0x01]` (writes to 0x01 are a no-op) → **0**.
- reg `0x10` → `(_regs[0x10] & ~0x38) | _monitorType` where `_monitorType =
  monitorType << 3` (`RBV.cs:220`) → **0x30 for montype 6** (this one is correct).

So the commit aligned reg 0x10 but **zeroed 0x00 and 0x01**, contradicting the tests.

---

## 3. The three-way conflict you must resolve

| Source | reg 0x00 (Port B) | reg 0x01 (Config/Port A) |
|---|---|---|
| **Committed tests** | `0x08` (vMode32 bit 3) | `montype<<3` (0x30 / 0x08) |
| **HEAD code** (post-`1d61db52d`) | `_regs[0x00]` → 0 | `_regs[0x01]` → 0 |
| **A prior MAME audit** (this session) | `0` (handler unbound) | `0` (handler unbound) |

**Your job: find ground truth in MAME, then make code AND tests agree with it.**
Per the project rule `feedback_never_change_unit_tests`, do **not** weaken a test to
match code unless you prove the test encodes wrong behaviour — and if you do change a
test, justify it from the reference and cite it.

---

## 4. Authoritative reference (read these, decide)

MAME source: `E:\Dev\Emulators\mame`
- **`src\mame\apple\rbv.cpp` / `rbv.h`** — the RBV proper: `via2_video_config_r/w`,
  `m_montype`, monitor-sense.
- **`src\devices\machine\pseudovia.cpp` / `pseudovia.h`** — the pseudo-VIA (VIA2):
  `read()`/`write()`, the per-register handlers `m_in_a_handler`,
  `m_in_b_handler`, `m_in_config_handler`, `via2_video_config_r`.
- **`src\mame\apple\maciici.cpp`** (~lines 552, 601-616) — how the IIci binds (or
  leaves UNBOUND) the pseudo-VIA's read handlers. **This is the deciding file**: if
  `maciici.cpp` does `m_pseudovia->readconfig_handler().set(...)` / `readpb` to a real
  source, the tests are right; if it leaves them default (→ 0), the audit is right.

**Key questions to answer from MAME, with file:line:**
1. On the **IIci specifically**, what does a read of pseudo-VIA **reg 0x01 (config)**
   return? Is it wired to the **monitor-sense / video-config** (so it equals reg 0x10
   = `montype<<3`), or is the handler unbound (→ 0)? The tests claim 0x01 mirrors the
   montype — verify against `via2_video_config_r` and the IIci handler binding.
2. What does **reg 0x00 (Port B)** return on the IIci? Is bit 3 (**vMode32 /
   32-bit-clean**) a real readable sense bit, or unbound (→ 0)? Note the IIci is
   genuinely "32-bit clean", so a vMode32 sense bit is *plausible* hardware — confirm
   it exists in MAME (or in Apple's "Guide to the Macintosh Family Hardware" RBV
   chapter) before keeping or deleting it.
3. Does the real chip return **stale written values** for any of these (HEAD's
   current `_regs[]` behaviour) — almost certainly NOT; sense/config reads are
   hardware-driven, not write-readback.

---

## 5. Definition of done

- `RBVTests.cs` and `RBV.cs` **agree with MAME**, with the decision documented inline
  (cite the MAME file:line that settles reg 0x00 / 0x01).
- `dotnet test …Chips.Apple.Tests` is **green** (0 failed; currently 2 failed / 214
  passed / 12 skipped).
- Re-decorate/peek paths stay consistent (`PeekByte`/`chip.read` must match the new
  read semantics).
- **Hard constraint (see §6):** the Mac IIci deterministic boot must remain
  **byte-identical** — `14,434,727` instructions → Test-Manager monitor — unless your
  change legitimately advances it. Run the IIci checkpoint test (below) before/after.

---

## 6. Critical context — this does NOT fix the IIci boot (don't expect it to)

The Mac IIci currently boots deterministically into a dead-end SCC "Test-Manager"
monitor at instruction 14,434,727. **It was proven this session that RBV reads are
NOT the cause:** forcing pseudo-VIA reg 0x00/0x01 to return 0 left the boot
**byte-identical**. The boot divergence is a separate, deeper issue (a hardware-gated
`USP bit 27` decision — see
`src/Machines/Apple/RetroCore.Machines.MacIIci/DOCS/ROM_Decode_Briefing.md` §4).
So treat RBV alignment purely as **chip correctness**; do not chase the boot here, and
do not "fix" RBV in a way that's unjustified by MAME just to move the boot.

The other Mac-II-unique chips were audited this session and are **clean vs MAME**
(VIA1 6522, ASC, SWIM) — no action needed there. RBV is the only one with a real
divergence, and it's the read semantics above.

---

## 7. Files

- Chip: `src/Chips/RetroCore.Chips.Apple/src/Video/RBV.cs`
  (`ReadPseudoVia` ~591, `WritePseudoVia` ~626, `Reset` ~482, `_monitorType` 220).
- Tests: `src/Chips/RetroCore.Chips.Apple/tests/RBVTests.cs`
  (the two failing tests + the `CreateRbv(montype)` / `ReadVia` / `WriteVia` helpers).
- Reference: MAME `rbv.cpp`, `pseudovia.cpp`, `maciici.cpp` (paths in §4).
- Wiring: `src/Machines/Apple/RetroCore.Machines.MacIIci/src/MacIIciMachine.cs`
  (`_rbv`, the 0x50F24000 window, pseudo-VIA at IObase+0x26000).

---

## 8. Verify

```powershell
# RBV unit tests must go green:
dotnet test src\Chips\RetroCore.Chips.Apple\tests\RetroCore.Chips.Apple.Tests.csproj -c Release

# IIci boot must stay deterministic (14,434,727 → monitor) — no regression:
dotnet test src\Machines\Apple\RetroCore.Machines.MacIIci\tests\RetroCore.Machines.MacIIci.Tests.csproj `
  -c Release --filter "Name=RealRom_DiagPOST_CheckpointTrace_ReportsExecutedTests|Name=RealRom_Boot_ClassifierIsNotDiagnostic_Regression" `
  -- NUnit.ExplicitMode=true
```

After any change touching `Machines.*`, also run
`pwsh src\eng\scripts\sync-port-status.ps1`. Commit code + tests together, no Claude
attribution (`E:\Dev\Repos\Ronny\RetroCore\CLAUDE.md`).
