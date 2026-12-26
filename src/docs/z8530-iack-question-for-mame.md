# Question for a Z8530 / z80scc (MAME) maintainer

## What I'm building
A from-scratch Z8530 SCC emulation used by a Sun-3/60 machine emulator
(MC68020, **autovectored** interrupts). Two SCCs: zs0 = console
(ttya/ttyb), zs1 = keyboard/mouse. Both wire their `/INT` pin to the
**same CPU interrupt level, IPL 6** (OR-combined at a board-level
interrupt register). The 68020 takes IPL 6 as an **autovector** — i.e.
the CPU does **not** run a Z80-style daisy-chain interrupt-acknowledge
bus cycle that the SCC would see; there is no `INTACK`/`IEI/IEO` chain
to the SCC on this board.

## The symptom
If I push a few bytes into channel A's **receive FIFO** (with Rx
interrupts enabled) and **nothing ever reads the data register**, the
SCC's `/INT` stays asserted forever and the CPU takes IPL 6 ~1.5 million
times — an interrupt storm. `RR3` reads `0x20` (Channel A Rx IP) the
whole time and never clears.

By contrast, the keyboard SCC (same emulation) behaves correctly: its
driver reads the data register, the FIFO drains, `RR3` goes `0x20 → 0x00`,
and `/INT` deasserts.

The only difference between the two is that for the console channel my
machine layer, on each CPU IPL-6 acknowledge, calls a fabricated
"interrupt acknowledge" routine on the SCC object (intended to mimic an
`INTACK`), whereas the keyboard channel is left to "self-clear when the
driver reads the data register." I suspect the fabricated ack is wrong
for an autovectored system, but I want to get the real-silicon behavior
right rather than guess.

## What I need confirmed (real Z8530 behavior)

1. **Autovector, no INTACK to the SCC:** On a system where the CPU never
   runs an interrupt-acknowledge cycle that reaches the SCC (no daisy
   chain), what is the **only** event that clears a **Channel Rx
   interrupt** and deasserts `/INT`? Is it strictly **reading the
   receive data register (RR8) until the Rx FIFO is empty** (i.e.
   `Rx Char Available` clears)? Or does anything else clear it?

2. **Is the "storm" real silicon behavior?** With `Rx Int Enable` set,
   bytes sitting unread in the Rx FIFO, and no INTACK — does a real
   Z8530 hold `/INT` asserted continuously (so a CPU that never reads
   the data register really would re-interrupt indefinitely)? In other
   words, is the correct conclusion "don't leave Rx-IE on with nobody
   draining the FIFO," rather than anything the chip should do
   differently?

3. **IUS latch without an INTACK:** Does the **Interrupt-Under-Service
   (IUS)** latch ever get set on a board that performs **no** SCC
   interrupt-acknowledge cycle? If IUS is never set, does the
   **"Reset Highest IUS"** command (WR0 = `0x38`) do anything at all? I
   want to know whether issuing any WR0 IUS/ack command is meaningful in
   autovector mode, or a no-op I should not be emulating as
   side-effecting.

4. **RR3 vs RR0 RxCharAvail vs IP latch:** What is the precise
   relationship between `RR0` *Rx Character Available*, the `RR3`
   *Channel A Rx IP* bit, and `/INT`? Specifically: does reading the
   last byte out of the FIFO clear **both** RR0 RxCharAvail **and** the
   RR3 Rx-IP bit, in lock-step? Or can RR3 Rx-IP latch independently and
   require a separate action to clear?

5. **MAME reference:** In `src/devices/machine/z80scc.cpp`, which path
   is authoritative for clearing a Channel Rx interrupt on a
   non-daisy-chain (autovector) host — the data-register read path
   (`z80scc_channel` receive-data read updating `m_rr3`/`m_uart->m_int_state`),
   vs `z80daisy_irq_ack()` / `z80scc_device::check_interrupts()` /
   the WR0 `0x38` "Reset Highest IUS" command? Put differently: on a
   machine that **doesn't** use the z80 daisy chain, does MAME ever call
   `z80daisy_irq_ack()` for the SCC, and if not, what is it that drops
   `m_int_state` / deasserts the INT line?

## The specific answer I'm trying to reach
Is it correct that, for an **autovectored** Sun-3, my machine layer
should **not** call any "interrupt acknowledge / Reset IUS" on the SCC
at all, and the console Rx interrupt should clear **exclusively** when
the guest ISR reads the receive data register (drains the FIFO) — exactly
like the keyboard channel — so that fabricating an ack (which deasserts
`/INT` without draining the FIFO, causing it to immediately re-assert) is
the bug?

Thanks — I just want the silicon-accurate rule for (a) what clears an Rx
interrupt and (b) whether IUS/Reset-IUS is meaningful with no INTACK
cycle.
