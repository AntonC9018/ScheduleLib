# Schedule service

Serves the faculty's timetable over HTTP. It reads the bachelor timetables from
[fmi.usm.md/orar](https://fmi.usm.md/orar/) every hour: the weekly lessons, the lessons of the
part-time groups and the exams, with the dates of the semester. It keeps the result in memory,
answers questions about it as JSON and as calendars, tells subscribers what changed, and has a web
page for everyone else.

## Start it with Docker

The machine needs Docker with Compose, git and access to the internet. The part-time timetables are
Google Sheets, which come from `docs.google.com` and `*.googleusercontent.com`.

```sh
git clone https://github.com/AntonC9018/ScheduleLib.git
cd ScheduleLib/src/ScheduleService
echo "ScheduleService__AdminKey=$(openssl rand -hex 32)" > .env   # only for webhooks
docker compose up -d --build
curl http://localhost:8080/api/v1/status
```

The web page is at <http://localhost:8080/>.

`docker compose ps` shows `healthy` once a timetable is served. To use another port, add
`PORT=9000` to `.env`. To update, run `git pull` and the `up` command again. The timetable, the
webhooks and their undelivered messages are in the volume `state` and survive both.

Calendar applications and other websites need an address with HTTPS, so put a reverse proxy in front
of it. Then name the proxy in `.env`, or the service takes all visitors for one client and limits
them together:

```sh
ScheduleService__TrustedProxies__0=172.16.0.0/12   # the proxy's address as the service sees it
```

Without Docker: `dotnet run --project src/ScheduleService`.

## The web page

`/` shows the timetable of a group or a teacher, in Romanian: a list of all days that opens at
today, one day, the whole timetable, or the exams. What is on now is marked, exams for three hours.
Students leave out the optional subjects they don't take. The header is one row, so that the lessons
fill a phone's screen: a tap on the name of the group or the teacher opens the choice. The choice is
in the address, so it can be bookmarked and shared, and the browser remembers it. A chosen day is
only in the address, so the next visit opens the current one. The page follows the time while it is
open.

**Adaugă în calendar** gives the steps for subscribing on an iPhone, Android, a Mac, or in Google
Calendar or Outlook. They open `webcal:` addresses, which some applications try over plain HTTP
first, so the reverse proxy has to redirect HTTP to HTTPS.

It is plain HTML, CSS and JavaScript in [wwwroot](wwwroot) that uses only the public API.

## Ask it

All answers are public. `/openapi/v1.json` describes them in full.

| `GET /api/v1/…` | Answer |
| --- | --- |
| `status` | Which version is served, when the website was last checked and what it couldn't read |
| `groups`, `groups/{name}` | Groups with what their students can choose |
| `teachers` | Names of the teachers |
| `lessons` | All lessons, also by `day=tuesday` and `parity=odd` or `even` |
| `exams` | The exams |
| `lessons/now` | What is on at this moment |
| `lessons/today`, `lessons/tomorrow` | What is on that day |
| `lessons/on/tuesday`, `lessons/on/2026-09-15` | The next Tuesday, today included, or a date |
| `lessons/dates` | Every date of the semester that has lessons or exams, with their `lessonIds` |
| `calendar.ics` | The whole semester with the exams, for a calendar application to subscribe to |

Each from `lessons` on takes these filters, and `calendar.ics` needs a group or a teacher:

- `group=IA2401`
- `option=…`, repeated, leaves out the lessons of the other options. `groups/IA2401` lists the
  options: optional subjects, subgroups and language levels. A choice without a selected option
  stays complete. An unknown option is an error, except while a group has only exams: the options
  of the past semester aren't known then, and are ignored.
- `teacher=L. Prepeliță`, or only the last name when nobody else has it.

Letters with and without diacritics are the same. For example, a third-year student subscribes to:

```text
…/calendar.ics?group=IA2401&option=Securitatea rețelelor&option=Dezvoltarea aplicatiilor mobile
```

A lesson of a day group repeats every week of the semester and has a `date` of `null`. Lessons of
part-time groups and exams have a date each. An exam has no `end`, because only its start is
published, and lasts three hours in calendars.

A lesson keeps its `id` when it moves to another time, room or teacher, so a calendar application
changes the event it already has. The calendar asks applications to look again as often as the
website is checked, but some decide that for themselves.

Days take the week's parity, holidays and the semester's dates into account, and say so in `status`
and `weekParity`. Times are those of Chișinău.

The website can lack the semester's dates of a year. Weekly lessons of its groups are then only in
`lessons`. Asking for such a group's days or calendar gives `503`. For a teacher they leave out the
lessons of these groups, and the days name the groups in `groupsWithoutTeachingDates`.

One client can send 6000 requests a minute and 1000 at once. After that it gets `429` with
`Retry-After`. Answers carry an `ETag`, and an unchanged answer is `304`.

## Webhooks

The holder of the admin key subscribes an address, optionally only to some groups or teachers:

```sh
curl -X POST http://localhost:8080/api/v1/webhooks \
  -H "Authorization: Bearer $KEY" -H "Content-Type: application/json" \
  -d '{"url": "https://example.com/hook", "groups": ["IA2401"]}'
```

The answer has the `secret` of the webhook, which isn't shown again. `GET` lists the webhooks, and
`DELETE /api/v1/webhooks/{id}` removes one with what it hasn't received yet.

When the timetable changes, the address receives a `POST` with a JSON body. Its `type` is:

- `schedule.changed`: `changes` lists the lessons that were added, removed or modified, each with
  how it was `before` and is `after`. `teachingPeriodChanges` lists the groups whose semester begins
  or ends on another day, which moves or removes dates of their weekly lessons.
- `schedule.replaced`: a new semester began, so ask for the timetable again.

Check that it came from the service: `X-Schedule-Signature` is `sha256=` and the hexadecimal
HMAC-SHA256, keyed with the secret, of the `X-Schedule-Timestamp` header, a dot and the body.

The new timetable is served before the message goes out, so the receiver can ask for it at once.

Answer with any `2xx` within 10 seconds. Otherwise the delivery is repeated after 1 minute,
5 minutes, 30 minutes, 2 hours and 12 hours, and then given up. `X-Schedule-Delivery` stays the same
when a delivery is repeated.

## Settings

Environment variables `ScheduleService__NAME`, for example in `.env`:

| Name | Default | Meaning |
| --- | --- | --- |
| `AdminKey` | none | Key for webhooks, 16 characters or more. Without one nobody manages them |
| `RefreshInterval` | `01:00:00` | How often the website is checked |
| `RetryInterval` | `00:05:00` | How soon a failed check is repeated |
| `RequestsPerMinute` | `6000` | Average for one client. Raise it if many people share one address |
| `RequestBurst` | `1000` | Requests of one client at once |
| `TrustedProxies__0`, … | none | Addresses or networks whose `X-Forwarded-For` is believed |
| `DataDirectory` | `state` | Where the service keeps its files. `/state` in the container |

## What it doesn't know

- Master's timetables and the repeated exams.
- The optional subjects of part-time groups, so it shows all of them. Their courses are named as in
  the published sheets, abbreviations included.
- Earlier versions: the current timetable stands for the whole semester, past weeks included.
- The next academic year's holidays, week parity and optional packages. They aren't on the page with
  the timetables, so they are in [Config](../ScheduleDefaults/Config.cs).

When the website changes its format, a file or a cell that can't be read is listed in `problems` of
`status` and in the log. The rest stays available.

The reasons behind the design are in
[its decision record](../../docs/decisions/schedule-service.md).
