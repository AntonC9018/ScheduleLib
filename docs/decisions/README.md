# Decisions

Durable ScheduleLib-specific decisions, one per file. Each states the decision, rationale and
boundaries.

General rules belong to CodingRules: see its [coding standards][standards], [decisions][adr] and
[list of rules][rules], and the [agent guidance](../../.codingrules/agent-coding-rules.md) copied
from it.

- [Analyzer diagnostics stay visible](analyzer-diagnostics-stay-visible.md)
- [Typed exception hierarchies (CR1600)](analyzer-exception-context-cr1600.md)
- [External-signature marker for the QuestPDF border delegate
  (CR1000)](analyzer-external-signature-delegate.md)
- [Overload pairs required by external interfaces (CR1001,
  CR1500)](analyzer-overload-builders-cr1001.md)
- [Temporary suppressions pending design audits](analyzer-temporary-suppressions.md)
- [Tuple API migration to record structs (CR0900)](analyzer-tuple-record-structs.md)
- [Choice blocs belong to groups, registry labels to lessons](choice-blocs.md)
- [Local CodingRules candidate adoption](codingrules-candidate-adoption.md)
- [The formatter retains CleanupCode alongside package fixes](formatter-retains-cleanupcode.md)
- [Scope plans for context-dependent dependencies](scope-plans.md)
- [Registry synchronization](registry-sync.md)
- [The schedule service keeps one timetable in memory](schedule-service.md)
- [Google token context, credential request and timestamp helper (CR1000,
  CR1300)](google-token-context.md)

[standards]: https://github.com/AntonC9018/CodingRules/blob/main/docs/coding-standards.md
[adr]: https://github.com/AntonC9018/CodingRules/tree/main/docs/adr
[rules]: https://github.com/AntonC9018/CodingRules/blob/main/Analyzers/AnalyzerReleases.Unshipped.md
