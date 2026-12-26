# SPARC CPU Validation Plan

**Package:** `src\CPU\RetroCore.CPU.SPARC`
**Status today:** 926 NUnit tests passing; instruction-level coverage of ALU, logical, shift, load/store, branch, FP, system, traps, register windows; performance gate ~30 M instr/sec Release.
**Goal:** Extend validation with **compiler-built bare-metal SPARC V8 programs** executed end-to-end on the emulator, complementing the existing hand-written instruction tests.

---

## 1. Why a second validation tier?

The existing 926 tests verify individual instructions and short sequences (`a + b → c`, `tcc` taken/not-taken, `save` then `restore`, etc.). They are fast, deterministic, and easy to debug — but they share the assumptions of the engineer who wrote them. If a corner case wasn't considered in C# test code, it isn't covered.

A **compiler-built test suite** complements that:

- The compiler emits instruction sequences the engineer didn't anticipate (delay-slot tricks, register-window pressure from real call/return chains, leaf-vs-non-leaf optimisations).
- The linker stitches code at real addresses, exercising the bus exactly like a PROM would.
- Tests are written in C against a `CHECK(expr)` macro — the *intent* (e.g. "INT_MIN / -1 should produce a defined value") is preserved, but the actual instructions are whatever the compiler chooses.
- A regression that survives 926 unit tests but trips a compiled test is exactly the class of bug this tier exists to catch.

---

## 2. Coverage scope

User-chosen suites, in priority order:

1. **Core ALU / register / shift** — add/sub flag edges, logical ops, shift by 0/31 reg-reg.
2. **Trap suite** — all 16 `Ticc` conditions, window overflow (TT=0x05), window underflow (TT=0x06), divide-by-zero (TT=0x2A).
3. **Multiply / divide** — `mulscc` long chains, `umul`/`smul` Y-register update, `udiv`/`sdiv` corner cases (`INT_MIN / -1`, etc.).
4. **FP / FPU — DEFERRED.** Documented in TODO for a later cycle. Includes single/double `fadd`/`fsub`/`fmul`/`fdiv`, NaN propagation, FSR `cexc`/`aexc` bits, `fcmp` ICC update.

---

## 3. Source-suite options considered

The user's initial premise was "port QEMU's `tests/tcg/sparc32` tests." Investigation showed:

> **QEMU master has no `tests/tcg/sparc/` or `tests/tcg/sparc32/` directory.** Verified against `gitlab.com/qemu-project/qemu`. Other architectures (m68k, hppa, alpha, arm, ...) each have their own folder; sparc is conspicuously missing. QEMU only ships `tests/tcg/multiarch/` — arch-neutral C tests that run under `sparc-linux-user` and require Linux syscalls (`write`, `exit`, `brk`).

Alternatives evaluated:

| Source | License | Bare-metal? | Maintained? | Effort | Verdict |
|---|---|---|---|---|---|
| QEMU `tests/tcg/sparc` | n/a — does not exist | — | — | — | Cannot proceed |
| QEMU `tests/tcg/multiarch` ported | GPLv2 | No (Linux syscalls) | Yes | High — must fake `write`/`exit`/`brk` in harness | Rejected: syscall stubs add complexity unrelated to CPU correctness |
| **gem5 SPARC test programs** | BSD | Mixed | Yes | Medium — content not yet inventoried | Possible later supplement |
| **Gaisler BCC examples** (Leon V8) | BCC license + GPL exception | Yes | Yes | Medium — depends on Gaisler tarball URL stability | Authentic but fragile |
| **Hand-curated tests we own** | Ours (MIT-compatible) | Yes | Yes | Low — ~15 short C/asm sources, 30–50 lines each | **Selected** |
| **Differential testing vs QEMU/Musashi** | n/a | n/a | n/a | Very high — fuzzer + oracle subprocess | Deferred |

**Decision:** hand-curated suite that we own. Tests are short, targeted at known SPARC quirks, named after what they exercise, and free of third-party license entanglement. Coverage grows as gaps are found.

---

## 4. Toolchain options considered

The cross-compiler is the load-bearing dependency. Three options evaluated:

### Option A — Debian `gcc-sparc64-linux-gnu` in Docker (**SELECTED**)

- Source: Debian's official `gcc-sparc64-linux-gnu` package.
- Targets sparc64 by default; **builds sparc32 V8 with `-m32 -mcpu=v8`**.
- Bare-metal: `-nostdlib -ffreestanding -static` + our own linker script and `crt0.S`.
- Reproducible: `FROM debian:bookworm` + `apt-get install gcc-sparc64-linux-gnu`. No external URLs.
- Verified available: `apt list gcc-sparc64-linux-gnu` resolves in Debian bookworm and trixie.
- **Downside:** the toolchain's default ABI is Linux-style. We override with explicit linker script and `-nostdlib`, but `__attribute__`s expecting glibc may need ifdef guards.

### Option B — Gaisler BCC tarball in Docker

- Source: `https://www.gaisler.com/anonftp/bcc2/bin/bcc-2.x.x-gcc-linux64.tar.xz`.
- Genuine bare-metal `sparc-gaisler-elf-gcc` — no `-m32` gymnastics, no Linux ABI assumptions.
- More authentic SPARC V8 output.
- **Downside:** depends on Gaisler URL/version stability. If they reorganise their FTP, the Dockerfile breaks silently.
- **My earlier suggestion of `docker pull gaisler/bcc-2.x` was a guess and is wrong** — Gaisler does not publish an official image to Docker Hub.

### Option C — Community Docker images

- Various `xyz/sparc-toolchain` images on Docker Hub.
- **Not recommended** — no provenance, no maintenance guarantee, unverified.

**Decision: Option A.** Debian-official, reproducible, no external download dependency. If we later find an ABI quirk that genuinely matters, switching to Option B is a Dockerfile change — the C# harness and test sources stay identical.

### Verification step

Before committing to Option A, confirm the toolchain works in WSL/Docker Desktop:

```powershell
docker run --rm debian:bookworm bash -c "apt-get update -qq && apt-get install -y -qq gcc-sparc64-linux-gnu && sparc64-linux-gnu-gcc -m32 -mcpu=v8 --version"
```

Expected output: gcc version banner, no errors. If this passes, the plan below is executable as-is.

---

## 5. Pass/fail convention

Every test exits via the `ta 0` software trap with the exit code in `%g1`:

```asm
mov   exit_code, %g1
ta    0           ! trap_instruction with sw_trap_# = 0  → TT = 0x80
```

| Exit code | Meaning |
|---|---|
| `0` | Pass |
| nonzero | Fail — value encodes `__LINE__` of the failing `CHECK` |

The C# harness:

1. Configures `TBR` base at a known address (e.g. `0x10000000`) and writes a sentinel `unimp` instruction into the `TT=0x80` slot (`TBR + 0x800`).
2. Loads the test ELF into the bus, sets `PC = entry`, `nPC = entry + 4`.
3. Calls `_cpu.ExecuteOne()` in a loop.
4. Exit conditions:
   - `PC == TBR + (0x80 << 4)` → trap taken; read `%g1` from global register file; report exit code.
   - `_cpu.HaltedFlag != 0` → double fault (nested trap with `PSR.ET=0`) → fail.
   - `instructionCount > 1_000_000` → timeout → fail.

`%g1` is read from the global slot of the register file (globals are not windowed), so no CWP juggling is needed.

---

## 6. Project layout

New project, isolated from the MIT-licensed CPU NuGet:

```
src\CPU\RetroCore.CPU.SPARC.BccTests\
├── RetroCore.CPU.SPARC.BccTests.csproj   (IsPackable=false)
├── README.md
├── Dockerfile                                            (FROM debian:bookworm + gcc-sparc64-linux-gnu)
├── build-tests.ps1                                       (Windows wrapper for docker build/run)
├── Harness\
│   ├── BccTestBus.cs                                     (4 MB flat ISystemBus, BE)
│   ├── BccElfLoader.cs                                   (ELF32 BE PT_LOAD walker, ~80 lines)
│   └── BccTestRunner.cs                                  (RunBlob loop + trap-PC detector)
├── Tests\
│   ├── AluTests.cs
│   ├── TrapTests.cs
│   └── MulDivTests.cs
├── sources\
│   ├── Makefile                                          (pattern rules for .elf/.bin)
│   ├── common\
│   │   ├── crt0.S                                        (sets %wim, %psr, %sp, calls main, ta 0)
│   │   ├── link.ld                                       (text at 0x40000000, entry _start)
│   │   └── check.h                                       (CHECK macro: ta 0 with %g1=__LINE__ on fail)
│   ├── alu\
│   │   ├── add_sub_flags.c
│   │   ├── shift_edge.S
│   │   └── register_windows.S
│   ├── trap\
│   │   ├── ticc_all_conditions.S
│   │   ├── window_overflow.S
│   │   ├── window_underflow.S
│   │   └── div_zero.S
│   └── muldiv\
│       ├── mulscc_long.S
│       ├── umul_smul_y.S
│       └── udiv_sdiv_corners.c
└── artefacts\                                            (committed .elf + .bin built by Docker)
    └── *.bin, *.elf
```

The `artefacts\` directory is committed to git. CI does **not** need Docker — it loads the committed `.bin` files as `<EmbeddedResource>`. Docker is only required when sources change and blobs need rebuilding.

---

## 7. Dockerfile (Option A)

```dockerfile
FROM debian:bookworm-slim

RUN apt-get update \
 && apt-get install -y --no-install-recommends \
        gcc-sparc64-linux-gnu \
        binutils-sparc64-linux-gnu \
        make \
 && rm -rf /var/lib/apt/lists/*

ENV CC=sparc64-linux-gnu-gcc
ENV OBJCOPY=sparc64-linux-gnu-objcopy
ENV CFLAGS="-m32 -mcpu=v8 -nostdlib -ffreestanding -static -O1 -g -Wall"

WORKDIR /src
ENTRYPOINT ["make"]
```

Build once:

```powershell
docker build -t retrocore-sparc-bcc src\CPU\RetroCore.CPU.SPARC.BccTests
```

Run to rebuild artefacts:

```powershell
docker run --rm -v ${PWD}\src\CPU\RetroCore.CPU.SPARC.BccTests\sources:/src `
                -v ${PWD}\src\CPU\RetroCore.CPU.SPARC.BccTests\artefacts:/out `
                retrocore-sparc-bcc all
```

---

## 8. Makefile (sources/Makefile)

```make
CC      ?= sparc64-linux-gnu-gcc
OBJCOPY ?= sparc64-linux-gnu-objcopy
CFLAGS  ?= -m32 -mcpu=v8 -nostdlib -ffreestanding -static -O1 -g -Wall
LDFLAGS  = -T common/link.ld -Wl,-Map=$(@:.elf=.map)
OUT      = /out

C_SOURCES   := $(wildcard alu/*.c trap/*.c muldiv/*.c)
S_SOURCES   := $(wildcard alu/*.S trap/*.S muldiv/*.S)
TESTS       := $(notdir $(C_SOURCES:.c=) $(S_SOURCES:.S=))
ELFS        := $(addprefix $(OUT)/, $(addsuffix .elf, $(TESTS)))
BINS        := $(addprefix $(OUT)/, $(addsuffix .bin, $(TESTS)))

all: $(ELFS) $(BINS)

$(OUT)/%.elf: alu/%.c   common/crt0.S common/link.ld ; $(CC) $(CFLAGS) $(LDFLAGS) common/crt0.S $< -o $@
$(OUT)/%.elf: alu/%.S   common/crt0.S common/link.ld ; $(CC) $(CFLAGS) $(LDFLAGS) common/crt0.S $< -o $@
$(OUT)/%.elf: trap/%.c  common/crt0.S common/link.ld ; $(CC) $(CFLAGS) $(LDFLAGS) common/crt0.S $< -o $@
$(OUT)/%.elf: trap/%.S  common/crt0.S common/link.ld ; $(CC) $(CFLAGS) $(LDFLAGS) common/crt0.S $< -o $@
$(OUT)/%.elf: muldiv/%.c common/crt0.S common/link.ld ; $(CC) $(CFLAGS) $(LDFLAGS) common/crt0.S $< -o $@
$(OUT)/%.elf: muldiv/%.S common/crt0.S common/link.ld ; $(CC) $(CFLAGS) $(LDFLAGS) common/crt0.S $< -o $@

$(OUT)/%.bin: $(OUT)/%.elf ; $(OBJCOPY) -O binary $< $@

clean: ; rm -f $(OUT)/*.elf $(OUT)/*.bin $(OUT)/*.map
```

---

## 9. Linker script (sources/common/link.ld)

```ld
ENTRY(_start)

MEMORY {
    RAM (rwx) : ORIGIN = 0x40000000, LENGTH = 4M
}

SECTIONS {
    .text   : { *(.text*) }   > RAM
    .rodata : { *(.rodata*) } > RAM
    .data   : { *(.data*) }   > RAM
    .bss    : { *(.bss*) *(COMMON) } > RAM
    _stack_top = ORIGIN(RAM) + LENGTH(RAM) - 16;
}
```

---

## 10. crt0 (sources/common/crt0.S)

```asm
    .global _start
    .text
_start:
    ! Set up trap table base (TBR upper 20 bits)
    sethi   %hi(0x10000000), %g1
    mov     %g1, %tbr

    ! Initialise WIM = 1 << (NWINDOWS-2). NWINDOWS = 7 → WIM = 0x20.
    mov     0x20, %g1
    mov     %g1, %wim
    nop ; nop ; nop                  ! 3 delay slots after %wim write

    ! PSR: supervisor, ET=1, CWP=0
    mov     0x000010E0, %g1          ! S=1, PS=1, ET=1, PIL=0xF
    mov     %g1, %psr
    nop ; nop ; nop

    ! Stack pointer
    sethi   %hi(_stack_top), %sp
    or      %sp, %lo(_stack_top), %sp

    ! Call main
    call    main
     nop

    ! Use return value (%o0) as exit code
    mov     %o0, %g1
    ta      0                        ! TT = 0x80 → harness exits
spin:
    ba      spin
     nop
```

---

## 11. CHECK macro (sources/common/check.h)

```c
#ifndef CHECK_H
#define CHECK_H

#define CHECK(cond) do {                          \
    if (!(cond)) {                                \
        __asm__ volatile (                        \
            "mov %0, %%g1\n\t"                    \
            "ta 0\n\t"                            \
            : : "i" (__LINE__) : "g1");           \
    }                                             \
} while (0)

#endif
```

A failing `CHECK` exits with `%g1 = source line number`. The C# harness reports that line in the NUnit failure message.

---

## 12. Implementation phases

| # | Phase | Output | Verification |
|---|---|---|---|
| 1 | Foundation | csproj + `BccTestBus` + `BccElfLoader` + `BccTestRunner` + 1 trivial "empty main → exit 0" test | One green test |
| 2 | ALU suite | `add_sub_flags`, `shift_edge`, `register_windows` | All green |
| 3 | Trap suite | `ticc_all_conditions`, `window_overflow`, `window_underflow`, `div_zero` | All green |
| 4 | Mul/div suite | `mulscc_long`, `umul_smul_y`, `udiv_sdiv_corners` | All green |
| 5 | Docs + memory + PORT-STATUS sync | README, memory record, `sync-port-status.ps1` clean | Index updated |
| 6 | **FP suite — DEFERRED** | TODO entry only | Logged |

Each phase commits the test source(s) **and** the built `.elf`/`.bin` artefacts in the same commit so CI stays green without Docker.

---

## 13. Verification checklist

After full implementation:

1. `dotnet build src\CPU\RetroCore.CPU.SPARC.BccTests\RetroCore.CPU.SPARC.BccTests.csproj` — clean.
2. `docker build -t retrocore-sparc-bcc src\CPU\RetroCore.CPU.SPARC.BccTests` — clean.
3. `pwsh src\CPU\RetroCore.CPU.SPARC.BccTests\build-tests.ps1` — emits all `.elf`/`.bin` into `artefacts\`.
4. `dotnet test src\CPU\RetroCore.CPU.SPARC.BccTests\` — all tests green.
5. **Negative test:** corrupt one expected value in a source, rebuild, confirm correct line reported, revert.
6. Full SPARC solution `dotnet test` still green (original 926 + new tests).
7. `pwsh src\eng\scripts\sync-port-status.ps1` exits 0.
8. Performance: full BCC suite under 10 seconds (each blob <1 M instructions, CPU ~30 M instr/sec Release).

---

## 14. Open questions / future work

- **FP / FPU suite** — explicitly deferred. When picked up: `fadd`/`fsub`/`fmul`/`fdiv` single & double precision, denormal handling, NaN propagation, FSR `cexc`/`aexc`/`fcc` bits, `fcmp{s,d}` ICC update, IEEE-754 rounding mode round-trip.
- **gem5 supplement** — if gaps emerge after the hand-curated suite, gem5's `tests/test-progs/` is BSD-licensed and may contribute additional SPARC programs.
- **Differential testing** — separately tracked. If undertaken, would run random instruction streams on both our CPU and QEMU `qemu-sparc` under linux-user, diffing register state after each instruction. Large effort; high payoff.
- **Switch to genuine BCC (Option B)** — if any ABI quirk of the Linux-targeted toolchain ever bites. Plan-side change is one Dockerfile.

---

## 15. File path summary

- This document: `E:\Dev\Repos\Ronny\RetroCore\src\CPU\RetroCore.CPU.SPARC\docs\sparc-validation.md`
- Approved plan file: `C:\Users\ronny\.claude\plans\we-need-to-port-mutable-seal.md`
- Existing tests: `E:\Dev\Repos\Ronny\RetroCore\src\CPU\RetroCore.CPU.SPARC\tests\`
- Existing TestBus to mirror: `E:\Dev\Repos\Ronny\RetroCore\src\CPU\RetroCore.CPU.SPARC\tests\TestBus.cs`
- Existing CPU source: `E:\Dev\Repos\Ronny\RetroCore\src\CPU\RetroCore.CPU.SPARC\src\SPARCCpu.cs`
