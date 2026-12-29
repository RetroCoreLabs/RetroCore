//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;
using System.Reflection;
using RetroCore.Hosting.Abstractions;
using RetroCore.Abstractions.Machines;
using RetroCore.Abstractions.Paths;
using RetroCore.Common;
using RetroCore.Machines.Base;

namespace RetroCore.Hosting.Machines.Session
{
    /// <summary>Delegate invoked when a machine instance needs to be constructed from a <see cref="MachineCatalogueEntry"/>.</summary>
    /// <remarks>Default implementation performs <c>Assembly.LoadFrom(string)</c> + <c>Activator.CreateInstance(Type)</c>. Runners inject a fancier factory when they want to thread machine arguments through <c>IConfigurableMachine.ConfigureFromArgs</c> or wire diagnostic hooks.</remarks>
    /// <param name="entry">The catalogue entry describing the machine to build.</param>
    /// <returns>The fully-constructed machine instance (runtime type: <c>MachineBase</c> or derived).</returns>
    public delegate object MachineFactory(MachineCatalogueEntry entry);

    /// <summary>Delegate invoked when a machine instance is about to be released.</summary>
    /// <remarks>The default disposes a machine that is <see cref="IDisposable"/> (one that holds operating-system resources, such as the TCP ports of a PC/AT modem) and does nothing to any other; runners may inject a handler that also stops the CPU clock, flushes peripherals, closes open streams, etc. Implementations must be safe to call from any thread — the session itself does not marshal onto the machine thread.</remarks>
    /// <param name="machine">The machine instance being torn down.</param>
    public delegate void MachineShutdown(object machine);

    /// <summary>Default <see cref="IMachineSession"/> implementation owning exactly one machine at a time.</summary>
    /// <remarks>
    /// Serialises attach / detach / switch transitions under an internal lock so observers never see a
    /// <see langword="null"/> <see cref="Current"/> mid-swap, and exposes <see cref="MachineFactory"/> /
    /// <see cref="MachineShutdown"/> hooks that let runners plug richer lifecycle behaviour without this
    /// class depending on <c>Machines.Base</c>.
    /// </remarks>
    public sealed class MachineSession : IMachineSession
    {
        private readonly MachineFactory _factory;
        private readonly MachineShutdown _shutdown;
        private readonly object _swapLock;

        private object? _current;
        private MachineCatalogueEntry? _currentEntry;

        // The number base the machine brought with it, and the one before it; null when it brought none.
        private Numeric.NumericPresentation? _baseOfMachine;
        private Numeric.NumericPresentation _baseBefore;

        /// <summary>Construct a session that loads assemblies via <c>Assembly.LoadFrom(string)</c>.</summary>
        /// <param name="factory">Optional factory. When <see langword="null"/>, the default LoadFrom+CreateInstance factory is used.</param>
        /// <param name="shutdown">Optional shutdown hook. When <see langword="null"/>, detach disposes a machine that is <see cref="IDisposable"/> and otherwise only releases the reference.</param>
        public MachineSession(MachineFactory? factory = null, MachineShutdown? shutdown = null)
        {
            _factory = factory ?? CreateMachine;
            _shutdown = shutdown ?? DisposeShutdown;
            _swapLock = new object();
        }

        /// <inheritdoc/>
        public object? Current => _current;

        /// <inheritdoc/>
        public MachineCatalogueEntry? CurrentEntry => _currentEntry;

        /// <inheritdoc/>
        public bool IsAttached => _current != null;

        /// <inheritdoc/>
        public event MachineAttached? OnAttached;

        /// <inheritdoc/>
        public event MachineDetached? OnDetached;

        /// <inheritdoc/>
        public void Attach(MachineCatalogueEntry entry)
        {
            if (entry == null) throw new ArgumentNullException(nameof(entry));

            object attached;
            MachineCatalogueEntry attachedEntry;
            lock (_swapLock)
            {
                if (_current != null)
                {
                    throw new InvalidOperationException(
                        "A machine is already attached (" +
                        (_currentEntry?.Id ?? "unknown") +
                        "). Call Detach or Switch first.");
                }
                attached = MakeMachine(entry);
                attachedEntry = entry;
                _current = attached;
                _currentEntry = entry;
            }

            (attached as IDefaultMediaMachine)?.MountDefaultMedia();
            MachineAttached? handler = OnAttached;
            if (handler != null) handler(attached, attachedEntry);
        }

        private object MakeMachine(MachineCatalogueEntry entry)
        {
            _baseBefore = Numeric.currentNumericPresentation;
            object machine = _factory(entry);
            LoadDeferredRom(machine);
            _baseOfMachine = Numeric.currentNumericPresentation == _baseBefore ? null : Numeric.currentNumericPresentation;
            return machine;
        }

        // A machine can set the base numbers are typed and shown in: the ND-100 sets octal, for the whole
        // program. It goes when the machine goes, or the next machine would read its addresses in octal.
        // A base the user chose in the meantime stays.
        private void GiveBackNumberBase()
        {
            if (_baseOfMachine == Numeric.currentNumericPresentation) Numeric.currentNumericPresentation = _baseBefore;
            _baseOfMachine = null;
        }

        /// <summary>
        /// Load the ROM of a machine that could not install one in its constructor, and re-latch
        /// the CPU reset vector afterwards.
        /// </summary>
        /// <param name="machine">The freshly constructed machine.</param>
        /// <remarks>
        /// <para>Runs here, in the shared session, so EVERY front end gets it. Previously only
        /// retrocore-cli did this, in a hand-written attach handler naming the Mac IIci specifically —
        /// so that machine booted in the demo app and showed a black window everywhere else, its
        /// 68030 resetting onto a zeroed bus and running garbage from PC=0xFFFFFFFF with nothing
        /// said about it.</para>
        /// <para>The reset is not optional: the reset vector only resolves into the ROM mirror once
        /// the bytes are installed, so a machine loaded without it keeps the vector it latched from
        /// empty memory.</para>
        /// <para>A machine that already has its ROM is left alone — a startup path may have supplied
        /// it, and these loaders are generally not safe to run twice. A failure to find one is not
        /// thrown: the machine's own ROM report carries that, and the host surfaces it (missing
        /// required ROMs raise an on-screen notice).</para>
        /// </remarks>
        private static void LoadDeferredRom(object machine)
        {
            if (machine is not IDeferredRomMachine deferred || deferred.IsRomLoaded) return;

            string home = RetroCorePaths.GetMachineHome(machine.GetType());

            bool loaded;
            try
            {
                loaded = deferred.TryLoadRomFromDirectory(home);
            }
            catch (Exception ex)
            {
                // A broken ROM file must not stop the machine attaching — the user still needs the
                // window, the console and the log to find out what happened.
                Logger.Log("[MachineSession] " + machine.GetType().Name
                    + " deferred ROM load threw: " + ex.GetType().Name + ": " + ex.Message,
                    Logger.LogLevel.Error);
                loaded = false;
            }

            (machine as MachineBase)?.ReportDeferredRom(home, loaded);
            if (!loaded)
            {
                Logger.Log("[MachineSession] " + machine.GetType().Name
                    + " found no ROM under " + home + " — it will not boot.",
                    Logger.LogLevel.Error);
                return;
            }

            Logger.Log("[MachineSession] " + machine.GetType().Name
                + " ROM loaded from " + home + "; re-latching the reset vector.",
                Logger.LogLevel.Machine);

            if (machine is MachineBase resettable) resettable.Reset();
        }

        /// <inheritdoc/>
        public void Detach()
        {
            object? detached;
            MachineCatalogueEntry? detachedEntry;
            lock (_swapLock)
            {
                if (_current == null) return;
                detached = _current;
                detachedEntry = _currentEntry;
                _shutdown(detached);
                GiveBackNumberBase();
                _current = null;
                _currentEntry = null;
            }

            MachineDetached? handler = OnDetached;
            if (handler != null && detached != null) handler(detached, detachedEntry);
            ReleaseHostResources(detached);
        }

        /// <inheritdoc/>
        public void Switch(MachineCatalogueEntry entry)
        {
            if (entry == null) throw new ArgumentNullException(nameof(entry));

            object? detached;
            MachineCatalogueEntry? detachedEntry;
            object attached;
            MachineCatalogueEntry attachedEntry;

            lock (_swapLock)
            {
                detached = _current;
                detachedEntry = _currentEntry;
                if (detached != null) _shutdown(detached);

                GiveBackNumberBase();
                attached = MakeMachine(entry);
                attachedEntry = entry;

                // Atomic swap — observers reading Current between the two event
                // fires below see the NEW machine, never null.
                _current = attached;
                _currentEntry = entry;
            }

            MachineDetached? detachHandler = OnDetached;
            if (detachHandler != null && detached != null) detachHandler(detached, detachedEntry);
            // Before the new machine is attached: its disks go in when it is, and a rebuilt machine
            // of the same board takes the same image files.
            ReleaseHostResources(detached);
            (attached as IDefaultMediaMachine)?.MountDefaultMedia();

            MachineAttached? attachHandler = OnAttached;
            if (attachHandler != null) attachHandler(attached, attachedEntry);
        }

        internal static object CreateMachine(MachineCatalogueEntry entry)
        {
            if (string.IsNullOrWhiteSpace(entry.MachineTypeFullName))
            {
                throw new InvalidOperationException(
                    "Catalogue entry '" + entry.Id + "' has no MachineTypeFullName — cannot instantiate.");
            }

            // Prefer a type that is ALREADY loaded. In a single-file / self-contained publish
            // Assembly.Location is empty (so the entry's AssemblyPath is empty too), but the machine
            // assemblies are statically linked and already in memory — resolving from the loaded set
            // is the only thing that works there. It also avoids loading the same DLL twice when the
            // machine is statically referenced by the host.
            Type? t = ResolveLoadedType(entry.MachineTypeFullName);

            // Fall back to loading the DLL from disk for a genuine on-disk plugin.
            if (t == null && !string.IsNullOrWhiteSpace(entry.AssemblyPath))
            {
                Assembly asm = Assembly.LoadFrom(entry.AssemblyPath);
                t = asm.GetType(entry.MachineTypeFullName, throwOnError: false, ignoreCase: false);
            }

            if (t == null)
            {
                string where = string.IsNullOrWhiteSpace(entry.AssemblyPath) ? "<no AssemblyPath; not among loaded assemblies>" : entry.AssemblyPath;
                throw new InvalidOperationException(
                    "Could not load type '" + entry.MachineTypeFullName + "' for machine '" + entry.Id + "' (" + where + ").");
            }

            object? instance = Activator.CreateInstance(t);
            if (instance == null)
            {
                throw new InvalidOperationException(
                    "Activator.CreateInstance returned null for " + t.FullName);
            }
            return instance;
        }

        /// <summary>Resolve a type by full name from the already-loaded assemblies (single-file safe).</summary>
        private static Type? ResolveLoadedType(string fullName)
        {
            // Fast path: this assembly / core framework.
            Type? direct = Type.GetType(fullName, throwOnError: false, ignoreCase: false);
            if (direct != null)
            {
                return direct;
            }

            // Scan every loaded assembly (index loop — no LINQ).
            Assembly[] loaded = AppDomain.CurrentDomain.GetAssemblies();
            for (int i = 0; i < loaded.Length; i++)
            {
                Type? t = loaded[i].GetType(fullName, throwOnError: false, ignoreCase: false);
                if (t != null)
                {
                    return t;
                }
            }

            return null;
        }

        /// <summary>
        /// Takes the media out of a machine that was let go and closes its image files.
        /// </summary>
        /// <param name="detached">The machine, or null.</param>
        /// <remarks>
        /// Runs AFTER the detach handlers, so a host has already stopped running the machine (the
        /// desktop app drops it from its engine there) and no drive is read while it is closed.
        /// Before 2026-11-18 nothing closed the files: <c>machine.stop</c> left the disk image open
        /// until the program ended, so the file could not be deleted or replaced (seen with the
        /// xv6 disk in the desktop app's tests).
        /// </remarks>
        private static void ReleaseHostResources(object? detached)
        {
            if (detached is not MachineBase machine) return;
            ReleaseNetwork(machine);
            try
            {
                machine.ReleaseMedia();
            }
            catch (Exception ex) when (ex is IOException || ex is InvalidOperationException || ex is ObjectDisposedException || ex is UnauthorizedAccessException)
            {
                // The machine is gone either way; say what could not be closed, do not stop the host.
                Logger.Log("[MachineSession] " + machine.GetType().Name + " could not take its media out: "
                    + ex.GetType().Name + ": " + ex.Message, Logger.LogLevel.Error);
            }
        }

        // The machine's network card, or the NAT's listening ports. A Linux tap card has one user at a
        // time, so the next machine could not open it while the old one still held it.
        private static void ReleaseNetwork(MachineBase machine)
        {
            try
            {
                machine.Ethernet.CloseAll();
            }
            catch (Exception ex) when (ex is IOException || ex is InvalidOperationException || ex is System.Net.Sockets.SocketException)
            {
                Logger.Log("[MachineSession] " + machine.GetType().Name + " could not close its network: "
                    + ex.GetType().Name + ": " + ex.Message, Logger.LogLevel.Error);
            }
        }

        // A detached machine that holds operating-system resources (listening sockets, open calls)
        // releases them; before 2026-11-07 detach only dropped the reference, so a PC/AT modem's
        // TCP port stayed bound after its machine was gone.
        private static void DisposeShutdown(object machine)
        {
            if (machine is IDisposable disposable)
            {
                disposable.Dispose();
            }
        }
    }
}
