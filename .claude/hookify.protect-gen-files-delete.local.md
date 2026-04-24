---
name: block-gen-file-deletes
enabled: true
event: bash
tool_matcher: "Bash|PowerShell"
conditions:
  - field: command
    operator: regex_match
    pattern: (rm|Remove-Item|del|rmdir|rd)\b.*(_gen\.go|cms[/\\]data[/\\].*\.csv)
action: block
---

BLOCKED: Auto-generated file cannot be deleted directly.

- *_gen.go  -> Modify codegen schema/templates and regenerate
- cms/data/*.csv -> Modify Excel and regenerate via cmstool

Explain the issue and wait for user decision.
