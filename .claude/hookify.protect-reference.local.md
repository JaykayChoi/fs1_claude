---
name: block-reference-writes
enabled: true
event: file
tool_matcher: "Edit|MultiEdit"
conditions:
  - field: file_path
    operator: regex_match
    pattern: reference[/\\]
action: block
---

BLOCKED: reference/ is a read-only archive folder. All contents are protected.

Files inside reference/ must not be modified. Creating new files in reference/ is allowed.

To make changes, work in the current project files instead.
