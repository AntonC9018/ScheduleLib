# Coding standards

Follow the [CodingRules coding standards][codingrules] too. This page holds only what ScheduleLib
adds to them. `.editorconfig` and `All.sln.DotSettings` enforce the formatting.

- **Exceptions:** throw an application-specific exception type for every application failure,
  including infrastructure failures and broken internal invariants. Define it in the layer that
  throws it.
- **Tuples:** name every element of a local tuple, and use the names instead of `Item1` or `Item2`.
- **Chained Try-patterns:** move `TryX(...) || TryY(..., out sameVar)` into a named helper instead of
  repeating it at call sites.
- **LINQ:** use method syntax, not query expressions.
- **Coordinates:** name the operations for alignment, tolerance, intersection and containment, and
  make strict or inclusive bounds explicit. Don't invert a floating-point comparison unless you prove
  that the result is the same, including for `NaN`.
- **Reviews:** link each source example to its exact line, with a short excerpt.

[codingrules]: https://github.com/AntonC9018/CodingRules/blob/main/docs/coding-standards.md
