# SystemBusAdapter — deprecation and migration

## Status

**`SystemBusAdapter`** (`Emulated.HW/Common/Chips/SystemBusAdapter.cs`) is **legacy**. It wraps **`MachineMemory` (+ optional `IOPorts`)** to implement **`ISystemBus`** so modern CPUs can talk to old memory maps.

**Goal:** Remove **`SystemBusAdapter` from production machines** and stop introducing new uses. Prefer **`MachineBuilder`** → **`SystemBus`**, or a memory class that **is** **`ISystemBus`** (see ND-100).

## Why remove it

- Duplicate “bus” concept: machines keep **`MachineMemory`** *and* a wrapper bus.
- **`SystemBus`** from **`MachineBuilder`** provides scheduling, chip registry, I/O mapping, and features **`SystemBusAdapter` stubs out** (cartridge, memory views, consistent logging).
- Long term, one architecture reduces bugs and onboarding cost.

## Target patterns (use these)

1. **`MachineBuilder`** (`Emulated.HW/Common/Chips/ChipRegistry.cs`)  
   - **`new MachineBuilder().WithMachine(this)`** → **`.Ram(...)` / `.Rom(...)` / `.Chip(...).WithFrequency(...)`** → **`.Build()`**  
   - Sets **`MachineBase.systemBus`** to a real **`SystemBus`** and registers devices for the scheduler.

2. **Memory **is** the bus**  
   - Example: **`ND100Memory`** implements **`ISystemBus`** (see comments in `ND100Memory.cs` — no adapter).  
   - **`DecoderBasedSystemBus`** (`DecoderBasedSystemBus.cs`) extends **`MachineMemory`** and **`ISystemBus`** where address decode is central.

3. **Bridge only when unavoidable**  
   - **`MachineMemoryAdapter`** (`SystemBus.cs`) adapts **`ISystemBus` → `MachineMemory`** for code that still expects **`MachineMemory`** on the *other* side — opposite direction from **`SystemBusAdapter`**.

## What to do per machine (checklist)

| Step | Action |
|------|--------|
| 1 | Model RAM/ROM/I/O with **`MemoryMapper` / `IOPortMapper`** (or decoder-based map) as **`MachineBuilder` expects. |
| 2 | Move chip attach / frequencies into builder **`.Chip(...).WithFrequency(...)`** where applicable. |
| 3 | Assign **`machine.systemBus`** from **`Build()`** (or assign a **`DecoderBasedSystemBus`** / custom **`ISystemBus`**). |
| 4 | **`cpu = new ...(machine.systemBus)`** — CPU sees **`ISystemBus`** only. |
| 5 | Remove **`new SystemBusAdapter(mem)`** and **`GetUnderlyingMemory()`** hacks from tests/UI where possible. |
| 6 | Run machine tests + UI (display/sound paths use **`systemBus`** discovery). |

## Finding remaining uses

From repo root:

```text
rg "new SystemBusAdapter" --glob "*.cs"
```

Production code lives primarily under **`Emulated.Machines/`**; tests under **`Emulated.Tests*`** should migrate after the machines they fix.

## References

- **`Emulated.HW/Common/Chips/SystemBus.cs`** — **`SystemBus`**, **`MachineMemoryAdapter`**
- **`Emulated.HW/Common/Chips/ChipRegistry.cs`** — **`MachineBuilder`**
- **`Emulated.Machines/Apple/Apple_II/AppleIIMachine.cs`** — builder-style setup
- **`Emulated.Machines/ND/ND100/ND100Memory.cs`** — memory implements **`ISystemBus`**
- **`Emulated.HW/Common/Memory/DecoderBasedSystemBus.cs`** — decoder-centric bus

## Skill / onboarding

Project skill **`.cursor/skills/retrocore-machine-implementation/SKILL.md`** should describe **`MachineBuilder` / `SystemBus`**, not **`SystemBusAdapter`**, as the default for new work.
