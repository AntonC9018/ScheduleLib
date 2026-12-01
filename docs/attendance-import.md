# Attendance workbook settings

Each `LessonAttendanceConfig.sources` entry can configure its workbook layout:

| Setting | Default | Purpose |
| --- | --- | --- |
| `studentNameColumn` | Automatic | Optional one-based override. With headers enabled, recognize the student-name header, skip number headers (`Nr.`) and fully empty columns, then fall back to the first populated column. With `Nothing`, default to column A. |
| `headerFormat` | `Auto` | Select `Date` to require date headers. `LessonType`, `Nothing`, and `IgnoreHeader` retain their existing behavior. |
| `dateMode` | `Ignore` | Select `ValidateAndBind` to match attendance to scheduled lesson dates. The default preserves legacy column-order matching. |
| `worksheetNames` | `{}` | Map worksheet shorthand to a schedule lesson name, including course, group, lesson type, and subgroup when needed. |

For a numbered workbook, configure a source like this (replace the course,
group, file path, and worksheet names with the actual schedule values):

```json
{
  "filePath": "attendance.xlsx",
  "headerFormat": "Date",
  "dateMode": "ValidateAndBind",
  "worksheetNames": {
    "IA2601 shorthand": "Course name IA2601 (lab)"
  }
}
```

Set the source collection using `schedulelib config set LessonAttendanceConfig.sources
'<JSON array>' --scope user --profile '<teacher>'`. Sources are keyed by file path;
setting a matching source updates it through the usual layered configuration.
An omitted alias map inherits; a supplied alias map replaces the previous map.
Worksheet aliases must identify an unambiguous lesson in the selected schedule.
Group-only sheet names can remain unmapped when the group identifies one lesson;
course/subgroup shorthand can use aliases without renaming the workbook.

Worksheets with no meaningful content are skipped before header validation or
lesson lookup, including formatting-only, whitespace-only, and empty table
worksheets. Worksheets with attendance headers still retain their header data.

Dates may be native Excel dates or text such as `02.09`, `02.09.2026`,
`02/09/2026`, or `2026-09-02`. Native dates and dates with a year match
exactly; text without a year matches month and day. Optional type labels such as
`07.09 curs` or `curs 05.10` and optional start times such as `08.09 09:45` or
`08.09 09:45 lab` constrain matching when present.

Under `ValidateAndBind`, attendance columns bind to the teacher's effective
scheduled lessons on each date in two passes:

1. Columns with an explicit time anchor to their matching scheduled start time
   (also checking any explicit lesson type). Duplicate timed columns on the
   same slot stay unbound.
2. Remaining untimed columns bind in left-to-right column order to remaining
   scheduled occurrences in chronological order on that date. Repeated lessons
   of the same type on one day and mixed `Curs`/`Lab` single-group worksheets
   bind positionally without requiring type or time headers. If a date has more
   untimed columns than remaining scheduled occurrences, all untimed columns on
   that date stay unbound instead of guessing.

`ValidateAndBind` requires dates throughout the attendance header. Leading
metadata columns and fully empty columns are ignored. Blank cells in a dated
attendance column still mean present; they do not remove that column. Without
recognized attendance headers (`dateMode = "Ignore"`), blank attendance columns
retain their meaning as days when everyone is present, and column order counts
effective scheduled lessons after `LessonChangesConfig` adjustments.

Only effective scheduled lessons receive attendance: extra dates in a workbook
do not create lessons. Any attendance column with no matching effective lesson
remains unbound and emits an `unmatched-attendance-date` warning listing the
closest unbound scheduled lessons, while valid dates on the same worksheet
remain bound.

For shared `Curs` lectures, a matching shared `Curs` worksheet takes precedence
over individual group sheets. When no shared `Curs` worksheet exists, dated
individual group worksheets compose automatically.

Manual schedule adjustments (skipped classes, reschedules, and extra make-up
lessons) live in the per-teacher `LessonChangesConfig.changes` setting:

```json
{
  "LessonChangesConfig": {
    "changes": [
      {
        "id": "skip-week1-lab",
        "kind": "Skip",
        "match": {
          "course": "Course name",
          "group": "IA2601",
          "lessonType": "Lab",
          "date": "2026-09-01"
        }
      },
      {
        "id": "move-week2-lab",
        "kind": "Reschedule",
        "match": {
          "course": "Course name",
          "group": "IA2601",
          "lessonType": "Lab",
          "date": "2026-09-08"
        },
        "to": { "date": "2026-09-10", "time": "11:30:00" }
      },
      {
        "id": "extra-lab",
        "kind": "Extra",
        "match": { "course": "Course name", "group": "IA2601", "lessonType": "Lab" },
        "to": { "date": "2026-09-03", "time": "13:15:00" }
      }
    ]
  }
}
```

Selectors match within the selected teacher's effective schedule (after lab
merges). `match.group` matches any lesson whose audience includes that group, so
targeting one group of a shared multi-group lecture affects that shared lecture
for its entire audience. Exactly one match is required unless
`matchMultiple: true` is set; bulk rules preserve original lesson times and
reject `to.time`. Adding a matching `Reschedule` or `Extra` rule resolves
`unmatched-attendance-date` warnings. Topics follow actual teaching order after
applying changes: skips consume no topic, extras take the next topic, and
reschedules move into their new chronological position.

The importer accepts empty cells for present, `a`/`np` for absent, `am` for
motivated absence, and `na` for not applicable. Existing `cellValueFormat` and
`repeatedCourseBehavior` settings remain available per source.

The regression fixture `src/Features/Tests/OnlineRegistry/data/numbered-attendance.xlsx`
preserves a 13-sheet numbered workbook's dates, styles, blank rows, and mixed
headers, with synthetic student names and cleared document metadata.

Keep editing one canonical workbook, including its original subgroup sheets. When
`ScheduleDerivationConfig.autoMergeLabSubGroups` proves a whole-group lab merge,
the reader resolves the old numeric subgroup sheets against the active lab and
combines their student rows in memory. Configured `RegistryConfig.labMerges`
receive the same attendance projection. No generated or merged workbook is
needed, and the source workbook is opened read-only on each run.

The projection preserves course, parent group, specialization, alternative, and
lesson type. With the default `dateMode = "Ignore"`, each subgroup's nth lab
column maps to the nth merged lab. With `ValidateAndBind`, each subgroup keeps
its own dates; missing or ambiguous columns leave those students' registry marks
unchanged. A subgroup Lab column dated on the subgroup's own pre-merge lab, which
has no merged lab on that date, binds to the closest unbound merged lab between
the neighbouring exactly-bound columns and emits `shifted-merged-lab-attendance-date`.
When that window has fewer free merged labs than such columns, they stay unbound
with `unmatched-attendance-date`. Dated and ordinal sheets cannot be combined in the same lab audience.
A missing trailing source column leaves attendance unchanged instead of assuming
present. Duplicate students across subgroup sheets are rejected. An explicitly
provided whole-group sheet takes precedence for compatibility with older setups.
Worksheet aliases can retain shorthand sheet names without modifying the Excel
file. Source lists should contain only the canonical workbook for new setups.

Registry course labels can be mapped separately from worksheet names using
`RegistryConfig.courseNames`. This map runs before automatic registry course
lookup and can be scoped to one teacher. For example:

```sh
schedulelib config set RegistryConfig.courseNames '{"Registry label":"Schedule course name"}' --scope user --profile '<teacher>'
```

An explicit alias with an unknown schedule target is reported as unmatched;
it does not fall back to the original label. Supplying a map replaces the map
from earlier layers; omitting it inherits the earlier map. Course aliases do not
change group or specialization matching, or override teacher assignments.

Registry course matching parses trailing `(BaDe)`, `(FrDe)`, and `(BaDe&FrDe)`
elective classifications separately from the course name. Exact configured
aliases take precedence; otherwise course lookup falls back to punctuation,
spacing, case, and diacritic normalization. Longer names (at least 12 normalized
characters) may differ by at most `RegistryConfig.courseNameMaxDistance`
characters (default 2), capped at 10% of the input length. Matching requires one
unique course within the tolerance, including all its known aliases. Set the
maximum distance to zero to disable edit-distance matching. Unknown annotations
are not discarded by fuzzy matching.

Calibration against the current schedule's 110 aliases for 66 courses found no
cross-course pairs inside that tolerance. The observed UI/UX spelling difference
has normalized distance zero; the Node.js/server-side wording differs by eight
characters and requires an explicit semantic alias. These measurements support
the conservative tolerance, not unrestricted similarity matching.

`RegistryConfig.skipAttendance` can exclude a registry audience such as
`FrecventaRedusa` before its lesson list is fetched. Configure
`RegistryLessonFilterConfig.skipAttendance` as well to retain the lesson-level
filter.

Registry destination routing applies distinct precedence by lesson type within
each ordinary/SE variant and language:

- Lectures (`Curs`, `Prelegere`) prefer shared multi-parent destinations over
  individual group lists. Individual lists receive lectures only for parents
  not covered by a shared destination, and previously published lectures left
  on suppressed individual lists are preserved rather than deleted or
  overwritten.
- Labs and seminars prefer dedicated per-group destinations. When no dedicated
  per-group destination exists, synchronization falls back to a matching
  intake or combined destination with explicit audience scope.
- Equal-precedence destination ties skip writing and emit
  `ambiguous-registry-destination` instead of choosing by list order.

To remove redundant labs previously published into intake destinations that now
have dedicated per-group destinations, use the separate cleanup operation. It
selects the current semester's unsafe destinations with matching labs for the
selected teacher, preserves scoped fallback labs, other lesson types, and
explicit group destinations, and does not load attendance workbooks or topic
sources:

```bash
schedulelib registry cleanup-intake-labs --profile "Teacher Name" --json
schedulelib registry cleanup-intake-labs --profile "Teacher Name" --apply --json
```

The preview lists every deletion and counts recorded attendance marks that it
would remove. Apply rereads each lab's date, type, topic, and attendance before
deleting it and confirms that its column disappeared. If the registry leaves the
column unchanged, cleanup reports the refused deletion as omitted and continues.
Changed columns or failed confirmation reads stop cleanup; successful earlier
deletions remain applied. Cleanup uses the same registry account lock as
synchronization and never retries a deletion automatically. It does not recreate
labs in corrected sections.

`RegistryConfig.extraLessonInstanceAction = "Delete"` is the existing policy for
surplus lessons after ordinary positional reconciliation. Its default is
`"LeaveAlone"`; `"DeleteWithoutDataLoss"` is unsupported. This policy does not
clean skipped intake destinations and is unnecessary for the targeted command.

Genuinely shared lectures can compose dated attendance from individual parent
sheets when no combined sheet exists. A missing or ambiguous date leaves that
parent's attendance unchanged; separate headerless sheets do not provide enough
information for shared-audience ordinal matching.

`RegistryConfig.studentNames` maps explicit registry student-name spellings to
attendance-sheet names for the selected teacher. Matching still uses the existing
name comparer; unlisted students and aliases whose target has no attendance row
remain unchanged. Supplied maps replace earlier-layer maps, as with course aliases.
