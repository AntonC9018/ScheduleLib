# The schedule service keeps one timetable in memory

- **Status:** accepted 2027-01-02.
- **Scope:** `src/ScheduleService`. It carries out [#57][57], [#73][73] and the subscriptions of
  [#56][56].

## Problem

Students and teachers need the current timetable filtered for them, as an API, in their calendars
and as notifications. The service runs unattended on one machine of the university, and is asked
much more often than the timetable changes.

## Decision

- **A separate executable.** It shares the import of the website with the FMI schedule updater
  through `FmiScheduleUpdates`, and has no command line, settings profiles or remote accounts.
- **A projection instead of `Schedule`.** The import becomes an immutable `Timetable` with names in
  place of ids. Ids depend on the order of parsing, so they can't be stored, compared between
  versions or published. Lessons that the parser tells apart only by who attends become one lesson.
- **An index per version, replaced as a whole.** `TimetableIndex` has the lessons by group, teacher,
  day and parity. A question reads only the lessons of its day or week. Encoded answers are
  cached by version and question, in bounded memory.
- **Files instead of a database.** The data is one timetable, a few webhooks and their undelivered
  messages. Each file is replaced atomically. At the start the service serves the stored timetable,
  so a website that is down doesn't stop it.
- **Options are names.** A student states the options, not a registered identity. Within a choice
  the selected options add up, and a choice with none selected stays complete. A wrong option is an
  error, because ignoring it would show lessons that the student asked to leave out.
- **Webhooks report changes of lessons,** not of files. A lesson that moved is one modification.
  The message enters the outbox before the new version is stored, and its id follows from the
  change. A service that stops in between therefore repeats the message with the same id.
- **Only the holder of the admin key adds webhooks.** The service posts to the given address from
  inside the university's network, so strangers mustn't choose it. For the same reason it doesn't
  follow redirects.
- **The semester decides which PDFs count.** When the website has the PDFs of two semesters, those
  of the earlier one are used until it ends.

## Consequences

- There is one instance. A second one would send every webhook twice.
- The current timetable describes past weeks too. Serving them as they were needs stored versions.
- The academic calendar stays in `Config.StudyWeeks` and the holidays next to it, so every academic
  year needs a new build.

[56]: https://github.com/AntonC9018/ScheduleLib/issues/56
[57]: https://github.com/AntonC9018/ScheduleLib/issues/57
[73]: https://github.com/AntonC9018/ScheduleLib/issues/73
