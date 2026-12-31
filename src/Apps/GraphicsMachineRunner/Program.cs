//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// Generic SDL3 front-end for any RetroCoreLabs Emulation machine.
//
// THIS RUNNER HAS NO COMPILE-TIME DEPENDENCY ON ANY SPECIFIC MACHINE. It
// compiles against the abstract surfaces only (Abstractions, Common,
// Machines.Base) + SDL3. Concrete machines are loaded at runtime from a DLL
// path supplied by the user — Assembly.LoadFrom picks up the machine and the
// runner queries it through the capability interfaces:
//
//   • IGraphicsMachine → display chip (framebuffer + capabilities)
//   • IInputMachine    → keyboard events
//   • IAudioMachine    → sound mixer, played by Sdl3AudioOutput
//
// Usage:
//   graphicsmachinerun --dll <path> [--machine <name>] [machine-specific args]
//   graphicsmachinerun --dll <path> --list
//
// Examples:
//   graphicsmachinerun --dll Tiki100.dll --floppy=0=disk.dsk
//   graphicsmachinerun --dll AppleII.dll --monitor-rom=appleII.rom
//

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using RetroCore.Abstractions.Chips;
using RetroCore.Abstractions.Input;
using RetroCore.Abstractions.Machines;
using RetroCore.Common;
using RetroCore.Hosting;
using RetroCore.Hosting.Gamepads;
using RetroCore.Machines.Base;
using RetroCore.UI.Sdl3;
using RetroCore.Tools.GraphicsMachineRunner;
using SDL3;

internal static class Program
{
    // ~17,000 instructions per frame × 60 Hz ≈ 1.02 Mhz — matches Apple II real
    // speed (the 6502 at 1.022 MHz averages one instruction per CPU cycle in
    // our emulation approximation). Machines with faster CPUs (Z80 @ 4-6 MHz,
    // etc.) are still audio-driven at this pace for now; bumping is cheap if
    // a future machine needs it. Running at real speed matters for audio:
    // 1-bit speaker pushes ~44,100 samples/sec at real speed, which matches
    // what the sound device takes. Slower emulation underruns the
    // ring buffer and produces silence.
    private const int InstructionsPerFrame = 17000;
    private const int TargetFrameMs = 17;              // ~60 Hz.
    private const int StatusWindowWidth = 640;
    private const int StatusWindowHeight = 200;

    private static int Main(string[] args)
    {
        Logger.EnableLogger(Logger.LogLevel.Machine, Logger.LogDestination.Console);

        string? dllPath = null;
        string? machineName = null;
        bool listOnly = false;
        // Input mode toggle:
        //   text   (default) — SDL text input is enabled, the machine receives
        //                      layout-correct characters as typed. Shift+2
        //                      on a Norwegian keyboard gives `"` (which is
        //                      what the physical key cap says), AltGr+2 gives
        //                      `@`. Right choice for typing into BASIC /
        //                      Monitor / CP/M and for clipboard pastes.
        //   matrix          — SDL text input is NOT enabled; the machine only
        //                      sees HostKey via KeyDown/KeyUp. Physical key
        //                      position maps directly — Shift+2 always sends
        //                      whatever the machine assigns to its D2 cell
        //                      (US layout), regardless of host layout. Right
        //                      choice for games that bind to key positions
        //                      (Lode Runner, Choplifter, etc.).
        bool textInputEnabled = true;
        List<string> machineArgs = new List<string>(args.Length);

        for (int i = 0; i < args.Length; i++)
        {
            string a = args[i];

            if (TryConsumeValued(a, args, ref i, "--dll", out string? dllVal)) { dllPath = dllVal; continue; }
            if (TryConsumeValued(a, args, ref i, "--machine", out string? mVal)) { machineName = mVal; continue; }
            if (TryConsumeValued(a, args, ref i, "--input", out string? iVal) && iVal != null)
            {
                if (iVal.Equals("text", StringComparison.OrdinalIgnoreCase)) textInputEnabled = true;
                else if (iVal.Equals("matrix", StringComparison.OrdinalIgnoreCase)) textInputEnabled = false;
                else Console.Error.WriteLine($"warning: --input='{iVal}' unrecognised; keeping default (text). Use 'text' or 'matrix'.");
                continue;
            }

            if (a.Equals("--list", StringComparison.OrdinalIgnoreCase)) { listOnly = true; continue; }
            if (a.Equals("--help", StringComparison.OrdinalIgnoreCase) || a == "-h" || a == "/?")
            {
                PrintUsage();
                return 0;
            }
            machineArgs.Add(a);
        }

        if (string.IsNullOrWhiteSpace(dllPath))
        {
            Console.Error.WriteLine("error: --dll <path> is required. The runner has no built-in machines — load one at runtime.");
            PrintUsage();
            return 1;
        }

        string fullDllPath = Path.GetFullPath(dllPath);
        if (!File.Exists(fullDllPath))
        {
            Console.Error.WriteLine($"error: DLL not found: {fullDllPath}");
            return 2;
        }

        Assembly machineAssembly;
        try
        {
            machineAssembly = Assembly.LoadFrom(fullDllPath);
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"error: failed to load assembly '{fullDllPath}': {ex.Message}");
            return 3;
        }

        List<(Type Type, MachineAttribute Attr)> machines = DiscoverMachines(machineAssembly);

        if (listOnly)
        {
            ListMachines(machineAssembly, machines);
            return 0;
        }

        if (machines.Count == 0)
        {
            Console.Error.WriteLine($"error: no [Machine]-attributed MachineBase subclass found in {machineAssembly.GetName().Name}.");
            return 4;
        }

        (Type machineType, MachineAttribute descriptor) = SelectMachine(machines, machineName);

        MachineBase? machine = TryInstantiate(machineType);
        if (machine == null) return 5;

        if (machine is IConfigurableMachine configurable && machineArgs.Count > 0)
        {
            configurable.ConfigureFromArgs(machineArgs.ToArray());
        }

        machine.Reset();

        IGraphicsMachine? gm = machine as IGraphicsMachine;
        IInputMachine? im = machine as IInputMachine;
        IAudioMachine? am = machine as IAudioMachine;

        int nativeWidth, nativeHeight, windowXScale, windowYScale;
        if (gm != null)
        {
            DisplayCapabilities caps = gm.Display.Capabilities;
            nativeWidth = caps.Width > 0 ? caps.Width : Math.Max(descriptor.ScreenWidth, StatusWindowWidth);
            nativeHeight = caps.Height > 0 ? caps.Height : Math.Max(descriptor.ScreenHeight, StatusWindowHeight);
            windowXScale = descriptor.XFactor > 0 ? descriptor.XFactor : Math.Max(1, caps.ScaleFactor);
            windowYScale = descriptor.YFactor > 0 ? descriptor.YFactor : Math.Max(1, caps.ScaleFactor);
        }
        else
        {
            nativeWidth = StatusWindowWidth;
            nativeHeight = StatusWindowHeight;
            windowXScale = 1;
            windowYScale = 1;
        }

        int windowWidth = nativeWidth * windowXScale;
        int windowHeight = nativeHeight * windowYScale;
        string windowTitle = string.IsNullOrWhiteSpace(descriptor.WindowTitle) ? machineType.Name : descriptor.WindowTitle;

        if (!SDL.Init(SDL.InitFlags.Video | SDL.InitFlags.Events))
        {
            Console.Error.WriteLine($"SDL_Init failed: {SDL.GetError()}");
            return 1;
        }

        IntPtr window = SDL.CreateWindow(windowTitle, windowWidth, windowHeight, 0);

        if (window == IntPtr.Zero) { Console.Error.WriteLine($"SDL_CreateWindow failed: {SDL.GetError()}"); SDL.Quit(); return 1; }
        SDL.SetWindowPosition(window, (int)SDL.WindowPosCentered(), (int)SDL.WindowPosCentered());

        // null: the first way to draw that works here, the graphics card or else the processor.
        IntPtr renderer = SDL.CreateRenderer(window, null);
        if (renderer == IntPtr.Zero) { Console.Error.WriteLine($"SDL_CreateRenderer failed: {SDL.GetError()}"); SDL.DestroyWindow(window); SDL.Quit(); return 1; }

        // Enable text input events when the user wants layout-correct text
        // input. Skipped in matrix mode so games that rely on physical key
        // positions aren't confused by duplicate character events.
        if (textInputEnabled)
        {
            SDL.StartTextInput(window);
            Console.WriteLine("[runner] Input mode: text (SDL text input enabled — Nordic / other layouts deliver layout-correct characters).");
        }
        else
        {
            SDL.StopTextInput(window);
            Console.WriteLine("[runner] Input mode: matrix (SDL text input disabled — physical key position drives the machine).");
        }

        IntPtr texture = SDL.CreateTexture(
            renderer,
            SDL.PixelFormat.ARGB8888,
            SDL.TextureAccess.Streaming,
            nativeWidth, nativeHeight);
        if (texture == IntPtr.Zero) { Console.Error.WriteLine($"SDL_CreateTexture failed: {SDL.GetError()}"); SDL.DestroyRenderer(renderer); SDL.DestroyWindow(window); SDL.Quit(); return 1; }
        // Sharp dots; SDL3 smooths a stretched picture unless told not to.
        SDL.SetTextureScaleMode(texture, SDL.ScaleMode.Nearest);

        // The same sound output as retrocore-cli and the window program.
        using Sdl3AudioOutput sound = new Sdl3AudioOutput();
        if (am != null)
        {
            AudioPump pump = new AudioPump();
            pump.SetMixer(am.Mixer);
            sound.Start(pump);
            if (sound.IsRunning) Console.WriteLine($"Audio: {sound.DeviceText}");
            else Console.Error.WriteLine($"{sound.LastError} — running without sound.");
        }

        Console.WriteLine($"=== {windowTitle} ({machineType.Name} from {Path.GetFileName(fullDllPath)}) ===");
        Console.WriteLine($"Window: {windowWidth}x{windowHeight} ({windowXScale}x{windowYScale} of {nativeWidth}x{nativeHeight})");
        Console.WriteLine($"Capabilities: graphics={gm != null} input={im != null} audio={am != null}");
        Console.WriteLine("Press Shift+ESC to quit.");
        Console.WriteLine();

        uint[] startupFrame = new uint[nativeWidth * nativeHeight];
        for (int y = 0; y < nativeHeight; y++)
        {
            uint intensity = (uint)Math.Min(255, 0xFF - (y * 0xFF / Math.Max(1, nativeHeight)));
            uint col = 0xFF000000 | (intensity << 16) | (intensity << 8) | intensity;
            for (int x = 0; x < nativeWidth; x++)
                startupFrame[y * nativeWidth + x] = col;
        }
        UpdateTexture(texture, startupFrame, nativeWidth);
        SDL.RenderClear(renderer);
        SDL.RenderTexture(renderer, texture, IntPtr.Zero, IntPtr.Zero);
        SDL.RenderPresent(renderer);

        Stopwatch frameClock = Stopwatch.StartNew();
        Stopwatch diagClock = Stopwatch.StartNew();
        long totalInstructions = 0;
        long frameCount = 0;
        bool running = true;

        while (running)
        {
            while (SDL.PollEvent(out SDL.Event ev))
            {
                switch ((SDL.EventType)ev.Type)
                {
                    case SDL.EventType.Quit:
                        running = false;
                        break;
                    case SDL.EventType.KeyDown:
                        if (ev.Key.Key == SDL.Keycode.Escape
                            && (ev.Key.Mod & SDL.Keymod.Shift) != 0)
                        {
                            running = false;
                            break;
                        }
                        if (im != null)
                        {
                            HostKey downKey = Sdl3KeyTranslation.Translate(ev.Key.Key);
                            if (downKey != HostKey.None) im.KeyDown(MachineInputHelper.MachineKeyFor(downKey, machine));
                        }
                        break;
                    case SDL.EventType.KeyUp:
                        if (im != null)
                        {
                            HostKey upKey = Sdl3KeyTranslation.Translate(ev.Key.Key);
                            if (upKey != HostKey.None) im.KeyUp(MachineInputHelper.MachineKeyFor(upKey, machine));
                        }
                        break;
                    case SDL.EventType.TextInput:
                        // The text event comes after the key event with the
                        // layout-correct character the user actually typed
                        // (Nordic " when they press Shift+2 on a Norwegian
                        // keyboard, @ when they press AltGr+2, etc.). The
                        // decoding is in SdlTextInput.
                        if (im != null && textInputEnabled)
                        {
                            int cp = SdlTextInput.DecodeFirstCodepoint(in ev.Text);
                            if (cp > 0 && cp < 0x10000) im.TextInput((char)cp);
                        }
                        break;
                }
            }

            long executed = machine.Run(InstructionsPerFrame);
            totalInstructions += executed;
            frameCount++;

            if (diagClock.ElapsedMilliseconds >= 1000)
            {
                string status = $"{machineType.Name} PC=0x{machine.Cpu.CpuRegisters?.PC:X4} frames={frameCount} instr={totalInstructions}";
                SDL.SetWindowTitle(window, status);
                Console.WriteLine($"[t={frameCount / 50}s] {status}");
                diagClock.Restart();
            }

            if (gm != null)
            {
                uint[]? framebuffer = gm.Display.GetDisplayBuffer();
                if (framebuffer != null && framebuffer.Length >= nativeWidth * nativeHeight)
                {
                    UpdateTexture(texture, framebuffer, nativeWidth);
                }
            }

            SDL.RenderClear(renderer);
            SDL.RenderTexture(renderer, texture, IntPtr.Zero, IntPtr.Zero);
            SDL.RenderPresent(renderer);

            long elapsed = frameClock.ElapsedMilliseconds;
            if (elapsed < TargetFrameMs) SDL.Delay((uint)(TargetFrameMs - elapsed));
            frameClock.Restart();
        }

        sound.Stop();
        SDL.DestroyTexture(texture);
        SDL.DestroyRenderer(renderer);
        SDL.DestroyWindow(window);
        SDL.Quit();
        return 0;
    }

    private static bool TryConsumeValued(string token, string[] args, ref int i, string flag, out string? value)
    {
        // Accept both --flag=value and --flag value forms.
        if (token.StartsWith(flag + "=", StringComparison.OrdinalIgnoreCase))
        {
            value = token.Substring(flag.Length + 1);
            return true;
        }
        if (token.Equals(flag, StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
        {
            value = args[++i];
            return true;
        }
        value = null;
        return false;
    }

    private static unsafe void UpdateTexture(IntPtr texture, uint[] framebuffer, int nativeWidth)
    {
        fixed (uint* pixels = framebuffer)
        {
            SDL.UpdateTexture(texture, IntPtr.Zero, (IntPtr)pixels, nativeWidth * sizeof(uint));
        }
    }

    // ── Machine discovery (runtime-loaded DLL) ─────────────────────────────

    private static List<(Type, MachineAttribute)> DiscoverMachines(Assembly asm)
    {
        List<(Type, MachineAttribute)> result = new List<(Type, MachineAttribute)>();
        Type[] types;
        try { types = asm.GetTypes(); }
        catch (ReflectionTypeLoadException ex)
        {
            types = ex.Types.Where(t => t != null).Cast<Type>().ToArray();
        }

        foreach (Type t in types)
        {
            if (t.IsAbstract) continue;
            if (!typeof(MachineBase).IsAssignableFrom(t)) continue;
            MachineAttribute? attr = (MachineAttribute?)Attribute.GetCustomAttribute(t, typeof(MachineAttribute));
            if (attr == null) continue;
            result.Add((t, attr));
        }
        return result;
    }

    private static (Type, MachineAttribute) SelectMachine(List<(Type Type, MachineAttribute Attr)> machines, string? preferredName)
    {
        if (!string.IsNullOrWhiteSpace(preferredName))
        {
            foreach (var m in machines)
            {
                if (string.Equals(m.Attr.FolderName, preferredName, StringComparison.OrdinalIgnoreCase)
                    || string.Equals(m.Type.Name, preferredName, StringComparison.OrdinalIgnoreCase))
                {
                    return m;
                }
            }
            Console.Error.WriteLine($"warning: no machine named '{preferredName}' in the DLL; using the first registered machine.");
        }
        return machines[0];
    }

    private static MachineBase? TryInstantiate(Type type)
    {
        ConstructorInfo? ctor = type.GetConstructor(Type.EmptyTypes);
        if (ctor == null)
        {
            Console.Error.WriteLine($"error: {type.FullName} has no parameterless constructor. The generic runner requires one.");
            return null;
        }
        try
        {
            return (MachineBase?)ctor.Invoke(null);
        }
        catch (Exception ex)
        {
            Exception inner = ex.InnerException ?? ex;
            Console.Error.WriteLine($"error: failed to instantiate {type.FullName}: {inner.Message}");
            return null;
        }
    }

    private static void ListMachines(Assembly asm, List<(Type Type, MachineAttribute Attr)> machines)
    {
        Console.WriteLine($"Machines discovered in {asm.GetName().Name}:");
        if (machines.Count == 0)
        {
            Console.WriteLine("  (none — no [Machine]-attributed MachineBase subclass found)");
            return;
        }
        foreach (var m in machines)
        {
            Console.WriteLine($"  {m.Attr.FolderName,-16} ({m.Type.Name,-24}) {m.Attr.WindowTitle}");
        }
    }

    private static void PrintUsage()
    {
        Console.WriteLine("graphicsmachinerun — generic SDL3 front-end for RetroCoreLabs machines.");
        Console.WriteLine();
        Console.WriteLine("Usage:");
        Console.WriteLine("  graphicsmachinerun --dll <path>                [--machine <name>] [args...]");
        Console.WriteLine("  graphicsmachinerun --dll <path> --list");
        Console.WriteLine();
        Console.WriteLine("The runner has no built-in machines. Point --dll at the built machine");
        Console.WriteLine("assembly (e.g. RetroCore.Machines.AppleII.dll). If the DLL");
        Console.WriteLine("contains multiple machines, select one with --machine <FolderName>.");
        Console.WriteLine();
        Console.WriteLine("Options:");
        Console.WriteLine("  --input=text        (default) layout-correct characters via SDL text input.");
        Console.WriteLine("                      Right choice for typing into BASIC / Monitor / CP/M on");
        Console.WriteLine("                      non-US keyboards — Nordic Shift+2 gives `\"`, AltGr+2 `@`.");
        Console.WriteLine("  --input=matrix      physical key position only. Games that bind to key");
        Console.WriteLine("                      positions (Lode Runner etc.) want this; typing is US-only.");
        Console.WriteLine();
        Console.WriteLine("Examples:");
        Console.WriteLine("  graphicsmachinerun --dll Tiki100.dll --floppy=0=disk.dsk");
        Console.WriteLine("  graphicsmachinerun --dll AppleII.dll --monitor-rom=appleII.rom");
        Console.WriteLine("  graphicsmachinerun --dll AppleII.dll --input=matrix");
    }
}

// LINQ usage is confined to reflection-type discovery (cold path only).
namespace RetroCore.Tools.GraphicsMachineRunner
{
    internal static class LinqEnable { }
}
