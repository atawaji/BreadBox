# Bread.Launcher

Command-line installer, upgrader, rollback, uninstaller, verifier and update checker for Bread.
It is a console executable built as part of `Bread.sln` and copied beside `Bread.exe` into the
Desktop output directory. Every command drives the same `InstallationService` and `UpdateService`
the Desktop **Install & Update** page uses, writes the same install manifest/history, and never
modifies configuration under the config directory (`%LocalAppData%\Bread` by default).

## Build

```
dotnet build Bread.sln -c Release
```

The executable and its files land in `src\Bread.Desktop\bin\Release\net10.0-windows10.0.26100.0\`
as `Bread.Launcher.exe`, `Bread.Launcher.dll` and `Bread.Launcher.runtimeconfig.json`. It can also be
built on its own:

```
dotnet build src\Bread.Launcher\Bread.Launcher.csproj -c Release
```

## Commands

```
Bread.Launcher install       --package <zip> --version <semver> [options]
Bread.Launcher upgrade       --package <zip> --version <semver> [options]
Bread.Launcher rollback      [options]
Bread.Launcher uninstall     [options]
Bread.Launcher verify        [options]
Bread.Launcher check-update  [options]
```

Run `Bread.Launcher --help` for the abbreviated usage text.

| Command | What it does |
| --- | --- |
| `install` | Extracts and installs a zip package into a fresh install directory, writes `install-manifest.json` and a history entry. Refuses a non-empty unmanaged directory. |
| `upgrade` | Installs a newer package over an existing managed installation. The previous files are backed up under `.rollback\previous` first, so `rollback` can restore them. |
| `rollback` | Restores the previous version saved by the last upgrade, removes files introduced by the newer version and records the rollback in the history. |
| `uninstall` | Removes every program file recorded in the manifest plus the manifest, history and rollback directory. Configuration under `--config-dir` is preserved. A non-empty directory left with unmanaged files is kept. |
| `verify` | Prints install/config directories, installed manifest summary, manifest SHA-256/size verification result and dependency checks. Exits `1` when verification fails or a required dependency is missing. |
| `check-update` | Fetches the release feed, selects the newest release for the channel and prints the matching architecture package name, download URL, SHA-256 and release notes. Reads the channel from persisted settings when `--channel` is not given. |

## Options

| Option | Used by | Meaning |
| --- | --- | --- |
| `--package <path>` | `install`, `upgrade` | Zip package containing `Bread.exe` at the archive root or inside a single top-level folder. Required. |
| `--version <semver>` | `install`, `upgrade` | Version recorded in the manifest, for example `2.1.0` or `2.2.0-preview.1`. Required. |
| `--install-dir <path>` | all except `check-update` | Managed install directory. Default `%LocalAppData%\Programs\Bread`. |
| `--config-dir <path>` | all | Configuration directory; read for the default channel and preserved by uninstall. Default `%LocalAppData%\Bread`. |
| `--channel <Stable\|Preview>` | `install`, `upgrade`, `check-update` | Release channel recorded in the manifest and used for feed selection. Default `Stable`. Prerelease versions are refused on `Stable`. |
| `--sha256 <hex>` | `install`, `upgrade` | Expected package SHA-256; `sha256:<hex>` is also accepted. A mismatch aborts before anything is written. |
| `--release-notes-file <path>` | `install`, `upgrade` | UTF-8 text file stored as release notes in the manifest. |
| `--release-url <url>` | `install`, `upgrade` | Release page URL stored in the manifest. |
| `--allow-unsigned` | `install`, `upgrade` | Explicit opt-in for a package whose extracted `Bread.exe` has no Authenticode signature. A signature that is present and invalid is always refused. |
| `--feed-url <url>` | `check-update` | Release feed URL. Default: `https://api.github.com/repos/atawaji/BreadBox/releases`. Also accepts the custom `bread-release-feed` schema 1 document. |

## Signature policy

After package extraction the launcher verifies the Authenticode signature of `Bread.exe`:

- **Verified** — accepted.
- **Not signed** — refused unless `--allow-unsigned` is passed; the manifest and history record the explicit unsigned opt-in.
- **Invalid** — always refused, even with `--allow-unsigned`.

## Exit codes

- `0` — command succeeded.
- `1` — operation failed (signature, digest, package shape, manifest, feed or install error).
- `2` — invalid arguments or usage error.

## Examples

Install a package:

```
Bread.Launcher install --package .\Bread-2.1.0-win-x64.zip --version 2.1.0 --sha256 <hex> --release-notes-file .\notes.md --release-url https://example.test/releases/2.1.0
```

Upgrade an existing installation, then roll back if needed:

```
Bread.Launcher upgrade --package .\Bread-2.2.0-preview.1-win-x64.zip --version 2.2.0-preview.1 --channel Preview
Bread.Launcher rollback
```

Verify, check for an update, and uninstall while keeping configuration:

```
Bread.Launcher verify
Bread.Launcher check-update --channel Stable
Bread.Launcher uninstall
```
