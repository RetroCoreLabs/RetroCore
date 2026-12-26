# Sun-4c MMU Port Plan

## Source: TME `machine/sun4/sun44c-mmu.c` + `sun4-impl.h`

## Architecture

The Sun-4c uses a two-level software-loaded MMU:
- **Context register**: Selects one of 8-16 contexts (address space ID)
- **Segment map**: Maps virtual segment → PMEG (Page Map Entry Group)
- **Page map (PTEs)**: Maps virtual page → physical page frame

### Address Translation Flow

```
Virtual Address (32 bits):
  [31:18] = Segment index (14 bits, 16384 segments)
  [17:12] = Page index within segment (6 bits, 64 pages per segment)
  [11:0]  = Page offset (12 bits, 4KB pages)

Step 1: segmap[context][segment_index] → PMEG number (8 bits)
Step 2: pagemap[PMEG][page_index] → PTE (32 bits)
Step 3: physical_addr = (PTE.page_frame << 12) | page_offset
```

### Constants (from TME sun4-impl.h)

| Constant | Value | Description |
|----------|-------|-------------|
| PAGE_SIZE | 4096 (1 << 12) | Sun-4c page size |
| SEGMENT_SIZE | 262144 (1 << 18) | Segment size |
| PAGES_PER_SEGMENT | 64 | Pages per PMEG |
| MAX_CONTEXTS | 16 | Maximum contexts |
| MAX_PMEGS | 128 | PMEGs for Sun-4c (SS1=64, SS2=128) |
| PROM_BASE | 0xF6000000 | TME PROM physical base |

### PTE Format (32 bits)

```
Bit 31:     V  (Valid)
Bit 30:     W  (Write permission)
Bit 29:     S  (System/supervisor only)
Bit 28:     NC (Non-cacheable)
Bits 27-26: PT (Page type: 0=OBMEM, 1=OBIO, 2=VME_D16, 3=VME_D32)
Bit 25:     R  (Referenced — set on access)
Bit 24:     M  (Modified — set on write)
Bits 15-0:  PF (Page frame number, sun4c=16-bit)
```

### Page Type Dispatch

| Type | Name | Physical Base | Description |
|------|------|---------------|-------------|
| 0 | OBMEM | Direct | On-board memory (RAM) |
| 1 | OBIO | | 0xF0000000 | On-board I/O (PROM, serial, etc.) |
| 2 | unused | — | (VME_D16 on sun4, unused on sun4c) |
| 3 | unused | — | (VME_D32 on sun4, unused on sun4c) |

### ASI Dispatch

| ASI | Handler | Description |
|-----|---------|-------------|
| 0x02 | ReadControlSpace / WriteControlSpace | System registers |
| 0x03 | Read/write segment map entries | segmap[context][segment] |
| 0x04 | Read/write PTEs | pagemap[pmeg][page] |
| 0x05-0x07 | Flush operations | TLB/cache flush (no-op for us) |
| 0x08-0x0B | MMU translate + physical read/write | Normal memory access |
| 0x0C-0x0E | Flush seg/page/context | Software flush (no-op) |
| 0x20 | Physical bypass | Direct physical address |

### Control Space Registers (ASI 0x02)

| Address | Register | Description |
|---------|----------|-------------|
| 0x00000000 | IDPROM | Machine ID PROM (read-only) |
| 0x30000000 | Context | Current context register |
| 0x40000000 | Enable | System enable register |
| 0x60000000 | Sync Error | Synchronous error register (sun4c) |
| 0x60000004 | Sync VAddr | Synchronous error virtual address |
| 0x70000000 | Diagnostic | Diagnostic register |
| 0x80000000 | Cache Tags | VAC tags |
| 0x90000000 | Cache Data | VAC data |
| 0xF0000000 | UART Bypass | Direct UART access |

### Boot Mode

When `Enable.NOTBOOT` (bit 7) is clear:
- The MMU is in boot mode
- All instruction fetches are redirected to PROM regardless of MMU translation
- This is how the CPU executes PROM code at reset before the MMU is set up

When the PROM finishes init, it sets `Enable.NOTBOOT` to exit boot mode.

## Implementation Plan

### Phase 1: MMU Data Structures
- `_segmap[MAX_CONTEXTS][16384]` — segment map (byte per entry = PMEG number)
- `_pagemap[MAX_PMEGS][64]` — page table (uint per PTE)
- `_context` — current context register (byte)
- Boot mode flag from enable register

### Phase 2: ASI 0x03/0x04 Handlers
- Segment map read/write via ASI 0x03
- PTE read/write via ASI 0x04

### Phase 3: MMU Translation
- Translate virtual→physical for ASI 0x08-0x0B
- Check V(valid), S(system), W(write) protection bits
- Set R(referenced), M(modified) bits
- Page type dispatch (OBMEM→RAM, OBIO→devices)

### Phase 4: Boot Mode
- When Enable.NOTBOOT is clear, instruction fetches go directly to PROM
- Normal data accesses still go through MMU (or return bus error if PTE invalid)

### Phase 5: Testing
- Unit tests for segment map read/write
- Unit tests for PTE read/write
- Unit tests for translation (virtual→physical)
- Boot trace test showing PROM executing past MMU init
