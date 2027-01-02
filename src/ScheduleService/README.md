# Schedule service

Serves the faculty's timetable over HTTP. It reads the bachelor timetables (the three PDFs) from
[fmi.usm.md/orar](https://fmi.usm.md/orar/) every hour, keeps the result in memory, answers
questions about it as JSON and as calendars, and tells subscribers what changed.

## Start it with Docker

The machine needs Docker with Compose, git and access to the internet.

```sh
git clone https://github.com/AntonC9018/ScheduleLib.git
cd ScheduleLib/src/ScheduleService
echo "ScheduleService__AdminKey=$(openssl rand -hex 32)" > .env   # only for webhooks
docker compose up -d --build
curl http://localhost:8080/api/v1/status
```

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

## Ask it

All answers are public. `/openapi/v1.json` describes them in full.

| `GET /api/v1/…` | Answer |
| --- | --- |
| `status` | Which version is served and when the website was last checked |
| `groups`, `groups/{name}` | Groups with what their students can choose |
| `teachers` | Names of the teachers |
| `lessons` | The weekly timetable, also by `day=tuesday` and `parity=odd` or `even` |
| `lessons/now` | What is on at this moment |
| `lessons/today`, `lessons/tomorrow` | What is on that day |
| `lessons/on/tuesday`, `lessons/on/2026-09-15` | The next Tuesday, today included, or a date |
| `calendar.ics` | The whole semester, for a calendar application to subscribe to |

Each of the last five takes these filters, and `calendar.ics` needs a group or a teacher:

- `group=IA2401`
- `option=…`, repeated, leaves out the lessons of the other options. `groups/IA2401` lists the
  options: optional subjects, subgroups and language levels. A choice without a selected option
  stays complete.
- `teacher=L. Prepeliță`, or only the last name when nobody else has it.

Letters with and without diacritics are the same. For example, a third-year student subscribes to:

```text
…/calendar.ics?group=IA2401&option=Securitatea rețelelor&option=Dezvoltarea aplicatiilor mobile
```

Days take the week's parity, holidays and the semester's dates into account, and say so in `status`
and `weekParity`. Times are those of Chișinău.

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
`DELETE /api/v1/webhooks/{id}` removes one.

When the timetable changes, the address receives a `POST` with a JSON body. Its `type` is:

- `schedule.changed`: `changes` lists the lessons that were added, removed or modified, each with
  how it was `before` and is `after`.
- `schedule.replaced`: a new semester began, so ask for the timetable again.

Check that it came from the service: `X-Schedule-Signature` is `sha256=` and the hexadecimal
HMAC-SHA256, keyed with the secret, of the `X-Schedule-Timestamp` header, a dot and the body.

Answer with any `2xx` within 10 seconds. Otherwise the delivery is repeated after 1 minute,
5 minutes, 30 minutes, 2 hours and 12 hours, and then given up. `X-Schedule-Delivery` stays the same
when a delivery is repeated.

## Settings

Environment variables `ScheduleService__NAME`, for example in `.env`:

| Name | Default | Meaning |
| --- | --- | --- |
| `AdminKey` | none | Key for webhooks, 16 characters or more. Without it nobody manages them |
| `RefreshInterval` | `01:00:00` | How often the website is checked |
| `RetryInterval` | `00:05:00` | How soon a failed check is repeated |
| `RequestsPerMinute` | `6000` | Average for one client. Raise it if many people share one address |
| `RequestBurst` | `1000` | Requests of one client at once |
| `TrustedProxies__0`, … | none | Addresses or networks whose `X-Forwarded-For` is believed |
| `DataDirectory` | `state` | Where the service keeps its files. `/state` in the container |

## What it doesn't know

- Master's, part-time and exam timetables.
- Earlier versions: the current timetable stands for the whole semester, past weeks included.
- The next academic year: semester dates, holidays, week parity and the optional packages are in
  [Config](../ScheduleDefaults/Config.cs). Without dates for a group, questions about days are
  answered with `503`.

The reasons behind the design are in
[its decision record](../../docs/decisions/schedule-service.md).
