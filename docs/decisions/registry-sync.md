# Registry synchronization

- **Status:** accepted 2026-10-14, with the later changes dated below; implemented.
- **Scope:** which registry lists receive a lesson, how attendance and lesson changes map onto
  them, and how topic manifests are scoped.

## Lecture destinations (#234, #235)

- An omitted registry language suffix means Romanian, not every language.
- Derive routing automatically from schedule audiences and registry lists.
  Prefer shared lecture coverage within the correct language, suppressing
  individual writes for students already covered. For partial shared coverage,
  use the shared list plus individual destinations for the remaining audience.
- RVA Romanian lectures for IA2401 and IA2402 belong in `IA24(RVA)`.
  Russian lectures for IA2403 and IA2404 belong in `IA2403(RVA)ru` and
  `IA2404(RVA)ru`. Those Russian lists retain their lectures.
- SAWM Romanian lectures belong in the joint `I_IA24(SAWM)` list. Russian
  lectures use `IA24(SAWM)ru` and the appropriate I-faculty Russian lists by
  audience. The teacher confirmed this in #234.

## Cross-list lab fallback for split rosters

Owner decision agreed on 2026-10-12 (confirming USM registry administration
guidance for missing language-subgroup lists such as `DJ2502(en)`):

- Prioritize dedicated group or subgroup lists whenever they exist.
- When an attendance worksheet for a non-lecture (`Lab` or `Seminar`) audience
  contains active students missing from every primary-routed destination for
  that lesson, and those students appear on a unique disjoint whole-group
  ordinary list for the same course (for example, `DJ2503` English C++ students
  enrolled on `DJ2502ru`), write separate scoped entries (`Topic (scope)`) for
  that audience onto that host list.
- When one subgroup list of the host group contains every uncovered student,
  host the scoped entries on the smallest such list instead of the whole-group
  list (owner decision, 2026-12-02).
- Fill attendance marks on fallback entries only for the matched uncovered
  students, leaving every other student on the host list blank (`Attendance.None`).
- Reconcile fallback entries in a separate pass that only matches remote rows
  explicitly carrying a fallback scope, so unscoped legacy rows, moved subgroup
  labs, and unowned assessments on the host list are never adopted or deleted.
- When a host list mixes its own lectures with active or previously written
  foreign-scoped fallback entries, label the host's own topics with `(scope)` so
  all entries stay identifiable without label churn if a fallback later retires.
- Skip fallback with a `registry-roster-fallback-skipped` diagnostic when an
  uncovered student is already enrolled in another subgroup list of their own
  group, matches multiple active roster rows on the host, or appears on multiple
  disjoint whole-group hosts.

## Attendance and teaching changes (#232)

- Match attendance columns positionally in lesson order when time/type is
  absent, including multiple lessons of the same type on one day and mixed
  Curs/Lab lessons. Available date, type, time and sheet context constrain
  matching. Do not reject a column solely because several lessons share its
  date; the proposed ambiguity warning was superseded by positional matching.
- For Curs attendance, prefer a matching shared sheet; otherwise use individual
  group sheets. Do not add support for sheet names listing multiple groups.
- An attendance date with no matching lesson produces a warning and remains
  unbound. Keep valid dates usable. Suggest possible missing original lessons
  and a teacher-config correction; do not infer a skipped lesson from missing
  attendance alone or automatically confirm a move.
- Support three distinct teacher-config actions: skip, extra and reschedule
  (`from` to `to`). A reschedule removes the original slot and adds its
  replacement; an extra lesson adds a slot without replacing another.
- Select existing lessons with the smallest supplied filter in the current
  teacher's schedule. One match succeeds; zero is an error; several require
  refinement or explicit `matchMultiple`, which selects all matches. Extra
  lessons can use a selected lesson as a template plus a new date/overrides.
- Bulk reschedules preserve original times. To change times, reschedule each
  lesson individually. The proposed list of replacement times was withdrawn.
- Assign topics in actual teaching order within each topic sequence after
  applying the changes. Skips consume no topic, extras consume the next topic,
  and reschedules change slot order rather than carrying the original topic.
  Topics beyond the final available slot remain pending.
- A confirmed matching extra lesson or reschedule resolves the unmatched-date
  warning. Suggestions with multiple plausible originals remain suggestions.

## Topic manifest partitions (#233)

Keep the existing schema. Use separate manifest entries referencing the same CSV
when scopes differ, or omit all partition filters when every partition should
match. No new additional-partitions flag or `partitions` list is required.

Omitting all partition filters covers both unrestricted (`Any`) lessons and
specializations. Specifying `specialization: DezvoltareaAplicatiilor` excludes
unrestricted lessons; `wholeGroupOnly: true` excludes specialization lessons.
Removing only the specialization field while retaining `wholeGroupOnly` does
not broaden the entry to every partition. Other course/group/semester filters
still apply.
