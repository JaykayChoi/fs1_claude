---
paths:
  - "**/*.cs"
  - "**/*.uss"
  - "**/*.go"
---

# Comment Policy

## Principle

Code explanations belong **in the code itself as comments**, not in separate `.md` files.
Treat inline comments as the primary documentation surface; `.md` files are reserved for
cross-cutting rules, architecture overviews, and things that genuinely span multiple files.

## Rules

1. **Write thorough inline comments.**
   - Explain *why* a piece of code exists, what invariants it assumes, what edge cases it
     handles, and any non-obvious side effects.
   - For public APIs / exported symbols, document parameters, return values, failure modes,
     and units (e.g. seconds vs ms, world vs local space).
   - For tricky logic (math, state machines, ordering constraints, threading, lock order,
     async flow), leave a comment that lets the next reader reconstruct the reasoning
     without re-deriving it.

2. **Do not duplicate in `.md` what the comments already say.**
   - If a fact is recoverable from reading the code + its comments, it should **not** also
     live in a `.md` file. Duplicates rot.
   - `.md` files should describe system-level concerns (conventions, lifecycles,
     dependencies between modules) — not per-function or per-selector behavior.

3. **USS files require especially detailed comments.**
   - USS lacks types, signatures, and call sites, so without comments the intent of a
     selector or property is often unrecoverable.
   - For every selector: comment what element it targets, when it applies (state, variant,
     parent context), and how it relates to neighboring rules.
   - For non-trivial properties: comment the intent (why this value), the visual effect,
     and any dependency on other rules (overrides, inheritance, specificity tricks).
   - Magic numbers (pixel sizes, durations, z-orders) must be annotated with their reason.

## Applies to

`.cs`, `.uss`, `.go` files in this repository.
