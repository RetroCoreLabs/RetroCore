# RetroCore.Transports.Tcp

Layer-3 console transports — moves bytes between an IMachineConsole port and the outside world over TCP, plus headless / stdin-stdout transports. Ships NullTransport (discards output, useful for tests), StdInOutTransport (wires host stdin/stdout), and stubs for TcpListenTransport / TcpConnectTransport (telnet-style listen/connect, Wave 3) plus TelnetIacFilter for RFC 854 IAC stripping. Implements IConsoleTransport from RetroCore.Abstractions.

See the [API reference](https://retrocorelabs.github.io/RetroCore/api/RetroCore.Transports.Tcp.html) for the full surface area exposed by this NuGet package.

## Shared serial server

One telnet port for all of a machine's serial ports that are set to `shared` (design:
`docs/architecture/serial-port-shared-server-design.md`). A client connects, sees the
shared ports by the name the guest uses and the card's slot (`COM1 (tty0, ISA slot 1)`), each free or busy with who holds it
(`busy - telnet from 192.168.1.20`), and picks one: Enter takes the first free port, a busy port is
refused, and when none is free the client is told and disconnected. On the port, Ctrl+^ then M
brings the menu back and frees the port (Ctrl+^ twice sends one Ctrl+^ to the guest). By default
only this computer and the local network may connect.

- `TelnetPortSelectorServer` — the telnet side; one thread per client.
- `SshPortSelectorServer` — the SSH side (FxSsh 1.4.0): the same list and menu behind a login
  (user name with a password and/or a key file; nothing else gets in, and it does not start
  without one). Its host key is made once and kept in a file (`SshHostKeyFile`, ECDSA P-256 PEM,
  the same on Windows and Linux). Only current algorithms: no SHA-1, no CBC. It cannot limit
  clients by address (FxSsh does not give the server the client's address).
- `SharedPortClient` — one client of either side: menu, port, menu key, leaving. A client's port
  is attached and detached on the machine thread (`ICharacterDeviceRegistry.PostAttach` /
  `PostDetach`).
- `SharedPortBinding` — the transport on a port while a client is on it; its name says who
  (`shared server: telnet from 192.168.1.20`, `shared server: ssh login lab`).
- `SharedPortMenu`, `SharedPortTable`, `MenuKeyFilter`, `SharedSerialServerOptions` — the list,
  who holds which port (one table shared by both sides), the menu key, and the settings.

- 3270 terminals (2026-12-02): while 3270 mode is on (by default whenever the machine shares a
  3270 display station, `IBlockTerminalRegistry`), each telnet client is first asked for its
  terminal type (`TerminalTypeProbe`). A TN3270 client (`IBM-3278-n`, `IBM-3279-n`, optional `-E`,
  optional `@ADDRESS` or `@GROUP`) is given a free display station of its model
  (`SharedBlockTerminalClient`) or told on its own screen why not; any other client gets the menu
  as before. A TN3270 printer client (`IBM-3287-1`, the only 3287 form, RFC 2355 section 7.1;
  optional `@ADDRESS` or `@GROUP`) is given a free endpoint of kind `3287`, and a display client
  never is; a printer client that cannot be given one is closed without a message, since a
  printer has no screen. Auto mode is also on when the machine shares only a 3287. TN3270E is
  offered by the station's own session when its setting is on, not by this server. Settings
  `console.mux.3270...` in `SharedSerialServerOptions`.

The hosts start it with the CLI command `console.mux`.

<!-- BEGIN nuget-template-sections (auto-managed by src/eng/scripts/sync-package-readme-template-sections.ps1) -->

## Installation

```bash
dotnet add package RetroCore.Transports.Tcp
```

## Usage

```csharp
using RetroCore.Transports.Tcp;

// Usage examples to be added.
// See the API reference (linked at the top) for the full type surface.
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
gh api -X POST /repos/RetroCoreLabs/RetroCore.Transports.Tcp/pages -f build_type=workflow
```

If Pages is already enabled on the repo (HTTP 409), switch the source to
Actions instead:

```bash
gh api -X PUT /repos/RetroCoreLabs/RetroCore.Transports.Tcp/pages -f build_type=workflow
```

Equivalent UI path: **Settings → Pages → Source = "GitHub Actions"**.

After the next push to `master`, the site is live at:

```
https://retrocorelabs.github.io/RetroCore.Transports.Tcp/
```

Design + migration plan: `src/docs/docfx-publish-plan.md`
(monorepo-relative path; reference the repo's own copy after extraction).

<!-- END docfx-pages-setup -->
