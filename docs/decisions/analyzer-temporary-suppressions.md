# Temporary suppressions pending design audits

- **Status:** accepted as temporary; each is tied to an open issue.
- **Scope:** CR1001 suppressions.

## Decision

- Desktop `SelectionHelper` keeps its CR1001 suppression until the builder redesign
  (see [overload builders](analyzer-overload-builders-cr1001.md)).
- Baseline test failures, including the registry privacy regression, are tracked in
  [#248][248] and [#228](https://github.com/AntonC9018/ScheduleLib/issues/228). Warning cleanup
  must not claim to fix or weaken them.

[248]: https://github.com/AntonC9018/ScheduleLib/issues/248
