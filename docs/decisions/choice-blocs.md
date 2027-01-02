# Choice blocs belong to groups, registry labels to lessons

- **Status:** accepted 2027-01-02.
- **Scope:** how optional subjects are represented, and which students attend their lessons.

## Problem

A student of the third year picks one subject from each of three packages. The model had one
`Alternative` and one `Specialization` per lesson, each a single axis. Subjects of different
packages therefore excluded each other, or were bundled into tracks that the study plan doesn't
have.

## Decision

`Group.ChoiceBlocs` holds the packages of the group's study plan. They are declared next to the
implicit splits in `ScheduleDefaults.Config`, by the course names that the schedule uses. A lesson's
option follows from its course, unless the lesson's `Alternative` names an option.

`OpenChoices` is the one place that decides which choices a group has and which lessons a selection
includes. Filtering, student combinations and overlap validation use the same rule.

Lessons keep the `Specialization` that they had. The online registry names its groups by it, and
topic and registry settings select by it. Once an option is declared, the specialization no longer
says who attends.

## Consequences

- A group has a student schedule for every combination of its packages, so third-year groups get
  more of them than before.
- Lessons of different blocs in one slot are a real conflict for the students who take both, and
  overlap validation reports it. Known ones are in the allowlist.
- A subject that no bloc declares is shared by the whole group. When a timetable introduces or
  renames an optional subject, it needs an entry in `Config`.
- Blocs are part of the cached schedule. Older caches are read again from their sources.
