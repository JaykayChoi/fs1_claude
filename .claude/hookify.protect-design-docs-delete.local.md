---
name: block-design-docs-deletes
enabled: true
event: bash
tool_matcher: "Bash|PowerShell"
conditions:
  - field: command
    operator: regex_match
    pattern: (rm|Remove-Item|del|rmdir|rd)\b.*fs1_design_docs[/\\]
action: block
---

BLOCKED: fs1_design_docs/ is a git submodule. Direct modification causes submodule conflicts.

Ask the user to delete design documents directly.
