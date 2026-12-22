# Scope plans for context-dependent dependencies

- **Status:** accepted 2026-11-18 ([#282][282]); implementation tracked by [#247][247].
- **Scope:** how workflows (CLI commands, later GUI actions and a CLI server) receive context
  values such as settings and the loaded schedule through dependency injection.
- **Background:** [research note][research]; prototype on branch `prototype/context-deps-282`
  (never merged), `prototypes/context-deps-282/`.

## Problem

A workflow needs context values (data directory, settings profile, loaded schedule) deep in a
dependency graph. Microsoft DI has no per-scope registrations, so the alternatives are passing
values through every layer, ambient state, or one container per invocation. Today each CLI
command builds its own container from runtime arguments, and resolving `Schedule` before
`InitializeSchedule` silently yields an empty schedule.

## Decision

Workflows run in planned scopes of `Anton.Utilities.DependencyInjection.ScopePlans`. How those work,
and why, is recorded [with the package][record]. This record covers what ScheduleLib does with them.

- **Bundles:** one initializer produces a value from which factories project others;
  the initializer runs once. `ScheduleBuilder` becomes such an immutable bundle for
  `Schedule`, the lookup module and the teacher remappings.
- **Verification:** a test checks that `FindPlanErrors` finds none in the CLI's registrations,
  which covers every command and every workflow it can open.
- **Children that always run with the parent are constructor parameters,** such as the export
  handlers of `drive publish`. Conditional or repeated ones are forks, such as the Moodle-copy
  workflow that grade import runs per quiz over its registry session.

### Settings

- `AddConfigsServices`, `AddOnlineRegistry` and `TreeBuilder` live in the root container.
- A seed `SettingsSelection { ProjectPath?, Profile?, CalendarName? }` comes from CLI options.
- `ResolvedSettings` is an initialized value built from it.
- Derived from it: an immutable `TeacherLayerConfig`, a plain `ScheduleDerivationOptions`
  (no `IOptions`) and `IMarkerDataHelper`. Profile-specific behaviour is data.
- Hosts without settings register `TeacherLayerConfig` as a seed and supply it when a scope
  opens. Choosing another teacher means another marker in another scope; markers never change.

### CLI integration (#247)

- `Anton.Utilities.DependencyInjection.CommandDotNet` gives the commands registered with
  `AddCommand` their constructor parameters from a per-invocation scope; they inject
  `ScopeForkFactory<THandler>`.
- Argument classes that commands share become seeds through `AddArguments`; a command passes its
  other seeds when it opens the workflow.
- A failure to end the command's services comes out of the runner after the command's result, so
  `CliHost` reports it without writing a second result.
- Tests replace values through `ReplaceScopeValue`, or `RemoveScopeValue` then `AddInitialized`,
  and run commands through the real host, removing the `virtual` seams and the CR1400 suppression.
- The GUI is removed from the solution until it moves to scope plans under [#283][283];
  reverting the removal commit restores it.

### Logging

- One Serilog `ReloadableLogger` (`CreateBootstrapLogger`) is registered in the root container.
  After CommandDotNet parses the arguments, the CLI reloads it into console mode (stderr) or
  JSONL mode writing to the invocation's `CliOutput`. `CliAmbient` is removed.
- This is per process. A CLI server needs per-request routing (deferred).

### Schedule

- The flaws of the mutable singleton `ScheduleBuilder` come from working around Microsoft DI,
  so the schedule model is refactored now: loading produces an immutable value per scope,
  and the builder is used only while loading.
- `ScheduleBuilder` is not a DI service. A schedule initializer turns the source seed into an
  immutable `LoadedSchedule`:
  - `Schedule`, with the lab-merge projection (`ScheduleDerivationOptions`) applied,
    so lesson ids agree everywhere;
  - an immutable `ScheduleLookup` (teachers by last name, groups by name, lessons by course),
    replacing `LookupModule`. Its `CourseNameIndex` finds courses by name and alias, then by
    unified name, replacing the unifier's mutable `SlowCourses`.
- `Schedule` and `ScheduleLookup` are derived from it; `LookupFacade` is an ordinary scoped
  service over them. Its consumers are scoped too. `ScheduleProvider`, `InitializeSchedule`
  and the `LookupModule` registration are removed; the builder keeps `LookupModule` internally
  while loading.
- Lookups never write: fuzzy course matches are computed and returned, not stored as aliases.
- Post-processing runs once. On a cache miss the initializer fills a local builder, builds,
  saves and returns that result; on a cache hit it reads the `Schedule` directly and builds the
  lookup from it (ids are list positions in both). The cache format version is bumped.
- `Remappings` is a singleton built from the static remapping configuration, independent of
  the schedule. The builder and post-load consumers (`TeacherNameMapper`,
  `SubGroupNameRemapper`, the cache identity) share it.

## Deferred ideas

- Per-request log routing for a CLI server.
- Reusing a previous builder to recreate a schedule incrementally (for example after a source
  changes) instead of loading from scratch. The once-only build must not rule this out.
- How remapping logic and model pieces used both while building and after loading are shared;
  needs analysis beyond moving `Remappings` out of the builder.

## Migration notes

Codebase findings from the design (November 2026):

- Each CLI command builds its own container and repeats the sequence
  "load settings, build provider, `InitializeSchedule`, open scope, resolve handler"
  in about ten places (`CliHost.cs`, `ExportCommands*.cs`, `Commands.Calendar.cs`, …).
- `InitializeSchedule` mutates a singleton `ScheduleBuilder`; resolving `Schedule` before it
  silently yields an empty schedule (`Registration.cs`, `ScheduleInitialization.cs`).
- Hidden state that should become seeds: `CliAmbient` (`AsyncLocal`),
  the mutable scoped `TeacherLayerConfig`, and `ResolvedSettings` with its private container.
- Sub-workflows already exist: `drive publish` runs export handlers in one scope;
  grade import reuses the registry session through `IConfiguredRegistrySession.Services`.
- Obstacles to convert gradually: about eight classes injecting `IServiceProvider`,
  `ActivatorUtilities` with runtime arguments, about ten lambda registrations,
  and `ScheduleBuilderInitializer` opening its own scope.

[282]: https://github.com/AntonC9018/ScheduleLib/issues/282
[247]: https://github.com/AntonC9018/ScheduleLib/issues/247
[283]: https://github.com/AntonC9018/ScheduleLib/issues/283
[research]: ../context-dependent-dependencies.md
[record]: https://github.com/AntonC9018/Utilities/blob/main/docs/decisions/scope-plans.md
