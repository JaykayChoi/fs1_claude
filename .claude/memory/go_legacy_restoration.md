---
name: Go Legacy Code Restoration Guidelines
description: Preferred approach for restoring commented-out legacy code from old_go — minimize diff, preserve call sites, comment internally
type: feedback
---

# Legacy Code Restoration Guidelines

When restoring commented-out legacy code in `go/` (block comments `/* */`, line comments `//`, or `// FS1:` markers), prefer the following approaches. These are guidelines, not strict rules — use judgment for each case.

## Core Principle

**Where possible, restore call sites as-is and handle missing dependencies at the implementation (callee) side.**

This means: uncomment the function signature and structure, but comment out only the specific lines inside the function body that reference unimplemented dependencies. Avoid creating band-aid patterns like no-op structs or nil-check wrappers at the call site when a cleaner alternative exists.

**Why:** When dependencies are eventually implemented, only the callee internals need uncommenting — the call sites, wiring, and architecture are already correct. This also preserves the original code's shape for easier review against reference/old_japchae_go.

## Diff Minimization

- When uncommenting from a `/* */` block, **remove only the `/*` and `*/` markers** rather than deleting the block and rewriting the code above it
- Keep code in its original position within the file — don't move functions to a different location
- For partially-implementable functions, comment out individual lines with `//` inside the function body rather than rewriting the function
- When the original `/* */` block contains multiple functions and only some can be restored, convert the block to individual `//` line comments for the functions that remain unimplementable, and uncomment only the ones that can compile

## Handling Missing Dependencies

When a function references types/fields/functions that don't exist yet:

1. **Struct fields**: Include only fields that exist. Comment out missing fields with `// FS1:` explanation
2. **Function body**: Comment out lines that reference missing symbols. Add a single `// FS1:` comment at the top explaining what's missing
3. **Return value**: Use `return nil` or zero-value returns to satisfy the interface
4. **Factory functions**: Initialize only the fields that exist in the struct

Example pattern:
```go
func (this *FMyListener) OnAction(action IAction) error {
    // FS1: CMS에 SomeFieldRow 미구현. 구현 시 아래 로직 복원.
    // if action.Row().SomeFieldRow != nil {
    //     this.flag |= FlagSomething
    // }
    return nil
}
```

## Test Code Also Follows the Same Principle

Test code에서 레거시 함수를 호출할 때도 동일한 원칙 적용: **테스트의 호출부를 변경하지 말고, 호출 대상 함수를 복원하여 내부에서 주석 처리.**

Bad (호출부를 변경):
```go
// lobbyd_test.go
k.ItemStatus()  // ReqStatus() 대신 ItemStatus()로 바꿈
```

Good (호출부 유지, 피호출부에서 처리):
```go
// lobbyd_test.go — 호출부 그대로
k.ReqStatus()

// kaiju.go — 피호출부에서 구현 가능한 부분만 활성화
func (this *FKaiju) ReqStatus() {
    this.ItemStatus()
    if this.GetLastErr() != nil {
        return
    }
    // FS1: 아래 Status 함수들 미구현. 구현 시 주석 해제.
    // this.HeroStatus()
    // ...
}
```

## Standard Library Preference

Use Go standard library functions when available (e.g., `slices.ContainsFunc`) rather than writing custom helper functions. This matches old_go patterns and reduces unnecessary code.

## Prefer To Avoid

- Creating no-op wrapper types (e.g., `fNoOpXxx struct{}`) to handle nil callbacks — prefer wiring the real implementation with internal logic commented out
- Adding nil-check guards at call sites for callbacks that should always be registered — prefer ensuring `Init()` is called with a real (even if partially no-op) implementation
- Deleting code from `/* */` blocks and rewriting it elsewhere — prefer uncommenting in place
- Rewriting function signatures to differ from old_go without good reason
