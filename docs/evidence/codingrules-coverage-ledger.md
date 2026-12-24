# Analyzer checklist A1–A16

[#229][229] lists 16 things the maintainer's review of `12e601e` wanted the analyzers or the
formatter to catch. An item is finished when each cited example is either reported by a rule or
allowed by a recorded decision. All 16 are finished with `Anton.CodingRules` 0.2.0, checked on
2026-12-24.

The current rules are described in the [CodingRules specification][spec]. Refactoring ScheduleLib
itself was a separate checklist, [#230][230], which is finished.

## Items

| Item | Asks for | Rules |
| --- | --- | --- |
| A1 | Initializer members on separate lines, a sole argument next to its call | CR0801, CR0802 |
| A2 | `get; init;` on one line | RCS0042 |
| A3 | `&&` and `\|\|` at the start of a wrapped line | CR0800 |
| A4 | Record structs instead of tuples as data | CR0900 |
| A5 | Requests instead of long parameter lists | CR1000 |
| A6 | Names for values computed inside an argument | CR0300 |
| A7 | Names for nested calculations and ternaries | CR0300, CR0301 |
| A8 | Names for the steps of a service or type lookup | CR0203, CR0300 |
| A9 | Named arguments for values of the same type | CR0500 |
| A10 | Interpolation instead of `+` | CR1100 |
| A11 | Guards or named helpers instead of compound checks | CR0201, CR0202, CR0203 |
| A12 | Expression bodies only on a single line | RCS1016 |
| A13 | `if` instead of assigning a variable to itself | CR1200 |
| A14 | One helper for a repeated timestamp format | CR1300 |
| A15 | `HttpStatusCode` names instead of numbers | CR0203 |
| A16 | Sealed classes by default | CR1400 |

## Cited examples that no rule reports

- **A3, A11:** the cancellation and authentication filters and the success, verb and type check.
  Up to three simple checks may stay in one condition ([ADR 0005][adr5]).
- **A4:** the tuple in the `onOutcome` callback. CR0900 doesn't check delegate signatures.
- **A5:** the static methods `Finish` and `Edit`. CR1000 only checks contracts that others implement
  or call; #230 grouped these parameters anyway.
- **A6:** the messages passed to `Report`, the `string.Join` inside one of them, and the exception
  passed to `StreamingFailure`. One argument per call may be a simple interpolation or
  construction. Compound messages became data that `CalendarReports` renders ([ADR 0002][adr2]),
  which no rule enforces.
- **A7:** `Path.Combine` with one nested `GetFolderPath`. One simple call may stay in an argument.
- **A9:** the inline scope text. The rule asks for argument names, not for a local.
- **A12:** named steps for the reflection chain. The rules only ask for a block body and for each
  call on its own line.

## Interpretations

- **A2:** "wrong" on an expanded property means that accessors stay on one line.
- **A3:** wrapped `and` and `or` patterns are placed by the formatter, not checked by a rule.
- **A4:** local functions may return tuples.
- **A5:** the limit is three parameters, plus a trailing `CancellationToken`.
- **A6–A8:** direct object initializers, simple factories such as `TimeSpan.FromMinutes(90)` and the
  split `GetRequiredService<ISlugProvider>().SlugMap(...)` chain are accepted.
- **A13:** also covers other branches that provably keep the current value.
- **A14:** only the same format and provider within one method. Whether the values mean the same
  is up to the reviewer.
- **A15:** numbers of declared enum members in a `catch` filter. Other places are up to the
  reviewer.
- **A16:** an attribute whose generic variant only passes its type on may stay unsealed. The rule
  only reports a class; replacing the inheritance of the command classes is [#247][247].

These questions are open, so no rule decides them: which strings with interpolated data need a
structured message, whether an ordinary method needs a request type, and whether a purely local
tuple counts as data.

## Evidence

- The CodingRules 0.2.0 fixtures of A1–A16 were built against the published package with this
  repository's `.editorconfig`. Every finding marked in them is reported, and the rules of an item
  report nothing in its accepted cases.
- A Release build of `All.sln` and `MainCli.Tests` reports no cited place. `CalendarCommands`, cited
  in A16, is [suppressed until #247][suppressions]; CR1400 reports four of the other command
  classes.
- The other findings are the chain in `PdfTableReader` ([#278][278]) and findings in tests.
  [#275][275] decides about CR0300 and CR0302 there. Two CR0201 and three CR0404 in the CLI tests
  have no issue.

One gap is left in CodingRules: CR0300–CR0302 stay quiet when they can't rewrite an expression
safely. This call is only reported without `configured ??`:

```csharp
Open(root: configured ?? Path.Combine(Environment.GetFolderPath(folder), "ScheduleLib"));
```

[229]: https://github.com/AntonC9018/ScheduleLib/issues/229
[230]: https://github.com/AntonC9018/ScheduleLib/issues/230
[247]: https://github.com/AntonC9018/ScheduleLib/issues/247
[275]: https://github.com/AntonC9018/ScheduleLib/issues/275
[278]: https://github.com/AntonC9018/ScheduleLib/issues/278
[adr2]: https://github.com/AntonC9018/CodingRules/blob/main/docs/adr/0002-render-structured-messages-at-reporting-boundaries.md
[adr5]: https://github.com/AntonC9018/CodingRules/blob/main/docs/adr/0005-accept-short-conditions-and-name-generated-steps-with-placeholders.md
[spec]: https://github.com/AntonC9018/CodingRules/blob/main/docs/spec.md
[suppressions]: ../decisions/analyzer-temporary-suppressions.md
