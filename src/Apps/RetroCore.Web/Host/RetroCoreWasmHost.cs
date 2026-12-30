//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Net.Http;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using RetroCore.CPU.Base;
using RetroCore.CPU.Base.Registers;
using RetroCore.Debugger.Abstractions;
using RetroCore.Debugger.Dap.Server;
using RetroCore.Debugger.Dap.Server.Breakpoints;
using RetroCore.Commands.Abstractions;
using RetroCore.Hosting.Abstractions;
using RetroCore.Hosting.Machines.Bootstrap;
using RetroCore.Abstractions.Machines;
using RetroCore.Abstractions.Machines.Console;
using RetroCore.Abstractions.Storage;
using RetroCore.Hosting.Drop;
using RetroCore.Hosting.VirtualKeyboard;
using RetroCore.Hosting.Machines.Catalogue;
using RetroCore.Hosting.Machines.Session;
using RetroCore.Abstractions.Chips;
using RetroCore.Abstractions.Input;
using RetroCore.Abstractions.Paths;
using RetroCore.Hosting;
using RetroCore.Machines.Base;

namespace RetroCore.Hosting.Machines.Wasm
{
    /// <summary>
    /// The single composition root the Blazor shell talks to — the browser sibling of the Avalonia
    /// host's <c>RetroCoreHost</c>.
    /// </summary>
    /// <remarks>
    /// <para>
    /// It owns the UI-neutral <see cref="EmulationEngine"/> and the reusable
    /// <see cref="MachineCatalogue"/> / <see cref="MachineSession"/> building blocks, wiring them
    /// together exactly as the Avalonia and SDL2 hosts do, with two browser-mandated differences:
    /// </para>
    /// <list type="bullet">
    ///   <item><description>
    ///     The engine is NOT started on a background thread (the browser has none). The shell drives it
    ///     one frame at a time from <c>requestAnimationFrame</c> by calling <see cref="TickFrame"/>.
    ///   </description></item>
    ///   <item><description>
    ///     The catalogue scans only the already-loaded assemblies (empty discovery-path list) and the
    ///     session instantiates machines through <see cref="WasmMachineFactory"/> — no
    ///     <c>Assembly.LoadFrom</c>, no directory scan, no file system.
    ///   </description></item>
    /// </list>
    /// <para>
    /// The DAP debugger, CLI scripting and the embedded console are deliberately NOT wired here: they
    /// depend on TCP sockets / file I/O that the sandbox forbids. They can be layered on later behind a
    /// browser-safe transport without changing this root.
    /// </para>
    /// </remarks>
    public sealed class RetroCoreWasmHost : IDisposable
    {
        /// <summary>
        /// Fixed MEMFS root the machines resolve all user assets under (given to <c>RetroCorePaths.UseFolders</c>). A
        /// unix-style absolute path because the browser runtime's filesystem (Emscripten MEMFS) is unix-style.
        /// </summary>
        public const string AssetRoot = "/retrocore";

        /// <summary>The UI-neutral engine running the attached machine, ticked from the shell's RAF loop.</summary>
        private readonly EmulationEngine _engine;

        /// <summary>
        /// The one debug session: the engine's debug gate (the debugger window), the CLI's
        /// cpu.* / break.* / mem.* commands and the dap.* module all act on it, as in the Avalonia host.
        /// </summary>
        private readonly DapDebugSession _dapSession;

        /// <summary>
        /// The machine-console surface, shared with the desktop hosts. For a machine with console
        /// ports and no framebuffer (the RISC-V machines, CP/M, ND-100) it attaches a VT100
        /// renderer whose picture stands in for the missing display, and names the port typed keys
        /// go to. Without it such a machine showed a black canvas in the browser.
        /// </summary>
        private readonly RetroCore.Hosting.Machines.Console.ConsoleAutoAttach _consoleAttach = new RetroCore.Hosting.Machines.Console.ConsoleAutoAttach();

        /// <summary>Discovered machines, scanned from the loaded assemblies the Blazor app references.</summary>
        private readonly MachineCatalogue _catalogue;

        /// <summary>Atomic attach/detach/switch of the active machine.</summary>
        private readonly MachineSession _session;

        /// <summary>The browser canvas surface satisfying the <see cref="IDisplaySurface"/> contract.</summary>
        private readonly BlazorDisplaySurface _surface;

        /// <summary>Plays on-screen virtual-keyboard presses into the same input queue as the physical keyboard.</summary>
        private readonly VirtualKeyboardController _virtualKeyboard;

        /// <summary>Fetches bundled ROMs into MEMFS on demand (per machine, not all at startup).</summary>
        private readonly WasmRomStager _stager;

        /// <summary>Buffers CLI command output for the Console / CLI panel.</summary>
        private readonly WasmConsoleSink _console = new WasmConsoleSink();

        /// <summary>The wired CLI command stack (dispatcher + context), built lazily on first use.</summary>
        private CliBootstrapResult? _cli;

        /// <summary>Whether CLI init has been attempted (so a failed build isn't retried every call).</summary>
        private bool _cliInitTried;

        /// <summary>Reused RGBA scratch buffer for <see cref="TryRenderFrame"/> (grows with resolution; no per-frame alloc).</summary>
        private byte[] _rgba = Array.Empty<byte>();

        /// <summary>Reused interleaved-stereo float scratch for <see cref="PullAudio"/> (no per-frame alloc).</summary>
        private float[] _audioFloats = Array.Empty<float>();

        /// <summary>Reused byte view of <see cref="_audioFloats"/> handed to JS (4 bytes per float).</summary>
        private byte[] _audioBytes = Array.Empty<byte>();

        /// <summary>Retained backing streams for mounted images (the machine does not own them); key = slot|unit.</summary>
        private readonly Dictionary<string, MemoryStream> _mountStreams = new Dictionary<string, MemoryStream>(StringComparer.Ordinal);

        /// <summary>
        /// Builds the host: creates the engine (idle, no thread), scans the catalogue, and keeps the
        /// engine's attached machine in lock-step with the session.
        /// </summary>
        /// <param name="machineAssemblyNames">
        /// The simple names of the machine packages the Blazor app references (for example
        /// <c>RetroCore.Machines.C64</c>). They are force-loaded by name before the
        /// catalogue scans, because the browser runtime loads assemblies lazily AND the C# compiler may
        /// elide a referenced assembly the app never touches in code — either way the package would be
        /// invisible to the catalogue's <c>AppDomain.CurrentDomain.GetAssemblies()</c> scan. Loading by
        /// name works regardless: a <c>ProjectReference</c>'d DLL is always in the published boot set.
        /// May be <see langword="null"/> or empty (no machines pre-loaded).
        /// </param>
        /// <param name="http">
        /// The app's <see cref="HttpClient"/> (base address = app origin), used to fetch bundled ROMs into
        /// MEMFS on demand via <see cref="StageMachineAssetsAsync"/>.
        /// </param>
        public RetroCoreWasmHost(HttpClient http, IReadOnlyList<string>? machineAssemblyNames = null)
        {
            _stager = new WasmRomStager(http);

            // Point RetroCorePaths at a fixed MEMFS root BEFORE anything reads it. This must happen before
            // any machine is constructed: RetroCorePaths.GetRoot() returns the folders given here first,
            // so the machines (a) never hit the platform GetFolderPath branch that throws
            // PlatformNotSupportedException in the browser, and (b) look for ROMs/media under this MEMFS
            // tree, which WasmRomStager populates from the bundled assets. (Until 2026-12-04 this set the
            // RETROCORE_ROOT environment variable, which nothing reads any more.)
            RetroCorePaths.UseFolders(AssetRoot, AssetRoot);

            // One DAP session inside the page. The browser cannot open its TCP listener, but the
            // session itself needs no network: the debugger window and the CLI's debugger commands
            // send it requests in-process. Shared with the engine's debug gate so both act on one
            // session, as the Avalonia host does.
            _dapSession = new DapDebugSession();
            _engine = new EmulationEngine(_dapSession);

            // The dap.* module attaches the session to each machine the session attaches. The
            // catalogue's module scan reads the loaded assemblies, and the browser loads them lazily:
            // touching a type here loads the package before EnsureCli scans.
            System.Console.WriteLine("[RetroCore] debugger commands from " + typeof(RetroCore.Debugger.Dap.Cli.DapCommandModule).Assembly.GetName().Name);
            _surface = new BlazorDisplaySurface();

            // On-screen keyboard writes into the same lock-free input queue as the physical keyboard.
            _virtualKeyboard = new VirtualKeyboardController(_engine.Input);

            // Empty discovery-path list → MachineCatalogue.Rescan does ONLY its AppDomain scan, which is
            // the browser-safe half (no Directory.GetFiles / Assembly.LoadFrom over a file system).
            _catalogue = new MachineCatalogue(Array.Empty<string>());

            // Resolve machine types from the loaded assemblies instead of LoadFrom-ing a DLL path.
            _session = new MachineSession(WasmMachineFactory.Create());

            // Any attach path (a gallery click → BootMachine) flows through these so the engine and the
            // canvas surface stay in step with the session — same pattern as RetroCoreHost.
            _session.OnAttached += OnSessionAttached;
            _session.OnDetached += OnSessionDetached;

            // Blazor/Mono loads referenced assemblies lazily, so the machine packages may not be in the
            // AppDomain yet when the catalogue scans (it reads AppDomain.CurrentDomain.GetAssemblies()).
            // Force them in first, otherwise the catalogue would come up empty in the browser.
            EnsureMachineAssembliesLoaded(machineAssemblyNames);
            _catalogue.Rescan();

            // Build the CLI now (not lazily): its MachineAttachmentInfo must subscribe to the session
            // BEFORE any machine boots, otherwise the Chips / Display views (which read that attach-info)
            // miss the already-attached machine. The scope bug that once made startup look slow is fixed;
            // init is fast. Guarded inside EnsureCli so a failure can't break the front end.
            EnsureCli();
        }

        /// <summary>
        /// Builds the shared CLI command stack on first use (lazy — its reflection module discovery is too
        /// costly to run at startup, and most sessions never open the CLI). Wired onto OUR session +
        /// catalogue + engine so the embedded CLI and the GUI drive the same machine. Guarded so a CLI
        /// failure never breaks the front end.
        /// </summary>
        private void EnsureCli()
        {
            if (_cliInitTried)
            {
                return;
            }

            _cliInitTried = true;
            try
            {
                _cli = CliIntegrationBootstrap.Create(new CliBootstrapOptions
                {
                    OutputSink = _console,
                    Prompter = new WasmNullPrompter(),
                    DisplaySurface = _surface,
                    Session = _session,
                    Catalogue = _catalogue,
                    ExtraServices = new object[] { _engine.PasteQueue, _dapSession, _consoleAttach },
                });
            }
            catch (Exception ex)
            {
                System.Console.WriteLine("[RetroCore] CLI init failed: " + ex);
                _cli = null;
            }
        }

        /// <summary>Gets the emulation engine driving the attached machine.</summary>
        /// <value>The UI-neutral <see cref="EmulationEngine"/>.</value>
        public EmulationEngine Engine => _engine;

        /// <summary>Gets the discovered machine catalogue.</summary>
        /// <value>The <see cref="IMachineCatalogue"/> of available machines.</value>
        public IMachineCatalogue Catalogue => _catalogue;

        /// <summary>Gets the active machine session.</summary>
        /// <value>The <see cref="IMachineSession"/>.</value>
        public IMachineSession Session => _session;

        /// <summary>Gets the browser display surface for the attached machine.</summary>
        /// <value>The <see cref="BlazorDisplaySurface"/>.</value>
        public BlazorDisplaySurface Surface => _surface;

        /// <summary>
        /// Advances the emulation by one frame. The shell calls this once per <c>requestAnimationFrame</c>.
        /// </summary>
        /// <remarks>
        /// Idle and harmless when no machine is attached. This replaces the background-thread
        /// <see cref="EmulationEngine.Start"/> used by the desktop hosts. The engine governs to the wall
        /// clock and returns how many emulated frames it actually advanced (0 when called faster than the
        /// frame rate, e.g. on a high-refresh display), so the shell only redraws / pulls audio when real.
        /// </remarks>
        /// <returns>The number of emulated frames advanced this call.</returns>
        public int TickFrame()
        {
            // console.paste drips into the console port a few bytes per frame, as in the desktop hosts.
            _consoleAttach.TickPaste();
            return _engine.TickFrame();
        }

        /// <summary>
        /// Fetches just this machine's bundled ROMs into MEMFS, on demand, immediately before booting it
        /// (rather than downloading every machine's assets at app startup).
        /// </summary>
        /// <remarks>
        /// Resolves the machine's <c>[Machine].FolderName</c> from its type, then stages only the manifest
        /// entries under <c>Machines/&lt;FolderName&gt;/</c>. Idempotent — already-staged files are skipped,
        /// so re-booting the same machine costs nothing. Must complete before <see cref="BootMachine"/> so
        /// the ROMs exist when the machine constructor reads them.
        /// </remarks>
        /// <param name="machineId">The catalogue id of the machine about to boot.</param>
        /// <returns>The number of ROM files newly fetched into MEMFS.</returns>
        public async Task<int> StageMachineAssetsAsync(string machineId)
        {
            MachineCatalogueEntry? entry = _catalogue.FindById(machineId);
            if (entry == null)
            {
                return 0;
            }

            Type? type = WasmMachineFactory.ResolveType(entry.MachineTypeFullName);
            MachineAttribute? attr = type != null
                ? (MachineAttribute?)Attribute.GetCustomAttribute(type, typeof(MachineAttribute))
                : null;

            string? folder = attr != null && !string.IsNullOrEmpty(attr.FolderName) ? attr.FolderName : null;
            if (folder == null)
            {
                return 0;
            }

            return await _stager.StageAsync(AssetRoot, "Machines/" + folder + "/").ConfigureAwait(false);
        }

        /// <summary>
        /// Boots (or switches to) a machine by its catalogue id.
        /// </summary>
        /// <param name="machineId">The <c>[Machine]</c> id, for example <c>c64</c> or <c>bbcmicro</c>.</param>
        /// <returns>
        /// <see langword="true"/> when the machine attached/switched; <see langword="false"/> when no
        /// catalogue entry matches the id.
        /// </returns>
        public bool BootMachine(string machineId)
        {
            MachineCatalogueEntry? entry = _catalogue.FindById(machineId);
            if (entry == null)
            {
                return false;
            }

            // Re-booting the machine already running is a no-op (mirrors machine.start semantics).
            if (_session.IsAttached && _session.CurrentEntry != null
                && string.Equals(_session.CurrentEntry.Id, entry.Id, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            // Switch performs an atomic detach-old + attach-new; Attach is for the cold (nothing-yet) case.
            if (_session.IsAttached)
            {
                _session.Switch(entry);
            }
            else
            {
                _session.Attach(entry);
            }

            return true;
        }

        /// <summary>
        /// Pulls the most recent video frame, if a new one has been published since the last call, and
        /// converts it to the tightly-packed RGBA byte layout an HTML canvas <c>putImageData</c> expects.
        /// </summary>
        /// <param name="rgba">
        /// On a fresh frame, receives the reused RGBA buffer (4 bytes per pixel, row-major, top-left
        /// origin). The same array instance is reused across calls — copy it out if you must retain it.
        /// </param>
        /// <param name="width">On a fresh frame, the frame width in pixels.</param>
        /// <param name="height">On a fresh frame, the frame height in pixels.</param>
        /// <returns>
        /// <see langword="true"/> when a new frame was available and written to <paramref name="rgba"/>;
        /// <see langword="false"/> when nothing new has been published (the shell should keep the canvas as-is).
        /// </returns>
        public bool TryRenderFrame(out byte[] rgba, out int width, out int height)
        {
            // The engine publishes ARGB (0xAARRGGBB) words via a lock-free triple buffer. Canvas ImageData
            // wants R,G,B,A bytes in that order, so swizzle per channel with shifts (endian-independent).
            if (!_engine.Frames.TryConsume(out uint[]? argb, out width, out height) || argb == null)
            {
                rgba = _rgba;
                return false;
            }

            int pixels = width * height;
            int needed = pixels * 4;

            // Size the buffer to EXACTLY the frame so the array handed to JS matches the canvas ImageData
            // length — a larger buffer (left over from a higher resolution) would overflow data.set().
            if (_rgba.Length != needed)
            {
                _rgba = new byte[needed];
            }

            byte[] dst = _rgba;
            for (int i = 0; i < pixels; i++)
            {
                uint p = argb[i];
                int o = i * 4;
                dst[o] = (byte)((p >> 16) & 0xFF);     // R
                dst[o + 1] = (byte)((p >> 8) & 0xFF);  // G
                dst[o + 2] = (byte)(p & 0xFF);         // B
                dst[o + 3] = 0xFF;                     // A — force opaque (some cores leave alpha 0)
            }

            rgba = dst;
            return true;
        }

        /// <summary>
        /// Enqueues a physical key press/release from the browser into the engine's input queue.
        /// </summary>
        /// <remarks>
        /// The browser's <c>KeyboardEvent.code</c> is mapped to a <see cref="HostKey"/> (physical position,
        /// layout-independent) and pushed as a <c>KeyDown</c>/<c>KeyUp</c> — the same path the SDL2 and
        /// Avalonia hosts use. The engine drains the queue each tick and routes it to the machine's
        /// keyboard (matrix machines like the C64 resolve the physical key + held SHIFT into the glyph).
        /// Unmapped codes (<see cref="HostKey.None"/>) are ignored so they fall through to the browser.
        /// </remarks>
        /// <param name="code">The DOM <c>KeyboardEvent.code</c>.</param>
        /// <param name="down"><see langword="true"/> for keydown, <see langword="false"/> for keyup.</param>
        /// <returns><see langword="true"/> when the key was mapped and enqueued (the caller should
        /// <c>preventDefault</c>); <see langword="false"/> when unmapped.</returns>
        public bool EnqueueKey(string code, bool down)
        {
            HostKey key = BrowserKeyMap.Translate(code);
            if (key == HostKey.None)
            {
                return false;
            }

            _engine.Input.TryEnqueue(down ? HostInputEvent.KeyDown(key) : HostInputEvent.KeyUp(key));
            return true;
        }

        /// <summary>
        /// Enqueues a typed CHARACTER (layout-resolved) into the engine's input queue.
        /// </summary>
        /// <remarks>
        /// This is the character-input path (as opposed to physical matrix-key presses): the browser has
        /// already resolved the user's keyboard layout + modifiers to the actual character, so we inject
        /// it directly. The engine routes it to the machine's text sink (<c>IInputMachine.TextInput</c> /
        /// the latch keyboard's <c>QueueChar</c>), giving correct, layout-accurate typing without the host
        /// having to model the machine's key matrix or shift states.
        /// </remarks>
        /// <param name="character">The character produced by the key press.</param>
        public void EnqueueText(char character)
        {
            _engine.Input.TryEnqueue(HostInputEvent.Text(character));
        }

        /// <summary>
        /// The attached machine's audio sample rate in Hz, or <c>0</c> when the machine has no sound.
        /// </summary>
        /// <remarks>
        /// The browser <c>AudioContext</c> is created at this rate so the samples <see cref="PullAudio"/>
        /// produces play at the correct pitch without resampling.
        /// </remarks>
        public int AudioSampleRate
        {
            get
            {
                ISoundMixer? mixer = (_engine.CurrentMachine as IAudioMachine)?.Mixer;
                return mixer != null ? mixer.SampleRate : 0;
            }
        }

        /// <summary>
        /// Pulls roughly one video-frame's worth of audio (interleaved stereo float samples) from the
        /// mixer, as a byte buffer for transfer to the Web Audio ring. Returns <see langword="null"/>
        /// when the machine has no audio.
        /// </summary>
        /// <remarks>
        /// Single-threaded WASM has no audio device thread, so audio is produced on the same animation-frame
        /// tick as video: <see cref="TickFrame"/> runs the sound chips (which buffer samples in the mixer),
        /// then this drains <c>SampleRate / TargetFps</c> frames. The browser side rings these and a
        /// <c>ScriptProcessorNode</c> drains the ring on the audio clock, absorbing RAF jitter.
        /// </remarks>
        /// <returns>The reused byte buffer (length = frames × 2 channels × 4 bytes), or <see langword="null"/>.</returns>
        public byte[]? PullAudio()
        {
            ISoundMixer? mixer = (_engine.CurrentMachine as IAudioMachine)?.Mixer;
            if (mixer == null)
            {
                return null;
            }

            int fps = _engine.TargetFps;
            if (fps < 1)
            {
                fps = 60;
            }

            int frames = mixer.SampleRate / fps;
            if (frames < 1)
            {
                return null;
            }

            int floatCount = frames * 2;      // interleaved stereo
            if (_audioFloats.Length != floatCount)
            {
                _audioFloats = new float[floatCount];
                _audioBytes = new byte[floatCount * 4];
            }

            _engine.Audio.Fill(_audioFloats, frames);
            System.Buffer.BlockCopy(_audioFloats, 0, _audioBytes, 0, _audioBytes.Length);
            return _audioBytes;
        }

        /// <summary>Records the live canvas size so pointer/letterbox math can scale to native resolution.</summary>
        /// <param name="width">Canvas width in pixels.</param>
        /// <param name="height">Canvas height in pixels.</param>
        public void SetCanvasSize(int width, int height)
        {
            _surface.SetWindowSize(width, height);
        }

        // ── Block devices (disks / tapes / hard disks) ──────────────────────────────────────────────────

        /// <summary>The attached machine as a storage host, or <see langword="null"/>.</summary>
        private IStorageMountable? Storage => _engine.CurrentMachine as IStorageMountable;

        /// <summary>The block-device slots the attached machine exposes (floppy, hdd, tape, …).</summary>
        /// <returns>The slot descriptors, or an empty list when the machine has no storage.</returns>
        public IReadOnlyList<StorageSlotDescriptor> GetStorageSlots()
        {
            return Storage?.GetStorageSlots() ?? Array.Empty<StorageSlotDescriptor>();
        }

        /// <summary>What is mounted at a slot/unit, or <see langword="null"/> when empty.</summary>
        /// <param name="slotId">The slot id.</param>
        /// <param name="unit">The unit within the slot.</param>
        /// <returns>The mounted-media info, or <see langword="null"/>.</returns>
        public MountedMediaInfo? GetMountInfo(string slotId, int unit)
        {
            return Storage?.GetMountInfo(slotId, unit);
        }

        /// <summary>
        /// Mounts an uploaded image (bytes) into a slot/unit. The backing <see cref="MemoryStream"/> is
        /// retained for the lifetime of the mount (the machine does not copy it), and disposed on eject /
        /// detach.
        /// </summary>
        /// <param name="slotId">The slot id (from <see cref="GetStorageSlots"/>).</param>
        /// <param name="unit">The unit within the slot.</param>
        /// <param name="data">The image bytes (from the browser file upload).</param>
        /// <param name="name">A display name for the media (the uploaded file name).</param>
        /// <param name="readOnly">Whether to mount read-only.</param>
        /// <returns><see langword="true"/> on success.</returns>
        public bool MountImage(string slotId, int unit, byte[] data, string name, bool readOnly)
        {
            IStorageMountable? storage = Storage;
            if (storage == null)
            {
                return false;
            }

            // Replace anything already in the slot (dispose its retained stream first).
            Eject(slotId, unit);

            MemoryStream stream = new MemoryStream(data, writable: !readOnly);
            bool ok = storage.Mount(slotId, unit, stream, name, readOnly);
            if (ok)
            {
                _mountStreams[MountKey(slotId, unit)] = stream;
            }
            else
            {
                stream.Dispose();
            }

            return ok;
        }

        /// <summary>Ejects the media at a slot/unit and releases its retained stream.</summary>
        /// <param name="slotId">The slot id.</param>
        /// <param name="unit">The unit within the slot.</param>
        /// <returns><see langword="true"/> when something was unmounted.</returns>
        public bool Eject(string slotId, int unit)
        {
            IStorageMountable? storage = Storage;
            bool ok = storage != null && storage.Unmount(slotId, unit);

            string key = MountKey(slotId, unit);
            if (_mountStreams.TryGetValue(key, out MemoryStream? stream))
            {
                stream.Dispose();
                _mountStreams.Remove(key);
            }

            return ok;
        }

        // ── Cartridges ──────────────────────────────────────────────────────────────────────────────────

        /// <summary>The attached machine as a cartridge host, or <see langword="null"/>.</summary>
        private ICartridgeMachine? Cartridge => _engine.CurrentMachine as ICartridgeMachine;

        /// <summary><see langword="true"/> when the attached machine accepts cartridges.</summary>
        public bool SupportsCartridge => Cartridge != null;

        /// <summary>The machine's built-in cartridges (empty when none / unsupported).</summary>
        public IReadOnlyList<CartridgeDescriptor> BuiltInCartridges => Cartridge?.BuiltInCartridges ?? Array.Empty<CartridgeDescriptor>();

        /// <summary>The currently-inserted cartridge, or <see langword="null"/>.</summary>
        public CartridgeInfo? CurrentCartridge => Cartridge?.CurrentCartridge;

        /// <summary>Inserts a built-in cartridge by id.</summary>
        /// <param name="id">The built-in cartridge id.</param>
        /// <returns><see langword="true"/> on success.</returns>
        public bool InsertBuiltInCartridge(string id) => Cartridge?.InsertBuiltInCartridge(id) ?? false;

        /// <summary>
        /// Inserts an uploaded cartridge image. The interface loads from a path, so the bytes are written
        /// to a MEMFS temp file first, then inserted (the machine reads it synchronously).
        /// </summary>
        /// <param name="data">The cartridge image bytes.</param>
        /// <param name="name">The uploaded file name (used for the temp file + display).</param>
        /// <returns><see langword="true"/> on success.</returns>
        public bool InsertCartridgeBytes(byte[] data, string name)
        {
            ICartridgeMachine? cart = Cartridge;
            if (cart == null)
            {
                return false;
            }

            string dir = Path.Combine(AssetRoot, "tmp");
            Directory.CreateDirectory(dir);
            string path = Path.Combine(dir, SanitizeFileName(name));
            File.WriteAllBytes(path, data);
            return cart.InsertCartridgeFromFile(path);
        }

        /// <summary>Ejects the current cartridge.</summary>
        /// <returns><see langword="true"/> when a cartridge was ejected.</returns>
        public bool EjectCartridge() => Cartridge?.EjectCartridge() ?? false;

        // ── Virtual keyboard ────────────────────────────────────────────────────────────────────────────

        /// <summary><see langword="true"/> when the attached machine defines an on-screen keyboard layout.</summary>
        public bool SupportsVirtualKeyboard => _engine.CurrentMachine is IVirtualKeyboardMachine;

        /// <summary>The attached machine's on-screen keyboard layout, or <see langword="null"/>.</summary>
        /// <returns>The layout (sections / keys / legends), or <see langword="null"/> when unsupported.</returns>
        public KeyboardLayout? GetVirtualKeyboardLayout()
        {
            return (_engine.CurrentMachine as IVirtualKeyboardMachine)?.GetKeyboardLayout();
        }

        /// <summary>
        /// Plays an on-screen key press into the machine — the same input queue the physical keyboard uses.
        /// Modifier keys latch; their state is reflected by <see cref="VirtualKeyboardController"/>.
        /// </summary>
        /// <param name="key">The pressed key definition (from <see cref="GetVirtualKeyboardLayout"/>).</param>
        public void PressVirtualKey(KeyDefinition key) => _virtualKeyboard.Press(key);

        /// <summary>Reports whether an on-screen modifier (Shift / Ctrl / lock) is currently latched.</summary>
        /// <param name="modifier">The modifier to query.</param>
        /// <returns><see langword="true"/> when latched.</returns>
        public bool IsModifierLatched(KeyModifier modifier) => _virtualKeyboard.IsModifierLatched(modifier);

        /// <summary>
        /// Live on/off state of a keyboard indicator lamp (caps-lock / shift-lock / cassette motor),
        /// driven by the machine's chip signals — so the on-screen LED matches the real hardware.
        /// </summary>
        /// <param name="id">The indicator id (from the layout's <c>Indicators</c>).</param>
        /// <returns><see langword="true"/> when the lamp is lit (false when off or unknown).</returns>
        public bool IsIndicatorOn(string id)
        {
            return _engine.CurrentMachine is IVirtualKeyboardMachine machine
                && machine.TryGetIndicatorState(id, out bool on) && on;
        }

        // ── Drag-and-drop ─────────────────────────────────────────────────────────────────────────────

        /// <summary>
        /// Routes a file dropped onto the screen — auto-detecting cartridge / program / disk / tape /
        /// keyboard-text from the machine's own metadata — exactly like the SDL2 host's drop handling.
        /// </summary>
        /// <remarks>
        /// Reuses the shared <see cref="DropClassifier"/> / <see cref="DropRouter"/>. Those load by file
        /// PATH, so the dropped bytes are first written to a MEMFS scratch file; the machine then opens it
        /// from the in-browser filesystem just as it would on disk — no per-path-vs-stream special case.
        /// </remarks>
        /// <param name="name">The dropped file's name (extension drives classification).</param>
        /// <param name="data">The dropped file's bytes.</param>
        /// <returns><c>ok</c> + a human-readable status message.</returns>
        public (bool ok, string message) DropImage(string name, byte[] data)
        {
            MachineBase? machine = _engine.CurrentMachine;
            if (machine == null)
            {
                return (false, "No machine is running.");
            }

            string dir = Path.Combine(AssetRoot, "drops");
            Directory.CreateDirectory(dir);
            string path = Path.Combine(dir, SanitizeFileName(name));
            File.WriteAllBytes(path, data);

            DropAction action = DropClassifier.Classify(machine, path, data.LongLength);
            if (action.Kind == DropActionKind.Unhandled)
            {
                return (false, action.Message);
            }

            return DropRouter.Apply(action, machine, _engine);
        }

        /// <summary>Builds the dictionary key for a mounted stream.</summary>
        private static string MountKey(string slotId, int unit) => slotId + "|" + unit;

        /// <summary>Strips path separators / invalid chars from an uploaded file name for MEMFS use.</summary>
        private static string SanitizeFileName(string name)
        {
            if (string.IsNullOrEmpty(name))
            {
                return "upload.bin";
            }

            char[] invalid = Path.GetInvalidFileNameChars();
            char[] chars = name.ToCharArray();
            for (int i = 0; i < chars.Length; i++)
            {
                if (Array.IndexOf(invalid, chars[i]) >= 0)
                {
                    chars[i] = '_';
                }
            }

            return new string(chars);
        }

        // ── Inspection (View menu) ────────────────────────────────────────────────────────────────────

        /// <summary>
        /// The chip instances discovered on the attached machine, for the Chips view — the SAME source the
        /// <c>chip.list</c> CLI command uses (the CLI's reflected <see cref="IMachineAttachmentInfo.AllChips"/>),
        /// so the view and the command agree.
        /// </summary>
        /// <returns>The chip instances, or empty when none / the CLI is unavailable.</returns>
        public IReadOnlyList<object> GetChips()
        {
            IMachineAttachmentInfo? info = _cli?.Services.Get<IMachineAttachmentInfo>();
            return info?.AllChips ?? (IReadOnlyList<object>)Array.Empty<object>();
        }

        // Tracks each register's previous value so the snapshot can flag changed registers (orange marker
        // in the debugger window) — same idea as the Avalonia DapSession._prevReg.
        private readonly Dictionary<string, ulong> _prevReg = new Dictionary<string, ulong>();

        /// <summary>
        /// A full read-only debugger snapshot of the attached machine — registers, disassembly (PC-centred),
        /// memory dump, call stack, PC and run-state — serialized as JSON for the pop-out debugger window.
        /// Reads directly from <see cref="CpuBase"/> (no debug session needed for P1 inspection). Mirrors the
        /// Avalonia <c>DapSession</c> snapshot shapes.
        /// </summary>
        /// <param name="memAddrHex">Hex address for the memory pane (e.g. "0400"); blank → dump around PC.</param>
        public string DebuggerSnapshot(string memAddrHex)
        {
            CultureInfo inv = CultureInfo.InvariantCulture;
            MachineBase? m = _engine.CurrentMachine;
            CpuBase? cpu = m?.Cpu;

            Dictionary<string, object> root = new Dictionary<string, object>();
            root["machine"] = _session.CurrentEntry?.DisplayName ?? "(none)";
            root["cpu"] = cpu != null ? cpu.GetType().Name : "—";
            root["mhz"] = (_engine.MeasuredClockHz / 1_000_000.0).ToString("0.00", inv);
            root["fps"] = _engine.MeasuredFps.ToString("0.00", inv);
            // "stopped" when the loop is parked (debugger pause / breakpoint hit → AutoRun off) or the CPU
            // halted/crashed (StopMode set). Otherwise the machine is free-running.
            bool running = _engine.AutoRun && cpu != null && cpu.StopMode == StopMode.NONE;
            root["state"] = cpu == null ? "none" : (running ? "running" : "stopped");
            if (cpu == null)
            {
                return JsonSerializer.Serialize(root);
            }

            // The debug session (present once the debugger window has called EnableDebugger) backs breakpoints.
            DapDebugSession? dbg = _engine.Debug.Session;

            RegistersBase? regs = cpu.CpuRegisters;
            uint pc = regs != null ? (uint)regs.PC : 0u;
            root["pc"] = "0x" + pc.ToString("X4", inv);

            // --- Registers (name | value | width | changed) ---
            List<object> regList = new List<object>();
            if (regs != null)
            {
                RegisterInfo info = regs.GetRegisterInfo();
                foreach (RegisterDetail rd in info.Registers.Values)
                {
                    int digits = rd.registerSize > 0 ? rd.registerSize : 1;
                    string value = rd.IsStringValue
                        ? rd.registerStringValue
                        : "0x" + rd.registerValue.ToString("X" + digits.ToString(inv), inv);
                    bool changed = _prevReg.TryGetValue(rd.registerName, out ulong prev) && prev != rd.registerValue;
                    _prevReg[rd.registerName] = rd.registerValue;
                    int bits = rd.registerBits > 0 ? rd.registerBits : digits * 4;

                    Dictionary<string, object> r = new Dictionary<string, object>();
                    r["name"] = rd.registerName;
                    r["value"] = value;
                    r["width"] = bits.ToString(inv) + "-bit";
                    r["changed"] = changed;
                    regList.Add(r);
                }
            }
            root["regs"] = regList;

            // --- Disassembly (forward window from PC) ---
            List<object> disList = new List<object>();
            DisassemblerBase? dis = cpu.DebuggerDisassembler;
            if (dis != null)
            {
                Dictionary<uint, string> fwd = dis.Disassemble(pc, pc + 96);
                List<uint> addrs = new List<uint>(fwd.Keys);
                addrs.Sort();
                for (int i = 0; i < addrs.Count; i++)
                {
                    uint a = addrs[i];
                    Dictionary<string, object> d = new Dictionary<string, object>();
                    d["addr"] = "0x" + a.ToString("X4", inv);
                    d["text"] = fwd[a];
                    d["current"] = a == pc;
                    d["bp"] = dbg != null && dbg.Breakpoints.Contains(a);
                    disList.Add(d);
                }
            }
            root["disasm"] = disList;

            // --- Memory dump (16 x 16 from the goto address, or around PC) ---
            uint memStart = ParseHexAddr(memAddrHex, pc);
            List<object> memList = new List<object>();
            for (int row = 0; row < 16; row++)
            {
                uint rowAddr = memStart + (uint)(row * 16);
                StringBuilder hex = new StringBuilder(48);
                StringBuilder ascii = new StringBuilder(16);
                for (int c = 0; c < 16; c++)
                {
                    byte b = cpu.ReadByteForDebugger(rowAddr + (uint)c);
                    hex.Append(b.ToString("X2", inv));
                    if (c < 15) { hex.Append(' '); }
                    ascii.Append(b >= 0x20 && b < 0x7F ? (char)b : '.');
                }
                Dictionary<string, object> mr = new Dictionary<string, object>();
                mr["addr"] = "0x" + rowAddr.ToString("X4", inv);
                mr["hex"] = hex.ToString();
                mr["ascii"] = ascii.ToString();
                memList.Add(mr);
            }
            root["mem"] = memList;

            // --- Call stack (frame 0 = current PC, then caller PCs from the tracker) ---
            List<object> stackList = new List<object>();
            Dictionary<string, object> cur = new Dictionary<string, object>();
            cur["index"] = 0;
            cur["func"] = "(current)";
            cur["addr"] = "0x" + pc.ToString("X4", inv);
            stackList.Add(cur);
            ICallStackTracker? tracker = cpu.CallStack;
            if (tracker != null)
            {
                IReadOnlyList<uint> frames = tracker.GetFrames();
                for (int i = 0; i < frames.Count; i++)
                {
                    uint a = frames[frames.Count - 1 - i];
                    Dictionary<string, object> f = new Dictionary<string, object>();
                    f["index"] = i + 1;
                    f["func"] = "(0x" + a.ToString("X4", inv) + ")";
                    f["addr"] = "0x" + a.ToString("X4", inv);
                    stackList.Add(f);
                }
            }
            root["stack"] = stackList;

            // --- Breakpoints (id | location) ---
            List<object> bpList = new List<object>();
            if (dbg != null)
            {
                IReadOnlyList<DapBreakpointTable.BreakpointEntry> bps = dbg.Breakpoints.Snapshot();
                for (int i = 0; i < bps.Count; i++)
                {
                    Dictionary<string, object> b = new Dictionary<string, object>();
                    b["id"] = bps[i].Id;
                    b["loc"] = "0x" + bps[i].Address.ToString("X4", inv);
                    bpList.Add(b);
                }
            }
            root["bps"] = bpList;

            // --- Watch (expression | value): register name or *0xADDR memory byte ---
            List<object> watchList = new List<object>();
            for (int i = 0; i < _watches.Count; i++)
            {
                string expr = _watches[i];
                Dictionary<string, object> w = new Dictionary<string, object>();
                w["expr"] = expr;
                w["value"] = EvaluateWatch(expr, cpu, regs, inv);
                watchList.Add(w);
            }
            root["watch"] = watchList;

            // --- CPU trace ring (pc | mnemonic | text) when enabled ---
            List<object> traceList = new List<object>();
            root["traceOn"] = cpu.TraceRingBufferEnabled;
            if (cpu.TraceRingBufferEnabled)
            {
                IReadOnlyList<ExecutionTrace> tr = cpu.GetTraceRingSnapshot(200);
                for (int i = 0; i < tr.Count; i++)
                {
                    ExecutionTrace e = tr[i];
                    Dictionary<string, object> t = new Dictionary<string, object>();
                    t["pc"] = "0x" + e.Pc.ToString("X4", inv);
                    t["mnem"] = e.OpCodeName ?? string.Empty;
                    t["text"] = e.Text ?? string.Empty;
                    traceList.Add(t);
                }
            }
            root["trace"] = traceList;

            return JsonSerializer.Serialize(root);
        }

        /// <summary>Evaluates a watch expression: a register name, or <c>*0xADDR</c> for a memory byte.</summary>
        private static string EvaluateWatch(string expr, CpuBase cpu, RegistersBase? regs, CultureInfo inv)
        {
            if (string.IsNullOrWhiteSpace(expr))
            {
                return string.Empty;
            }

            string e = expr.Trim();
            // *0xADDR → a single memory byte.
            if (e.StartsWith("*", StringComparison.Ordinal))
            {
                uint addr = ParseHexAddr(e.Substring(1), 0);
                return "0x" + cpu.ReadByteForDebugger(addr).ToString("X2", inv);
            }

            // Otherwise a register name (case-insensitive).
            if (regs != null)
            {
                RegisterInfo info = regs.GetRegisterInfo();
                foreach (RegisterDetail rd in info.Registers.Values)
                {
                    if (string.Equals(rd.registerName, e, StringComparison.OrdinalIgnoreCase))
                    {
                        int digits = rd.registerSize > 0 ? rd.registerSize : 1;
                        return rd.IsStringValue
                            ? rd.registerStringValue
                            : "0x" + rd.registerValue.ToString("X" + digits.ToString(inv), inv);
                    }
                }
            }

            return "(?)";
        }

        /// <summary>Parses a hex address string (optionally "0x"-prefixed); falls back to <paramref name="fallback"/>.</summary>
        private static uint ParseHexAddr(string? text, uint fallback)
        {
            if (string.IsNullOrWhiteSpace(text))
            {
                return fallback;
            }

            string t = text.Trim();
            if (t.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
            {
                t = t.Substring(2);
            }
            return uint.TryParse(t, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out uint v) ? v : fallback;
        }

        // User watch expressions (register name or *0xADDR), re-evaluated in every snapshot.
        private readonly List<string> _watches = new List<string>();

        /// <summary>
        /// Attaches the debug session to the machine (DebugGate panel ref) so breakpoints/stepping work.
        /// Call when the debugger window opens. Mirrors the Avalonia DapSession ctor.
        /// </summary>
        public void EnableDebugger() => _engine.Debug.EnableForPanel();

        /// <summary>Detaches the debug session (DebugGate panel ref). Call when the debugger window closes.</summary>
        public void DisableDebugger()
        {
            // Make sure we don't leave the loop parked when the debugger goes away.
            _engine.SetAutoRun(true);
            _engine.Debug.DisableForPanel();
        }

        /// <summary>
        /// Execution control from the debugger window. Mirrors the Avalonia DapSession commands: continue /
        /// pause via the session (falling back to the engine run flag), single-step (Over/In/Out collapse to
        /// one instruction without source info), and restart (machine reset).
        /// </summary>
        /// <param name="name">"continue" | "pause" | "step" | "restart".</param>
        public void DebuggerCommand(string name)
        {
            switch (name)
            {
                case "continue":
                    _engine.Invoke(() =>
                    {
                        DapDebugSession? s = _engine.Debug.Session;
                        if (s != null) { s.Continue(); } else { _engine.SetAutoRun(true); }
                    });
                    break;

                case "pause":
                    _engine.Invoke(() =>
                    {
                        DapDebugSession? s = _engine.Debug.Session;
                        if (s != null) { s.Pause(); } else { _engine.SetAutoRun(false); }
                    });
                    break;

                case "step":
                    // Park, then advance exactly one instruction (stepping off a breakpoint on the current PC
                    // must not re-halt), then re-enter PAUSED. Same as Avalonia DapSession.StepOne.
                    _engine.SetAutoRun(false);
                    _engine.Invoke(() =>
                    {
                        MachineBase? machine = _engine.CurrentMachine;
                        if (machine == null) { return; }
                        DapDebugSession? s = _engine.Debug.Session;

                        machine.Cpu.EnterStopMode(StopMode.NONE, "step");
                        uint pc = machine.Cpu.CpuRegisters != null ? (uint)machine.Cpu.CpuRegisters.PC : 0u;
                        if (s != null && s.Breakpoints.Contains(pc))
                        {
                            int id = s.Breakpoints.GetId(pc);
                            if (id > 0) { s.Breakpoints.Remove(id); }
                            machine.Run(1);
                            if (id > 0) { s.Breakpoints.Add(pc); }
                        }
                        else
                        {
                            machine.Run(1);
                        }
                        machine.Cpu.EnterStopMode(StopMode.PAUSED, "step");
                    });
                    break;

                case "restart":
                    _engine.Invoke(() => _engine.CurrentMachine?.Reset());
                    break;
            }
        }

        /// <summary>Toggles an instruction breakpoint at the given hex address (needs the debug session).</summary>
        public void DebuggerToggleBreakpoint(string addrHex)
        {
            _engine.Invoke(() =>
            {
                DapDebugSession? s = _engine.Debug.Session;
                if (s == null) { return; }
                uint addr = ParseHexAddr(addrHex, 0);
                if (s.Breakpoints.Contains(addr))
                {
                    int id = s.Breakpoints.GetId(addr);
                    if (id > 0) { s.Breakpoints.Remove(id); }
                }
                else
                {
                    s.Breakpoints.Add(addr);
                }
            });
        }

        /// <summary>Adds a watch expression (register name or <c>*0xADDR</c>).</summary>
        public void DebuggerAddWatch(string expr)
        {
            if (!string.IsNullOrWhiteSpace(expr)) { _watches.Add(expr.Trim()); }
        }

        /// <summary>Removes a watch expression (first match).</summary>
        public void DebuggerRemoveWatch(string expr)
        {
            _watches.Remove(expr);
        }

        // The browser DAP tunnel (external DAP client over the gateway WebSocket), or null when not connected.
        private BrowserDapTransport? _dapTunnel;

        /// <summary>
        /// Outbound framed DAP bytes from the tunnel — the page wires this to JS so they ride the gateway
        /// WebSocket as 0x31 ("dap-from-emu") frames. Set by the page before connecting the tunnel.
        /// </summary>
        public Action<byte[]>? DapOutbound { get; set; }

        /// <summary>
        /// Connects the external DAP tunnel: attaches the debug session and registers a
        /// <see cref="BrowserDapTransport"/> on it, so a DAP client tunnelled through the gateway drives the
        /// SAME session as the in-process debugger window (multiplexed — both are clients of one session).
        /// </summary>
        public void DapTunnelConnect()
        {
            if (_dapTunnel != null) { return; }
            _engine.Debug.EnableForPanel();                 // ensure the session exists + is attached
            DapDebugSession? session = _engine.Debug.Session;
            if (session == null) { return; }

            _dapTunnel = new BrowserDapTransport(bytes => DapOutbound?.Invoke(bytes));
            session.AddTransport(_dapTunnel);
        }

        /// <summary>Disconnects the external DAP tunnel (unregisters its transport, releases the session ref).</summary>
        public void DapTunnelDisconnect()
        {
            UnwireTerminals();   // the terminal bridge shares the gateway connection
            if (_dapTunnel == null) { return; }
            _engine.Debug.Session?.RemoveTransport(_dapTunnel);
            _dapTunnel = null;
            _engine.Debug.DisableForPanel();
        }

        /// <summary>Feeds inbound DAP bytes (a gateway 0x30 "dap-to-emu" frame payload) into the tunnel.</summary>
        /// <param name="data">Raw DAP stream bytes from the external client.</param>
        public void FeedDapBytes(byte[] data) => _dapTunnel?.FeedBytes(data);

        // ── Gateway terminal bridge ────────────────────────────────────────────────────────────────
        // The attached machine's character devices (serial0, the CP/M console, …) are bridged over the
        // SAME gateway WebSocket as the DAP tunnel: each device gets a stable identCode (its index), the
        // gateway's 0x01 frames carry input into the device, and device output goes out as 0x02 frames.

        // Per-device output subscriptions, kept so we can detach on disconnect.
        private readonly List<KeyValuePair<IMachineConsole, ConsoleByteOutput>> _terminalSubs =
            new List<KeyValuePair<IMachineConsole, ConsoleByteOutput>>();

        /// <summary>
        /// Complete gateway frames for device output ([0x02][identCode][byte]) — the page wires this to JS so
        /// they ride the gateway WebSocket. Set by the page before connecting.
        /// </summary>
        public Action<byte[]>? TerminalOutbound { get; set; }

        /// <summary>
        /// Builds the gateway <c>register</c> JSON for the attached machine's character devices (identCode =
        /// device index, name = device name) AND wires each device's output to <see cref="TerminalOutbound"/>
        /// as 0x02 frames. Called by JS when the gateway WebSocket opens.
        /// </summary>
        /// <returns>The register message as a JSON string.</returns>
        public string GatewayRegisterJson()
        {
            UnwireTerminals();

            List<object> terminals = new List<object>();
            MachineBase? m = _engine.CurrentMachine;
            if (m != null)
            {
                IReadOnlyList<IMachineConsole> devices = m.CharacterDevices.Devices;
                for (int i = 0; i < devices.Count; i++)
                {
                    IMachineConsole device = devices[i];
                    int id = i;   // capture per-device identCode

                    Dictionary<string, object> entry = new Dictionary<string, object>();
                    entry["identCode"] = id;
                    entry["name"] = device.Name;
                    terminals.Add(entry);

                    // Device → gateway: emit a [0x02][id][byte] frame per output byte.
                    ConsoleByteOutput handler = b =>
                    {
                        Action<byte[]>? sink = TerminalOutbound;
                        if (sink == null) { return; }
                        sink(new byte[] { 0x02, (byte)id, b });
                    };
                    device.OnByteOutput += handler;
                    _terminalSubs.Add(new KeyValuePair<IMachineConsole, ConsoleByteOutput>(device, handler));
                }
            }

            Dictionary<string, object> root = new Dictionary<string, object>();
            root["type"] = "register";
            root["terminals"] = terminals;
            return JsonSerializer.Serialize(root);
        }

        /// <summary>Feeds inbound terminal input (a gateway 0x01 frame) into a device's RX.</summary>
        /// <param name="identCode">The device index from the register payload.</param>
        /// <param name="data">The input bytes.</param>
        public void FeedTerminal(int identCode, byte[] data)
        {
            MachineBase? m = _engine.CurrentMachine;
            if (m == null || data == null) { return; }
            IReadOnlyList<IMachineConsole> devices = m.CharacterDevices.Devices;
            if (identCode < 0 || identCode >= devices.Count) { return; }
            devices[identCode].TryWriteBytes(data);
        }

        // ── Web Serial (P5) ────────────────────────────────────────────────────────────────────────
        // Bridges ONE character device to a real serial port via the browser's Web Serial API. Unlike the
        // gateway terminal bridge (which routes many devices over a WebSocket), this wires a single device
        // directly to navigator.serial. The actual port open + read loop live in JS (user-gesture gated);
        // this side just connects the chosen device's RX/TX to the JS callbacks.
        private IMachineConsole? _serialDevice;
        private ConsoleByteOutput? _serialHandler;

        /// <summary>Outbound bytes from the bridged device → JS (the Web Serial writable stream).</summary>
        public Action<byte[]>? SerialOutbound { get; set; }

        /// <summary>
        /// Wires the character device at <paramref name="identCode"/> to the Web Serial port: device output
        /// is forwarded to <see cref="SerialOutbound"/>, and <see cref="SerialFeed"/> pushes inbound serial
        /// bytes into the device. The JS side performs the user-gesture port request + open + read loop.
        /// </summary>
        /// <param name="identCode">Index of the device to bridge (default 0 = first device).</param>
        /// <returns><see langword="true"/> when a device was wired; <see langword="false"/> when none exists.</returns>
        public bool SerialConnect(int identCode)
        {
            SerialDisconnect();
            MachineBase? m = _engine.CurrentMachine;
            if (m == null) { return false; }
            IReadOnlyList<IMachineConsole> devices = m.CharacterDevices.Devices;
            if (identCode < 0 || identCode >= devices.Count) { return false; }

            _serialDevice = devices[identCode];
            _serialHandler = b =>
            {
                Action<byte[]>? sink = SerialOutbound;
                if (sink != null) { sink(new byte[] { b }); }
            };
            _serialDevice.OnByteOutput += _serialHandler;
            return true;
        }

        /// <summary>Unwires the Web Serial bridge.</summary>
        public void SerialDisconnect()
        {
            if (_serialDevice != null && _serialHandler != null)
            {
                _serialDevice.OnByteOutput -= _serialHandler;
            }
            _serialDevice = null;
            _serialHandler = null;
        }

        /// <summary>Pushes inbound serial bytes (from the Web Serial read loop) into the bridged device.</summary>
        /// <param name="data">Bytes received from the physical port.</param>
        public void SerialFeed(byte[] data) => _serialDevice?.TryWriteBytes(data);

        // Detach every device-output subscription (on gateway disconnect / re-register).
        private void UnwireTerminals()
        {
            for (int i = 0; i < _terminalSubs.Count; i++)
            {
                _terminalSubs[i].Key.OnByteOutput -= _terminalSubs[i].Value;
            }
            _terminalSubs.Clear();
        }

        /// <summary>
        /// Enables/disables the CPU trace ring (4096 entries) for the trace pane. The ring is only a SINK —
        /// nothing records unless <see cref="CpuBase.TracingEnabled"/> is set AND a tracer is bound, so on
        /// enable we also flip TracingEnabled and build the CPU's disassembly tracer (same sequence the DAP
        /// <c>setCpuTracing</c> handler uses). On disable we clear the tracer so the hot path collapses back
        /// to a single null check (zero formatting cost).
        /// </summary>
        public void DebuggerSetTrace(bool on)
        {
            _engine.Invoke(() =>
            {
                CpuBase? cpu = _engine.CurrentMachine?.Cpu;
                if (cpu == null) { return; }
                if (on)
                {
                    cpu.TracingEnabled = true;
                    if (cpu.Tracer == null)
                    {
                        DisassemblyTracer? tracer = cpu.CreateDisassemblyTracer();
                        if (tracer != null) { cpu.Tracer = tracer; }
                    }
                    cpu.EnableTraceRingBuffer(4096);
                }
                else
                {
                    cpu.TracingEnabled = false;
                    cpu.Tracer = null;
                    cpu.DisableTraceRingBuffer();
                }
            });
        }

        /// <summary>The attached machine's <c>[Machine]</c> metadata attribute, or <see langword="null"/>.</summary>
        public MachineAttribute? CurrentMachineAttribute
        {
            get
            {
                MachineBase? machine = _engine.CurrentMachine;
                return machine != null
                    ? (MachineAttribute?)Attribute.GetCustomAttribute(machine.GetType(), typeof(MachineAttribute))
                    : null;
            }
        }

        // ── CLI ───────────────────────────────────────────────────────────────────────────────────────

        /// <summary>The CLI console output buffer (subscribe to <c>Changed</c>, render <c>Lines</c>).</summary>
        public WasmConsoleSink Console => _console;

        /// <summary><see langword="true"/> when the CLI command stack is available (builds it on first call).</summary>
        public bool IsCliReady
        {
            get
            {
                EnsureCli();
                return _cli != null;
            }
        }

        /// <summary>
        /// Runs a CLI command line through the shared dispatcher (the same <c>machine.* / chip.* / …</c>
        /// commands the desktop hosts use), echoing the command and any error to the console buffer.
        /// </summary>
        /// <param name="commandLine">The command text, e.g. <c>chip.list</c> or <c>machine.start c64</c>.</param>
        public void RunCliCommand(string commandLine)
        {
            EnsureCli();
            if (_cli == null || string.IsNullOrWhiteSpace(commandLine))
            {
                return;
            }

            _console.WriteLine("> " + commandLine);
            _cli.Services.Get<RetroCore.Commands.History.TypedCommandHistory>()?.Add(commandLine);
            ICommandResult result = _cli.Dispatcher.InvokeText(commandLine, _cli.Context);
            if (result != null && !result.Success)
            {
                string? message = result.ErrorMessage;
                if (string.IsNullOrEmpty(message))
                {
                    message = result.Exception?.Message ?? ("Command failed: " + commandLine);
                }
                _console.WriteError(message);
            }
        }

        /// <summary>
        /// Tab-completion candidates for a partial CLI line, via the shared dispatcher (same completion
        /// the desktop console uses): command names, sub-commands, argument values.
        /// </summary>
        /// <param name="line">The current input text.</param>
        /// <param name="caret">Caret position within <paramref name="line"/>.</param>
        /// <returns>The candidate completion labels (empty when none / CLI unavailable).</returns>
        public IReadOnlyList<string> GetCliCompletions(string line, int caret)
        {
            EnsureCli();
            if (_cli == null)
            {
                return Array.Empty<string>();
            }

            IReadOnlyList<CompletionItem> items = _cli.Dispatcher.GetCompletions(line, caret, _cli.Context);
            List<string> labels = new List<string>(items.Count);
            for (int i = 0; i < items.Count; i++)
            {
                labels.Add(items[i].Label);
            }
            return labels;
        }

        /// <summary>Writes a line to the CLI console buffer (used by the host UI to echo completion options).</summary>
        /// <param name="line">The text to append.</param>
        public void WriteConsoleLine(string line) => _console.WriteLine(line);

        /// <summary>Soft (warm) reset of the attached machine — RESET button, RAM preserved.</summary>
        public void SoftReset()
        {
            MachineBase? machine = _engine.CurrentMachine;
            if (machine != null)
            {
                machine.Reset();
            }
        }

        /// <summary>Hard (cold) reset — a full power-cycle that clears RAM (cartridge autostart / DOS probe).</summary>
        public void HardReset()
        {
            MachineBase? machine = _engine.CurrentMachine;
            if (machine != null)
            {
                machine.ColdReset();
            }
        }

        /// <summary>Detaches the machine and releases the engine.</summary>
        public void Dispose()
        {
            _session.Detach();
            _engine.Dispose();
        }

        /// <summary>
        /// Forces the named machine packages (and their reference graphs) into the AppDomain so the
        /// catalogue's <c>AppDomain.CurrentDomain.GetAssemblies()</c> scan can see every machine.
        /// </summary>
        /// <remarks>
        /// The desktop hosts never need this — the .NET runtime loads their referenced assemblies eagerly.
        /// In the browser two effects conspire to hide a machine package: the Mono/Blazor runtime loads
        /// assemblies lazily (on first use), and the C# compiler drops a <c>&lt;ProjectReference&gt;</c>
        /// the app never touches in code from its metadata reference list. Loading by simple NAME sidesteps
        /// both — a <c>ProjectReference</c>'d DLL is always emitted into the published boot set, so the
        /// runtime can resolve it by name even when no metadata reference survives. After loading each
        /// named root we breadth-first load its references too, covering machines pulled in transitively.
        /// Per-assembly load failures are swallowed (a name that does not resolve must not break discovery).
        /// </remarks>
        /// <param name="machineAssemblyNames">Simple assembly names to load, or <see langword="null"/>.</param>
        private static void EnsureMachineAssembliesLoaded(IReadOnlyList<string>? machineAssemblyNames)
        {
            HashSet<string> seen = new HashSet<string>(StringComparer.Ordinal);
            Queue<Assembly> pending = new Queue<Assembly>();

            // Seed with the explicitly-named machine packages, loaded by name.
            if (machineAssemblyNames != null)
            {
                for (int i = 0; i < machineAssemblyNames.Count; i++)
                {
                    string name = machineAssemblyNames[i];
                    if (string.IsNullOrWhiteSpace(name))
                    {
                        continue;
                    }

                    try
                    {
                        Assembly root = Assembly.Load(new AssemblyName(name));
                        if (seen.Add(root.GetName().FullName))
                        {
                            pending.Enqueue(root);
                        }
                    }
                    catch
                    {
                        // Unknown / unresolvable name — skip rather than aborting the whole discovery.
                    }
                }
            }

            // Breadth-first load each seed's references so transitively-referenced machine packages
            // (and the chips/CPU cores a machine pulls in) are present for the scan too.
            while (pending.Count > 0)
            {
                Assembly current = pending.Dequeue();
                AssemblyName[] references = current.GetReferencedAssemblies();
                for (int i = 0; i < references.Length; i++)
                {
                    AssemblyName reference = references[i];
                    if (!seen.Add(reference.FullName))
                    {
                        continue;
                    }

                    try
                    {
                        Assembly loaded = Assembly.Load(reference);
                        pending.Enqueue(loaded);
                    }
                    catch
                    {
                        // A reference that cannot be loaded (framework-only, trimmed) is not a machine
                        // package — skip it.
                    }
                }
            }
        }

        /// <summary>Attaches the session's machine to the engine and opens the canvas surface.</summary>
        /// <param name="machine">The attached machine (runtime type <see cref="MachineBase"/>).</param>
        /// <param name="entry">The catalogue entry, or <see langword="null"/> for a direct attach.</param>
        private void OnSessionAttached(object machine, MachineCatalogueEntry? entry)
        {
            if (machine is MachineBase machineBase)
            {
                _engine.AttachMachine(machineBase);
                _surface.Open(machineBase);

                // A machine with console ports but no framebuffer gets a VT100 picture of its
                // primary console as its screen, and typed keys go to that port, as in the
                // Avalonia host. The engine ignores both when the machine has its own display.
                _consoleAttach.OnMachineAttached(machineBase);
                _engine.SetFallbackDisplay(_consoleAttach.CurrentSurface);
                _engine.SetFallbackConsole(_consoleAttach.CurrentConsole);
            }
        }

        /// <summary>Closes the canvas surface and detaches the machine from the engine.</summary>
        /// <param name="machine">The detached machine.</param>
        /// <param name="entry">The catalogue entry, or <see langword="null"/>.</param>
        private void OnSessionDetached(object machine, MachineCatalogueEntry? entry)
        {
            _consoleAttach.OnMachineDetached();
            _engine.SetFallbackDisplay(null);
            _engine.SetFallbackConsole(null);
            _surface.Close();
            _engine.DetachMachine();

            // Release any retained mount backing streams (they belong to the now-detached machine).
            // (Project rule: no foreach — snapshot the values and dispose via an indexed loop.)
            List<MemoryStream> streams = new List<MemoryStream>(_mountStreams.Values);
            for (int i = 0; i < streams.Count; i++)
            {
                streams[i].Dispose();
            }

            _mountStreams.Clear();
        }
    }
}
