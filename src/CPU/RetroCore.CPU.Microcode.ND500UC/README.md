# RetroCore.CPU.Microcode.ND500UC

The original Norsk Data ND-500 processor, emulated at the level of its microprogram. It runs Norsk Data's own
microprogram `CONT-STORE-10611`: 8192 words of 144 bits. One call of `Tick` runs one microword.

An ND-500 program runs the way it does on the machine: the microprogram reads the operands, does the arithmetic in
steps, sets the status bits and takes the traps. With a Norsk Data ND-100 beside it, it runs programs under the
SINTRAN III operating system.

Related packages:

- `RetroCore.CPU.ND500`: the same processor at the level of its instructions. It is much faster; use it to run programs.
- `RetroCore.CPU.Microcode.ND5000UC`: the microprogram of the later ND-5000, with words of 128 bits.

## What is in it

- `ControlStore`: the microprogram memory. It loads an image file and checks the parity bit of every word.
- `CpuND500UC`: the processor. `Regs` holds the registers, `State` the microprogram address, `ExecCount` how often each word ran.
- `IMicroMemory`: the memory the processor works on. `ArrayMicroMemory` is a simple one.
- `Nd3022Model`: a simple model of the interface to the ND-100, for tests without an ND-100.

The source follows the boards of the machine:

| Folder | Part of the machine |
|---|---|
| `src/Control1` | the two operand buses and where a result goes |
| `src/Control2` | the clock, the waits, the commands to the fetch unit |
| `src/Slice` | addresses and program counters |
| `src/Arithmetic` | shifts, multiply, divide and floating point, in the steps of the hardware |
| `src/PrefetchBoard` | fetch and decoding of instructions and operands |
| `src/MemoryManagement` | the way from a logical to a physical address |
| `src/Trap` | the trap board and the program status |
| `src/Trace` | records of what ran, for finding faults |

## Use

The microprogram is not in this package. The image has 147456 bytes: 18 for each word, the most significant first.

```csharp
ControlStore store = new ControlStore();
store.LoadImage("CONT-STORE-10611.DATA");

CpuND500UC cpu = new CpuND500UC(store);
cpu.Memory = new ArrayMicroMemory(1024 * 1024);

// From address 0 to the loop where the processor waits for the ND-100 (11014 to 11021 octal).
bool waiting = cpu.RunUntil(0x120C, 0x1211, 100000);
```

## What is missing

- The inside of the decimal unit. The instructions run their own microprogram, but there are no drawings of the two boards that do the decimal arithmetic, and nobody has read the
  chips with their program. That part is made from the rules in the reference manual (ND-05.009.4, chapter 17), NOT from design documents.
- Some values of the tables in the floating point unit could not be read from a real board. A few results differ
  from the real machine in the last bits because of that.
- No cache, and a wait for memory is not counted, so a program's time on the real machine cannot be measured here.

Any other microword that needs something that is not built stops with a `NotImplementedException` that names its address.

## Sources

- ND-05.012.01, ND-500 Micro Program Guide: the microword, the order of events, the conditions.
- ND-30.013.02, Test Micro Program Descriptions for ND-500: the codes of every field (appendix A).
- ND-05.009.4, ND-500 Reference Manual: the instructions.
- NEC-01, ND-500 course: the boards and the registers.
- Norsk Data's drawings of the processor boards.
