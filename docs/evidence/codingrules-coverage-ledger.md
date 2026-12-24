# Analyzer checklist A1–A16

[#229][229] lists 16 things the maintainer's review of `12e601e` wanted the analyzers or the
formatter to catch. An item is done when a rule reports its cited examples and stays quiet on the
accepted ones. All 16 are done with `Anton.CodingRules` 0.2.0, checked on 2026-12-24.

The rules and the accepted cases are described in the [CodingRules specification][spec].
Refactoring ScheduleLib itself was a separate checklist, [#230][230], which is finished.

## Items

| Item | Asks for | Rules |
| --- | --- | --- |
| A1 | Initializer members on separate lines, a sole argument next to its call | CR0801, CR0802 |
| A2 | `get; init;` on one line | RCS0042 |
| A3 | `&&` and `\|\|` at the start of a wrapped line | CR0800 |
| A4 | Record structs instead of tuples as data | CR0900 |
| A5 | Requests instead of long parameter lists | CR1000 |
| A6 | Names for values computed inside an argument | CR0300, CR1600 |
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

## Interpretations

- **A2:** "wrong" on an expanded property means that accessors stay on one line.
- **A3, A11:** up to three simple checks may stay in one condition. The cancellation filters cited
  in the review are accepted; their layout still counts.
- **A5:** CR1000 counts more than three parameters, and only in contracts that others implement or
  call. The cited static `Finish` and `Edit` are therefore accepted, although #230 grouped them.
- **A6–A8:** one argument per call may hold one simple call, chain, construction or interpolation.
- **A13:** also covers other branches that provably keep the current value.
- **A14:** only the same format and provider within one method. Whether the values mean the same
  is up to the reviewer.
- **A15:** only the cited set of status codes. Other sets are up to the reviewer.
- **A16:** the rule only reports a class. Replacing the inheritance of the command classes is
  [#247][247].

No rule decides whether an ordinary method needs a request type, whether a purely local tuple counts
as data, or which short messages need structured data. The specification lists these as open
questions, so they are up to the reviewer.

## Evidence

- The CodingRules 0.2.0 fixtures of A1–A16 were built against the published package with this
  repository's `.editorconfig`. All 47 findings marked in them are reported, and so are the cited
  examples in the unmarked ones. The rules of an item report nothing in its accepted cases.
- A Release build of `All.sln` and `MainCli.Tests` reports no cited place. CR1400 still reports
  the command classes of #247; the rest are findings in tests ([#275][275]) and the chain in
  `PdfTableReader` ([#278][278]).

One gap is left in CodingRules: CR0300–CR0302 stay quiet when they can't rewrite the expression
safely, as in `root: configured ?? Path.Combine(Environment.GetFolderPath(folder), "ScheduleLib")`.
A build without findings doesn't prove that no such expression is left.

[229]: https://github.com/AntonC9018/ScheduleLib/issues/229
[230]: https://github.com/AntonC9018/ScheduleLib/issues/230
[247]: https://github.com/AntonC9018/ScheduleLib/issues/247
[275]: https://github.com/AntonC9018/ScheduleLib/issues/275
[278]: https://github.com/AntonC9018/ScheduleLib/issues/278
[spec]: https://github.com/AntonC9018/CodingRules/blob/main/docs/spec.md
