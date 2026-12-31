# RetroCore.NativeCode

The shared part of the RetroCore CPU JITs: what every CPU that turns guest code into x86-64
machine code needs, whatever the guest CPU is.

- **`ExecutableMemory`**: pages for generated code, seen at two addresses: code is copied in
  through a read-write view and runs from an execute-read view, so no page is ever writable and
  executable at once and no protection is ever changed.
- **`JitBlockCache`**: the blocks made so far, found by guest PC plus two key words the CPU
  chooses (for RISC-V: the privilege and translation bits, and SATP), with a count of how often
  each start PC was entered, so only hot code is translated.
- **`X64Block`**: one block being written: the entry, the exact step budget, the exits, and the
  chaining from one block into the next without returning.
- **`JitPageTable`**: the inline page tables generated loads, stores and fetches look a guest
  page up in.
- **`X64Assembler`**: the x86-64 assembler generated code is written with. It writes each
  instruction's bytes as it is called, in its shortest form, and lays the jumps out at the end
  (short where they reach). It knows only the forms the translators use, named as x86 names them
  (`mov`, `add`, `jne`, ...), with registers and memory operands from `X64Registers`.
- **`X64Code`**: the registers the arguments arrive in on this host, and the "leave at once" block
  that runs nothing.

A block is called as `long block(byte* state, long budget)`: the CPU's state struct as bytes, the
most guest instructions it may run, and it returns how many it ran, with the guest PC stored in the
state. The arguments arrive in rcx and rdx on Windows and in rdi and rsi on Linux
(`X64Code.FirstArgument`, `X64Code.SecondArgument`); generated code changes only rax, rcx, rdx and
r8 to r11, which both conventions let a callee change.

## Status

Used by the RISC-V hart (`RetroCore.CPU.RiscV`) behind the `jit` machine option. The SPARC CPU
(`RetroCore.CPU.SPARC`, the SPARCstation 10 and 20) uses the assembler and the code memory; it finds
and joins its blocks through the windows on the emulated instruction cache, not with `X64Block` and
`JitBlockCache`.

- **Hosts:** x86-64 Windows and Linux. `ExecutableMemory.IsSupported` is false everywhere else.
  A CPU asks for its memory with `CodeMemory.TryCreate`, which throws nothing on a computer that
  cannot run generated code or gives no memory for it: it returns null and one line for the user,
  and the CPU runs the program with its own routines. On Linux the two views are of a `memfd_create` memory file;
  tested on Linux 6.18 (WSL2). Kernels before 6.3 reject `MFD_EXEC`, and the code then asks again
  without it; that path has not run on a real old kernel.
- **Dependencies:** none. The test project uses [Iced](https://github.com/icedland/iced) (MIT) as
  the reference every `X64Assembler` form is checked against: the same bytes, or, where ours is a
  shorter form, the same instruction once decoded.

## Where it sits

In the CPU layer beside `RetroCore.CPU.Base`, below the CPU packages that use it.
It depends on nothing in this repository.

## License

MIT License - see [LICENSE](LICENSE)
