# RetroCore.Adapters.Console.Zilog

Layer-2 console adapters bridging Zilog Z8530 SCC and Z80 SIO channels to IMachineConsole. Ships Z8530ChannelConsole and Z80Sio2ChannelConsole — each subscribes to its chip's transmit event and re-raises OnByteOutput. In the other direction TryWriteByte only queues: the caller is usually a transport's own thread (a COM port reader, a socket, an SSH session) or the UI's paste, and the chip must stay on the machine thread. Both adapters implement IQueuedInputConsole; the machine thread calls DeliverQueuedInput (through MachineBase.DrainConsoleInput, which every host calls before each run slice) to move the queue into the chip. The queue is a MachineConsole ring, the same one every plain console port uses. History retention is still the machine's job: wrap with HistoryBufferedConsole when late-attach replay is wanted. Sun-3, Sun-4m, TIKI-100 and TDV-2215 consume this package.

See the [API reference](https://retrocorelabs.github.io/RetroCore/api/RetroCore.Adapters.Console.Zilog.html) for the full surface area exposed by this NuGet package.

<!-- BEGIN nuget-template-sections (auto-managed by src/eng/scripts/sync-package-readme-template-sections.ps1) -->

## Installation

```bash
dotnet add package RetroCore.Adapters.Console.Zilog
```

## Usage

```csharp
using RetroCore.Adapters.Console.Zilog;

// One SIO channel as a console port. Transports write bytes from their own threads; the
// machine thread hands them to the chip through MachineBase.DrainConsoleInput.
Z80Sio2ChannelConsole serial0 = new Z80Sio2ChannelConsole(sio, channelA: true, portName: "serial0");

// Modem-control lines (ISerialPort). Requests from any thread reach the chip on the next
// DeliverQueuedInput, CTS before DCD, as real transitions the firmware can interrupt on.
serial0.SetSignal(ConsoleSignal.Cts, true);
serial0.SetSignal(ConsoleSignal.Dcd, true);
bool dtr = serial0.GetSignal(ConsoleSignal.Dtr);   // the chip's own output
```

## License

MIT License — see [LICENSE](LICENSE).

<!-- END nuget-template-sections -->

<!-- BEGIN docfx-pages-setup (auto-managed by src/eng/scripts/sync-package-readme-pages-setup.ps1) -->

## Publishing docs to GitHub Pages

This package ships a dormant `.github/workflows/docs.yml` that auto-publishes
the [DocFX](https://dotnet.github.io/docfx/) site to GitHub Pages on every push
to `master`. Once the package lives in its own GitHub repository, run this
one-time setup (requires `gh auth login`):

```bash
gh api -X POST /repos/RetroCoreLabs/RetroCore.Adapters.Console.Zilog/pages -f build_type=workflow
```

If Pages is already enabled on the repo (HTTP 409), switch the source to
Actions instead:

```bash
gh api -X PUT /repos/RetroCoreLabs/RetroCore.Adapters.Console.Zilog/pages -f build_type=workflow
```

Equivalent UI path: **Settings → Pages → Source = "GitHub Actions"**.

After the next push to `master`, the site is live at:

```
https://retrocorelabs.github.io/RetroCore.Adapters.Console.Zilog/
```

Design + migration plan: `src/docs/docfx-publish-plan.md`
(monorepo-relative path; reference the repo's own copy after extraction).

<!-- END docfx-pages-setup -->
