# The schedule service keeps one timetable in memory

- **Status:** accepted 2027-01-02.
- **Scope:** `src/ScheduleService`. It carries out [#57][57], [#72][72], [#73][73] and the
  subscriptions of [#56][56].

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
  error, because ignoring it would show lessons that the student asked to leave out. A group
  that has only exams accepts any option, so that calendar subscriptions survive the exam session.
- **Webhooks report changes of lessons,** not of files. A lesson that moved is one modification.
  The message enters the outbox before the new version is stored, and its id follows from the
  change. A service that stops in between therefore repeats the message with the same id. It is sent
  only once the new version is served, so a subscriber can ask for the timetable when it arrives.
  Other dates of a group's semester are announced too, because they move its weekly lessons.
- **Only the holder of the admin key adds webhooks.** The service posts to the given address from
  inside the university's network, so strangers mustn't choose it. For the same reason it doesn't
  follow redirects.
- **The website says when its timetables apply.** The page prints the dates of every file. They
  decide which files are read and when lessons and exams take place. When the page has two
  semesters, the earlier one is used until it ends. Of a year whose file is of the other semester,
  only the groups are taken, so they keep their exams.
- **Lessons keep their ids.** A new version takes the ids of the lessons that it has in common with
  the one before. Unchanged lessons are matched first. The others are matched by course, type and
  who attends, those with the fewest differences first. Only a new lesson gets a new id, made from
  what it says. An id can't always be made that way, because then every edit would change it.
- **Lessons with dates stand next to `Schedule`.** Part-time lessons and exams don't repeat weekly,
  so they aren't `RegularLesson`s. They have their own reader, which skips what it can't read and
  reports it. The parsers of the weekly timetables stop at the first error, which is right for a
  tool that someone watches. These files are written by hand and differ from week to week.
- **A missing part-time or exam file doesn't block the rest.** The last good copy stands in for it.
  The weekly PDFs are required, because without them most lessons would disappear.
- **The web page is static files over the public API.** It needs no build step and no account, and
  nothing that the API doesn't offer to everyone.

## Consequences

- There is one instance. A second one would send every webhook twice.
- The current timetable describes past weeks too. Serving them as they were needs stored versions.
- Week parity stays in `Config.StudyWeeks`, with the holidays and the optional packages next to it,
  so every academic year needs a new build.
- Losing the state directory gives every lesson that was edited since its first version a new id.

[56]: https://github.com/AntonC9018/ScheduleLib/issues/56
[57]: https://github.com/AntonC9018/ScheduleLib/issues/57
[72]: https://github.com/AntonC9018/ScheduleLib/issues/72
[73]: https://github.com/AntonC9018/ScheduleLib/issues/73
