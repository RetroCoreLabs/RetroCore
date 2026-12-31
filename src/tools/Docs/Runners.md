# RetroCore Runners — MachineRunner & GraphicsMachineRunner

Two generic host applications that execute any RetroCoreLabs emulated machine DLL. You don't write a new runner when you add a new machine — you build the machine as a class library and let one of these pick it up.

- **MachineRunner** (`src/Apps/MachineRunner/`) — **console / TTY**. Stdin / stdout. No graphics. Right for CP/M, BBS-style serial machines, headless test harnesses.
- **GraphicsMachineRunner** (`src/Apps/GraphicsMachineRunner/`) — **SDL3 window**. Graphics, keyboard (with layout handling), audio. Right for Apple I/II, Tiki-100, C64, or anything with a display.

---

## Why two runners?

Because the host surface a machine needs is very different for a character-oriented 8080 running CP/M vs an Apple IIe with a 560×192 framebuffer, a speaker, and a keyboard that cares whether you're on a Norwegian layout. Instead of folding both into one executable with conditionals, each runner speaks to the subset of capabilities it cares about — and each machine DLL advertises which capabilities it implements via standard C# interfaces. Adding a new capability (network, joystick, printer) is an interface + runner extension, not a fork of the machine.

---

## What — architecture at a glance

```mermaid
graph TD
    subgraph Host["Host executables (Nuget/Tools/)"]
        CONSOLE["MachineRunner<br/>(console / TTY)"]
        GFX["GraphicsMachineRunner<br/>(SDL3 window)"]
    end

    subgraph Contracts["Capability interfaces (Machines.Base)"]
        IC["IConsoleMachine<br/>stdin / stdout"]
        ICFG["IConfigurableMachine<br/>--dll args..."]
        IG["IGraphicsMachine<br/>framebuffer"]
        II["IInputMachine<br/>KeyDown / KeyUp / TextInput"]
        IA["IAudioMachine<br/>ISoundMixer"]
    end

    subgraph Machines["Plug-in DLLs (Machines.*)"]
        APPLE2["AppleIIMachine"]
        APPLE1["AppleIMachine"]
        CPM["CPM80Machine"]
        CPMZ80["CpmZ80Machine"]
        TIKI["Tiki100Machine"]
    end

    CONSOLE -. loads at runtime .-> CPM
    CONSOLE -. loads at runtime .-> CPMZ80
    GFX -. loads at runtime .-> APPLE2
    GFX -. loads at runtime .-> APPLE1
    GFX -. loads at runtime .-> TIKI

    CPM --> IC
    CPMZ80 --> IC
    CPM --> ICFG
    APPLE2 --> IG
    APPLE2 --> II
    APPLE2 --> IA
    APPLE2 --> ICFG
    TIKI --> IG
    TIKI --> II
```

Each runner:
1. Takes a `--dll <path>` (graphics) or `<path.dll>` (console) argument.
2. Uses `Assembly.LoadFrom` to load the machine DLL at runtime — no compile-time reference.
3. Finds a concrete `MachineBase` subclass (optionally tagged with `[Machine]`) and instantiates it.
4. Queries via `is IFoo` to discover which capabilities it implements, and wires only those.
5. Forwards remaining command-line args through `IConfigurableMachine.ConfigureFromArgs(string[])`.

This means the same executable runs the Apple II and the Tiki-100 and a future C64, and they all receive their `--rom=`, `--disk=`, `--floppy=` flags without the runner knowing what any of those mean.

---

## MachineRunner — console runner

For character-oriented machines. The host terminal becomes the machine's console / serial port.

### How it wires up

```mermaid
sequenceDiagram
    participant User
    participant Shell as Host shell (stdin/stdout)
    participant Runner as MachineRunner
    participant Machine as MachineBase (DLL)
    participant CPU

    User->>Shell: machinerun CPM80.dll -- ./zork ZORK1.COM
    Shell->>Runner: args[]
    Runner->>Machine: Assembly.LoadFrom + new()
    Runner->>Machine: is IConfigurableMachine -> ConfigureFromArgs
    Runner->>Machine: is IConsoleMachine -> wire callbacks
    Runner->>Machine: Reset()

    loop Run loop until halted / Ctrl-C
        Runner->>Machine: Run(N)
        Machine->>CPU: ExecuteOne * N
        CPU-->>Machine: OnConsoleWrite(byte)
        Machine-->>Shell: Console.Write(byte)
        CPU->>Machine: read input?
        Machine->>Shell: ConsoleInputProvider()
        Shell-->>User: blocks for key
        User-->>Shell: key
        Shell-->>Machine: byte
    end
```

### How to use

```
# CP/M 8080 running Zork from a host folder
machinerun Machines.CPM80.dll -- ./zork ZORK1.COM

# CP/M Z80 with mounted disks
machinerun Machines.CpmZ80.dll -- --dir disks --disk 0=Disk0.dsk
```

The arg conventions after `--` are machine-specific and parsed by the machine itself via `IConfigurableMachine.ConfigureFromArgs`. The runner never looks at them.

Exit with `Ctrl-C` or let the machine halt (CP/M `BIOS BOOT`, JAM opcode, etc.).

---

## GraphicsMachineRunner — SDL3 runner

For visual machines. Opens an SDL3 window, pumps keyboard / mouse / audio, drives the machine ~60 times a second.

### How it wires up

```mermaid
graph LR
    subgraph SDL["SDL3 event loop"]
        EVT[PollEvent]
        VID[Renderer]
        AUD[Audio callback<br/>on separate thread]
    end

    subgraph Runner["GraphicsMachineRunner"]
        MAIN[Main loop<br/>~60 Hz]
        XLAT[SdlKeyTranslation<br/>SDLK -> HostKey]
        TXT[SdlTextInput<br/>UTF-8 decode]
    end

    subgraph Machine["Machine DLL"]
        KB[IInputMachine<br/>KeyDown / KeyUp / TextInput]
        GR[IGraphicsMachine<br/>Display.GetDisplayBuffer]
        AU[IAudioMachine<br/>Mixer]
        CPU[Run - N instr / frame]
    end

    EVT --SDL_KEYDOWN/UP--> XLAT --> KB
    EVT --SDL_TEXTINPUT--> TXT --> KB
    MAIN --N instructions--> CPU
    GR --uint32 ARGB--> VID
    AU --stereo float--> AUD
```

### Key wiring

The interesting part is keyboard input. Every PC sees the same `HostKey` enum, but what a key *types* depends on the host's layout (US, Nordic, German, French …). The runner has two modes so users can pick the right one:

```mermaid
graph TD
    START([User presses key]) --> MODE{--input=?}
    MODE -->|text, default| T1[SDL_TEXTINPUT enabled]
    MODE -->|matrix| M1[SDL_TEXTINPUT disabled]

    T1 --> T2[SDL fires SDL_KEYDOWN]
    T1 --> T3[SDL fires SDL_TEXTINPUT<br/>after KEYDOWN for printables]
    T2 --> T4[KeyDown HostKey]
    T3 --> T5[TextInput char]
    T4 --> T6[Machine latches US-layout default<br/>for physical key]
    T5 --> T7[Machine latches layout-correct char<br/>OVERRIDES T6 before CPU reads]

    M1 --> M2[SDL fires SDL_KEYDOWN only]
    M2 --> M3[KeyDown HostKey]
    M3 --> M4[Machine latches US-layout default<br/>stays — no override]
```

**`--input=text`** (default) is what most users want for typing — your `"`, `@`, `[`, `ø` all land in the emulated machine exactly as printed on your PC's key caps. Shift+2 on a Norwegian keyboard produces `"`. AltGr+2 produces `@`.

**`--input=matrix`** is for games that bind to physical positions (Lode Runner, Choplifter). Every PC behaves like a US keyboard.

Machine-specific key conventions (Apple II CTRL-C = `0x03`, Apple IIe Open Apple = paddle button 0, etc.) live **in the machine**, not in the runner. See the XML-doc table on each machine's `IInputMachine.KeyDown` for the full mapping.

### Audio pipeline

```mermaid
graph LR
    CPU[CPU executes<br/>STA $C030] -->|Click| SPK[AppleIISpeaker]
    SPK -->|PushSample| MIX[SoundMixer<br/>per-chip ring buffers]
    MIX -.->|Render<br/>called by SDL audio thread| CB[Runner AudioCallback]
    CB --> OUT[SDL audio device<br/>44.1 kHz stereo F32]
    OUT --> HW[Host speakers]
```

- Machine's run loop pushes samples at 44.1 kHz (a scaled accumulator fires `EmitSample` every ~23 CPU cycles).
- SDL audio thread pulls mixed stereo frames via `Mixer.Render` at its own cadence — the ring buffer absorbs the rate difference.
- Machines that don't implement `IAudioMachine` run silently; the runner skips opening the audio device.

---

## Building

From the repo root:

```
# Console runner
cd src/Apps/MachineRunner && dotnet build

# Graphics runner (depends on SDL3 wrapper)
cd src/Apps/GraphicsMachineRunner && dotnet build
```

Each machine package builds the same way:

```
cd src/Machines/Apple/RetroCore.Machines.AppleII && dotnet build
```

The built machine DLL lands under `src/bin/Debug/net9.0/` and is loaded at runtime by either runner.

---

## How to use — concrete recipes

### Apple II (graphics)

From `src/Apps/GraphicsMachineRunner/`:

```
# An Apple II+; its ROM is found in Documents/RetroCore/Machines/AppleII/ROMs/
run-appleii.bat

# An Apple IIe (APPLE2E.ROM 32 KB)
run-appleii.bat iie

# An Apple II+ with apple.rom
run-appleii.bat ii+

# Explicit path
run-appleii.bat --rom="C:\ROMs\apple.rom"

# Matrix input mode for position-sensitive games
run-appleii.bat iie --input=matrix
```

Default input mode is `text`. On a Norwegian keyboard this means:

| Key | Produces |
|---|---|
| Shift+2 | `"` (Norwegian layout) |
| AltGr+2 | `@` |
| AltGr+7 | `{` |
| CTRL-C | `0x03` — breaks a running BASIC program |
| CTRL-G | `0x07` — rings the speaker bell |
| Left Alt | Open Apple (paddle button 0, `$C061`) |
| Right Alt | Solid Apple (paddle button 1, `$C062`) |
| Shift+ESC | exits the runner |

### Apple I (graphics)

```
run-applei.bat
```

### CP/M 8080 (console)

From a shell with the CP/M machine DLL built:

```
# Run Zork from a host folder (no disk images)
machinerun Machines.CPM80.dll -- ./zork ZORK1.COM

# Verify a test case
machinerun Machines.CPM80.dll -- ./tests 8080PRE.COM
```

### CP/M Z80 with mounted disks (console)

```
machinerun Machines.CpmZ80.dll -- --dir disks --disk 0=Disk0.dsk --disk 1=DataDisk.dsk
```

---

## Adding a new machine

A new machine shows up in either runner automatically once it:

1. Builds as a class library targeting `net9.0`.
2. Contains a single `MachineBase` subclass (or multiple, in which case use `--type <Class>` on `machinerun` or `--machine <FolderName>` on `graphicsmachinerun` to pick).
3. Declares a parameterless constructor so the runner can instantiate via reflection.
4. Implements whichever of `IConsoleMachine`, `IGraphicsMachine`, `IInputMachine`, `IAudioMachine`, `IConfigurableMachine` apply. Missing capabilities are silently skipped.

Optional but recommended: decorate the class with `[Machine(FolderName = "...", WindowTitle = "...", ScreenWidth = W, ScreenHeight = H)]` so the graphics runner knows the window geometry. Otherwise it falls back to a default.

---

## Related files

| Path | Purpose |
|---|---|
| `src/Apps/MachineRunner/Program.cs` | Console runner main. |
| `src/Apps/GraphicsMachineRunner/Program.cs` | SDL3 runner main + event loop + audio callback. |
| `src/Apps/GraphicsMachineRunner/SdlKeyTranslation.cs` | SDL keycode → `HostKey` map (Nordic-aware). |
| `src/Apps/GraphicsMachineRunner/SdlTextInput.cs` | Isolated UTF-8 decode for `SDL_TEXTINPUT`. |
| `src/Core/RetroCore.Machines.Base/src/IConsoleMachine.cs` | `stdin/stdout` capability contract. |
| `src/Core/RetroCore.Machines.Base/src/IGraphicsMachine.cs` | Framebuffer capability contract. |
| `src/Core/RetroCore.Machines.Base/src/IInputMachine.cs` | Keyboard capability contract (KeyDown/KeyUp/TextInput). |
| `src/Core/RetroCore.Machines.Base/src/IAudioMachine.cs` | Audio capability contract (`ISoundMixer`). |
| `src/Core/RetroCore.Machines.Base/src/IConfigurableMachine.cs` | `ConfigureFromArgs` capability contract. |
