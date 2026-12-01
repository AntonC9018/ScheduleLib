# ScheduleLib

ScheduleLib parses Moldova State University (FMI) schedule documents (Word, Excel, and PDFs from
[fmi.usm.md/orar](https://fmi.usm.md/orar/)), exports timetables (PDF, ICS, Excel, and website
JSON), and synchronizes the teacher registry, Google Calendar, and Google Drive via the
`schedulelib` CLI.

Top-level directories hold .NET libraries, integrations, CLI, and tests in `src/`, design and
verification notes in `docs/`, and MSBuild targets and formatting scripts in `build/`.

## Setup and build

Install the **.NET 11 preview** SDK (`net11.0` in [Directory.Build.props](Directory.Build.props);
`11.0.100-preview.4` is verified in [docs/cli-verification.md](docs/cli-verification.md)).
Published framework-dependent builds require matching `Microsoft.NETCore.App` and
`Microsoft.AspNetCore.App` runtimes. Portable commands (DOCX, XLSX, PDF, ICS) run on Linux and
Windows; legacy `.doc` conversion requires Windows, .NET Framework 4.8, and Microsoft Word.

```sh
dotnet build src/MainCli/MainCli.csproj
DiffEngine_Disabled=true dotnet test src/MainCli/Tests/MainCli.Tests.csproj
build/format.sh --check --project src/MainCli/MainCli.csproj
```

Pass `DiffEngine_Disabled=true` in non-interactive shells so Verify snapshot mismatches fail without
launching an editor. See [docs/formatting.md](docs/formatting.md) for `--style` checks and
[docs/cli-verification.md](docs/cli-verification.md) for `All.sln` notes.

Publish platform-specific packages (keep each output directory intact so `data` stays bundled):

```sh
dotnet publish src/MainCli/MainCli.csproj -c Release -r linux-x64 \
  --self-contained false -o /tmp/schedulelib-publish/linux-x64
dotnet publish src/MainCli/MainCli.csproj -c Release -r win-x64 \
  --self-contained false -o /tmp/schedulelib-publish/win-x64
```

## Running the CLI

`schedulelib` runs one operation per invocation (use `dotnet run --project src/MainCli --` during
development) and takes options after the subcommand. Empty arguments and `--help` print available
commands and flags without loading schedules or contacting remote providers.

```sh
dotnet run --project src/MainCli -- --help
dotnet run --project src/MainCli -- config profiles --json
dotnet run --project src/MainCli -- query lessons --help
```

Use `--json` for a single schema-version-1 envelope on stdout or `--jsonl` for streamed JSON
lines, with diagnostics on stderr. Exports default to `output/RUN_ID` and record artifacts in
`schedulelib-manifest.json`, so `--output` never recursively clears unrelated files. See
[src/MainCli/README.md](src/MainCli/README.md) for output, cache, locking, and exit codes, and
[src/Features/FmiScheduleImport/README.md](src/Features/FmiScheduleImport/README.md) for the
standalone FMI PDF updater.

## Configuration and remote workflows

Academic year, semester, teacher identities, and default schedule sources live in C#
(`src/ScheduleDefaults` and `AppConfiguration`/`DefaultConfig` in `src/Features/Integration`).
Optional `schedulelib.json` files (in the OS user config directory under `ScheduleLib`, or
discovered upward via `--project`) overlay those defaults per `--profile TEACHER`. Do not store
secrets in `schedulelib.json`; configure Google, Microsoft, registry, and Moodle credentials via
.NET user secrets (`UserSecretsId` in [build/UserSecrets.props](build/UserSecrets.props)).

Remote commands (`drive publish`, `calendar sync`, `registry sync`, `registry cleanup-intake-labs`,
`registry import-grades`) preview by default and require `--apply` to mutate remote state.
Provision Google or Microsoft OAuth with `schedulelib auth login google` or
`schedulelib auth login microsoft`, each with `--profile TEACHER`; ordinary commands never open
browser consent. Detailed contracts live in [settings](src/MainCli/SETTINGS.md),
[authorization](src/MainCli/AUTH.md), [Calendar](src/MainCli/CALENDAR.md),
[Drive](src/MainCli/DRIVE.md), [grade import](src/MainCli/REGISTRY-GRADES.md),
[registry history](src/MainCli/REGISTRY-HISTORY.md), and
[registry sync](docs/development-notes.md#registry-cli-synchronization-197).
