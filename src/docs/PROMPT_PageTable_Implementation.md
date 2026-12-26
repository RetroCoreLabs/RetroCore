# Prompt: Implement Page Table Memory Bus for RetroCore

Copy everything below this line and paste as your first message in a new Claude Code session.

---

## Task: Implement Phase 1 of the RetroCore Page Table Memory Bus

Read these files first — they contain the full design, analysis, and implementation plan:

1. **Design document:** `C:\Users\ronny\Downloads\retrocore-membus.md` — comprehensive page table architecture with code examples for C64, NES, Game Boy, 68000
2. **Architecture plan:** `C:\Users\ronny\.claude\projects\E--Dev-Repos-Ronny-RetroCore\memory\membus_architecture_plan.md` — what to adopt, what to keep, key decisions
3. **Implementation plan:** `C:\Users\ronny\.claude\projects\E--Dev-Repos-Ronny-RetroCore\memory\membus_implementation_plan.md` — 7-phase plan with tasks, validation, MAME analysis
4. **Current SystemBus:** `E:\Dev\Repos\Ronny\RetroCore\Emulated.HW\Common\Chips\SystemBus.cs` — what we're replacing internally
5. **MachineBuilder:** `E:\Dev\Repos\Ronny\RetroCore\Emulated.HW\Common\Chips\ChipRegistry.cs` + `MemoryBuilder.cs` — fluent API that generates the bus
6. **Working reference machine:** `E:\Dev\Repos\Ronny\RetroCore\Emulated.Machines\CPM\Tiki100\Tiki100Machine.cs` — first MachineBuilder machine, must keep working
7. **Recovery guide:** `E:\Dev\Repos\Ronny\RetroCore\DOCS\TIKI100_MACHINEBUILDER_RECOVERY.md` — if Tiki breaks, how to fix it
8. **Skill file:** `C:\Users\ronny\.claude\skills\retrocore-machine-integration\skill.md` — all learnings from the Tiki migration

## What we're doing

Replace SystemBus's internal memory resolution (currently a linear scan of `FastMemoryRange[]`) with a **256-entry page table** for O(1) memory access. This is Phase 1 of the plan.

### Current hot path (SLOW — O(N) linear scan):
```csharp
public byte ReadMemory(uint address)
{
    // Tier 0: overlays (linear scan)
    // Tier 1: FastMemoryRange[] (linear scan of 2-4 entries)
    // Tier 2: MemoryMapper (linear scan of IMemoryDevice list)
}
```

### Target hot path (FAST — O(1) page table lookup):
```csharp
public byte Read(uint address)
{
    ref readonly var page = ref _active.HotPages[address >> 8];
    switch (page.Kind)
    {
        case PageKind.Ram:
        case PageKind.Rom:
            return page.BackingArray![page.BackingOffset + (int)(address & page.LocalMask8)];
        case PageKind.Io:
            return page.Device!.Read((ushort)address);
        default:
            return 0xFF;
    }
}
```

### Key data structures to create:

```csharp
public enum PageKind : byte { Ram, Rom, Io, Unmapped }

[StructLayout(LayoutKind.Sequential, Pack = 1)]
internal struct MemoryPageHot  // 24 bytes — fits 10 per cache line
{
    public PageKind Kind;          // 1 byte
    public byte LocalMask8;        // 1 byte (0xFF normal, 0x0F for 16-reg chip)
    public int BackingOffset;      // 4 bytes
    public byte[]? BackingArray;   // 8 bytes
    public IMemoryDevice? Device;  // 8 bytes
}

public sealed class MemoryMap
{
    public MemoryPageHot[] HotPages { get; }  // 256 entries for 64KB
}
```

### Approach: Option A (approved)

Replace SystemBus's `ReadMemory`/`WriteMemory` internals with the page table. Keep the existing `ISystemBus` API so no machine code needs to change. The `MachineBuilder.Build()` method generates page table entries instead of `FastMemoryRange[]`.

### Constraints

- NO LINQ on hot path
- NO allocation on hot path
- NO foreach — use for loops
- `ref readonly` for page table access (no struct copies)
- Must keep: IOPortMapper, Handler() lambdas, ScheduledChip(), device scheduler, sound mixer
- Must keep: Tier 0 overlays for now (migrate to baked maps in Phase 4)
- Must keep: per-space memory for 32-bit machines (Sun-2, Mac II)
- Tiki-100 and Apple II must still work after the change
- All 24 AY-3-8910 tests must pass

### Phase 1 tasks (from implementation plan):

1. Create `MemoryPageHot` struct
2. Create `PageKind` enum
3. Create `MemoryMap` class (256-entry HotPages array)
4. Update `SystemBus.ReadMemory/WriteMemory` to use page table
5. Update `SystemBus.InstallFastMemory` to populate page table entries
6. Update `MachineBuilder.Build()` to generate page table entries from Ram/ROM/Chip
7. Handle Tier 0 overlays via page table
8. Remove `FastMemoryRange[]` array and linear scan

### Validation after Phase 1:

- `dotnet build Emulated.HW/Emulated.HW.csproj` — must succeed
- `dotnet build Emulated.Machines/Emulated.Machines.csproj` — must succeed
- `dotnet test --filter TestCategory=AY-3-8910` — 24 tests must pass
- **Run Tiki-100** — must boot and display correctly
- **Run Apple II** — must boot and display correctly (not test pattern)

### Important context from this session:

- Z80 CPU now uses `bus.ReadIO/WriteIO` directly (migrated from IOPorts events)
- IO port mask auto-detected from CPU type (Z80 = 8-bit mask)
- Display chips must be clocked directly in `Cpu_OnClockOut`, NOT through the scheduler
- Port-mapped chips use `.ScheduledChip()` on IOBuilder, memory-mapped chips use `.Chip()` on MemoryBuilder
- `GetDisplayChips()`/`GetSoundChips()` search `_registeredChips` list, not `_scheduledChips`
