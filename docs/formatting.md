# Formatting

`build/format.sh` runs from any directory in Bash (or Git Bash on Windows). It needs Python 3.9+
and the repository's .NET SDK. The reasons for its design are in the
[formatter decision](decisions/formatter-retains-cleanupcode.md).

```sh
# Apply EditorConfig layout and required braces to the CLI.
build/format.sh --project src/MainCli/MainCli.csproj

# Verify without writing; suitable for a CI step.
build/format.sh --check --project src/MainCli/MainCli.csproj

# Also apply or check the style fixes of the CodingRules package.
build/format.sh --style --project src/MainCli/MainCli.csproj --path src/MainCli/AuthCommands.cs
build/format.sh --style --check --project src/MainCli/MainCli.csproj --path src/MainCli/AuthCommands.cs

# Include tests in the CLI slice, or narrow a solution run to selected paths.
build/format.sh --project src/MainCli/Tests/MainCli.Tests.csproj
build/format.sh --path src/MainCli
```

- `--path` is repeatable, and a directory includes its descendants.
- Prefer the project or path scope, so that formatting changes stay reviewable. A full-solution
  check is `build/format.sh --check`; a deliberate full-solution rewrite is `build/format.sh --yes`.
- `--style` adds only CR0800–CR0807, RCS0042 and RCS1016. A passing `--style --check` doesn't mean
  that the build has no other findings.
- Format once, after the edits and focused checks are done, with the smallest project that covers
  the changed files. A semantic check of one file takes about 20 seconds, and a whole target takes
  minutes.

After changing the wrapper itself, run `python3 -m unittest discover -s build/tests` and
`python3 build/verify-formatting.py`.
