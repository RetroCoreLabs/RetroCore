# Testing Econet

How to retest the Econet / AUN stack — the offline unit tests and the live round-trip against a
real AUN file server (RetroFS).

All commands are copy-paste ready with full paths. They assume PowerShell on Windows.

---

## 1. Offline unit tests (no server needed)

This is the everyday retest — fast, deterministic, no external dependency. It covers the AUN
packet codec, the four-way-handshake synthesis, immediates, BeebEm-raw mode, the UDP link, and
the subnet auto-map.

```
dotnet test "E:\Dev\Repos\Ronny\RetroCore\src\Buses\RetroCore.Buses.Econet\tests\RetroCore.Buses.Econet.Tests.csproj" -c Debug
```

The live test below is `[Explicit]`, so it does **not** run here — a normal `dotnet test` never
fails just because a server is down.

---

## 2. Live round-trip test against a real file server

This sends a real Acorn file-server `I AM` login over AUN/UDP and waits for the server's reply.
It proves our AUN wire format interoperates with real file-server software.

**Prerequisite:** an AUN file server listening on UDP (default `127.0.0.1:32768`). For RetroFS,
start it first, then run:

```
dotnet test "E:\Dev\Repos\Ronny\RetroCore\src\Buses\RetroCore.Buses.Econet\tests\RetroCore.Buses.Econet.Tests.csproj" -c Debug --filter "FullyQualifiedName~EconetLiveServerTests"
```

To see the actual server dialogue (the `I AM` / ACK / response lines), add a detailed logger:

```
dotnet test "E:\Dev\Repos\Ronny\RetroCore\src\Buses\RetroCore.Buses.Econet\tests\RetroCore.Buses.Econet.Tests.csproj" -c Debug --filter "FullyQualifiedName~EconetLiveServerTests" --logger "console;verbosity=detailed"
```

The test source is here:

```
E:\Dev\Repos\Ronny\RetroCore\src\Buses\RetroCore.Buses.Econet\tests\EconetLiveServerTests.cs
```

---

## 3. Setting a different username / password (and host / port)

The live test logs in as `SYST` with no password by default. Override it with environment
variables — no code changes needed. Set them in the same PowerShell session, then run the test.

| Variable          | Default       | Meaning                                  |
|-------------------|---------------|------------------------------------------|
| `ECONET_USER`     | `SYST`        | The username to log in as                |
| `ECONET_PASS`     | (empty)       | The password (omit for users with none)  |
| `ECONET_FS_HOST`  | `127.0.0.1`   | The server host / IP                      |
| `ECONET_FS_PORT`  | `32768`       | The server UDP port                       |

The test builds the login command as `I AM <user>` when no password is set, or
`I AM <user> <password>` when one is.

### PowerShell

Log in as `SYST` with a password:

```
$env:ECONET_USER = "SYST"
$env:ECONET_PASS = "mypassword"
dotnet test "E:\Dev\Repos\Ronny\RetroCore\src\Buses\RetroCore.Buses.Econet\tests\RetroCore.Buses.Econet.Tests.csproj" -c Debug --filter "FullyQualifiedName~EconetLiveServerTests" --logger "console;verbosity=detailed"
```

Log in as a different user on a different server:

```
$env:ECONET_USER = "RONNY"
$env:ECONET_PASS = "secret"
$env:ECONET_FS_HOST = "192.168.1.50"
$env:ECONET_FS_PORT = "32768"
dotnet test "E:\Dev\Repos\Ronny\RetroCore\src\Buses\RetroCore.Buses.Econet\tests\RetroCore.Buses.Econet.Tests.csproj" -c Debug --filter "FullyQualifiedName~EconetLiveServerTests" --logger "console;verbosity=detailed"
```

Clear the overrides again (back to `SYST` / no password / localhost):

```
Remove-Item Env:ECONET_USER, Env:ECONET_PASS, Env:ECONET_FS_HOST, Env:ECONET_FS_PORT -ErrorAction SilentlyContinue
```

### cmd.exe

```
set ECONET_USER=SYST
set ECONET_PASS=mypassword
dotnet test "E:\Dev\Repos\Ronny\RetroCore\src\Buses\RetroCore.Buses.Econet\tests\RetroCore.Buses.Econet.Tests.csproj" -c Debug --filter "FullyQualifiedName~EconetLiveServerTests" --logger "console;verbosity=detailed"
```

---

## 4. Where the server keeps users + passwords (RetroFS)

The username/password above is what the **client** (the test) logs in *with*. The **server**
holds the user database. For RetroFS it lives under the Econet root:

```
C:\Users\ronny\OneDrive\Documents\RetroFS\econet-root\Passwords
```

`SYST` is the built-in system-manager account. On a real Acorn file server you manage users by
logging in as `SYST` and issuing file-server commands (`*NEWUSER <user>`, `*PASS <old> <new>`,
`*PRIV <user> S`, …) — these are sent exactly like `I AM`, as a command on port `&99`. Check the
RetroFS server's own documentation for how it expects passwords to be set, since the on-disc
`Passwords` format is the server's, not ours.

---

## 5. Reading the server's reply

The live test prints the exchange. A file-server reply payload starts with two bytes —
a command code and a **return code** — followed by any text. Common return codes:

- `00` — success (followed by the directory handles on a successful `I AM`).
- `BC` — *Wrong password*.
- `BB` — *User not known*.
- `FE` — *Already logged in* (that station already has a session).

So a reply of `00 BC 57 72 6F 6E 67 …` decodes as return code `&BC` + the text `Wrong password`.
Any reply at all — even an error — proves the AUN transport round trip works; return code `00` on
an `I AM` means a full, authenticated login succeeded.

---

## What "green" means

- **Unit suite (section 1):** all tests pass with no server — the protocol + transport are sound.
- **Live test (section 2):** the server ACKs the command and sends a login response that we ACK
  back. A pass means our AUN stack interoperates with real file-server software end to end.
