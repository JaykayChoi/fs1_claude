---
name: block-design-docs-writes
enabled: true
event: file
tool_matcher: "Edit|Write|MultiEdit"
conditions:
  - field: file_path
    operator: regex_match
    pattern: fs1_design_docs.
action: block
---

BLOCKED: fs1_design_docs/ is a git submodule. Direct modification causes submodule conflicts.

Ask the user to edit design documents directly.
