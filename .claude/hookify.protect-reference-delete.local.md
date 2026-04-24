---
name: block-reference-deletes
enabled: true
event: bash
tool_matcher: "Bash|PowerShell"
conditions:
  - field: command
    operator: regex_match
    pattern: (rm|Remove-Item|del|rmdir|rd)\b.*reference[/\\]
action: block
---

BLOCKED: reference/ is a read-only archive folder. All contents are protected.

Deleting files inside reference/ is not allowed.
