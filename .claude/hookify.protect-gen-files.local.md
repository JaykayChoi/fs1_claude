---
name: block-gen-file-writes
enabled: true
event: file
tool_matcher: "Edit|Write|MultiEdit"
conditions:
  - field: file_path
    operator: regex_match
    pattern: "_gen.go$|cms.data.+.csv$"
action: block
---

BLOCKED: Auto-generated file cannot be modified directly.

- *_gen.go  -> Modify codegen schema/templates and regenerate
- cms/data/*.csv -> Modify Excel and regenerate via cmstool

Explain the issue and wait for user decision.
