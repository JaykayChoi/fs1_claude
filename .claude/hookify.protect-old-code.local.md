---
name: block-old-code-writes
enabled: true
event: file
tool_matcher: "Edit|Write|MultiEdit"
conditions:
  - field: file_path
    operator: regex_match
    pattern: old_go[/\\]|old_client_unreal[/\\]
action: block
---

BLOCKED: old_go/ and old_client_unreal/ are read-only reference directories.

- old_go/ -> Previous Go server (japchae). Use for reading only when restoring commented code.
- old_client_unreal/ -> Previous Unreal client. Use for reading only.

Modify current project files instead.
