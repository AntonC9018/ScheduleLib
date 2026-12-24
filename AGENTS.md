# Agent Instructions

Read and follow `.codingrules/agent-coding-rules.md` before changing C# code,
reviewing duplication or messages, or configuring builders.

- **Compatibility:** ScheduleLib is not published as a package and has no external consumers.
  Backward compatibility is not required. Update existing code directly when changing APIs;
  do not add compatibility wrappers, obsolete aliases, or migration shims unless explicitly requested.
- The default location for local ScheduleLib data is `~/.local/share/ScheduleLib`. Check there for user data such as topic CSVs and manifests when a task refers to local data; keep its contents private and out of repository commits.
- **Tasks:** use [GitHub Issues](https://github.com/AntonC9018/ScheduleLib/issues) for all shared project work. See [docs/task-management.md](docs/task-management.md) for the `gh` workflow, dependencies, and agent coordination.
- **CodingRules analyzer:** `Anton.CodingRules` is pinned in `Directory.Build.props` and restored from `nuget.org`.
- **Code style:** follow [.agents/coding-standards.md](.agents/coding-standards.md) and the
  CodingRules standards it links.
- **Documentation:** record decisions as ADRs in [docs/decisions](docs/decisions/README.md). Don't
  add development notes, plans, evidence or verification reports: the Git history and the issues
  hold them. Comment code only for outside context that the code and the ADRs don't show.
- **Tests:** set `DiffEngine_Disabled=true`, so that snapshot mismatches fail without opening a diff
  viewer.

## Non-Interactive Shell Commands

**ALWAYS use non-interactive flags** with file operations to avoid hanging on confirmation prompts.

Shell commands like `cp`, `mv`, and `rm` may be aliased to include `-i` (interactive) mode on some systems, causing the agent to hang indefinitely waiting for y/n input.

**Use these forms instead:**
```bash
# Force overwrite without prompting
cp -f source dest           # NOT: cp source dest
mv -f source dest           # NOT: mv source dest
rm -f file                  # NOT: rm file

# For recursive operations
rm -rf directory            # NOT: rm -r directory
cp -rf source dest          # NOT: cp -r source dest
```

**Other commands that may prompt:**
- `scp` - use `-o BatchMode=yes` for non-interactive
- `ssh` - use `-o BatchMode=yes` to fail instead of prompting
- `apt-get` - use `-y` flag
- `brew` - use `HOMEBREW_NO_AUTO_UPDATE=1` env var
