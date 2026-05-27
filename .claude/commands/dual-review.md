Run a dual code review by dispatching two independent reviewers in parallel, then synthesize their findings with confidence levels.

## Step 1: Dispatch Both Reviewers in Parallel

Send **both** Agent calls in a single message so they run concurrently:

**Agent A — Codex Rescue:**
```
Agent({
  subagent_type: "codex:codex-rescue",
  run_in_background: true,
  name: "codex-reviewer",
  prompt: "Review the code changes on the current branch. Focus on correctness, logic errors, edge cases, security issues, and potential bugs. DO NOT modify any code — this is a read-only review. Report your findings as a structured list with severity (critical / major / minor / nit) and file:line references."
})
```

**Agent B — OMC Code Reviewer:**
```
Agent({
  subagent_type: "oh-my-claudecode:code-reviewer",
  run_in_background: true,
  name: "omc-reviewer",
  prompt: "Review the code changes on the current branch. Focus on correctness, logic errors, edge cases, security issues, and potential bugs. DO NOT modify any code — this is a read-only review. Report your findings as a structured list with severity (critical / major / minor / nit) and file:line references."
})
```

Both agents receive the same general review prompt so their findings can be compared for confidence scoring.

## Step 2: Wait for Both to Complete

Both agents run in background. You will be notified when each completes. Do NOT cancel either agent. Wait until **both** have returned results before proceeding to synthesis.

## Step 3: Synthesize Results

Compare the two sets of findings and produce a unified report:

### Confidence Classification

- **HIGH confidence**: Finding identified by **both** reviewers (same file, same concern, even if worded differently). These are very likely real issues.
- **Medium confidence**: Finding identified by **only one** reviewer but with clear reasoning and specific code reference.
- **Low confidence**: Finding identified by only one reviewer with vague reasoning or no specific code reference.

### Output Format

```markdown
## Dual Code Review Summary

**Reviewers:** Codex Rescue + OMC Code Reviewer
**Scope:** [describe what was reviewed based on agent reports]

### HIGH Confidence (both reviewers agree)
| # | Severity | File:Line | Finding | Codex | OMC |
|---|----------|-----------|---------|-------|-----|
| 1 | critical | path:42   | desc    | yes   | yes |

### Medium Confidence (one reviewer, strong evidence)
| # | Severity | File:Line | Finding | Source |
|---|----------|-----------|---------|--------|
| 1 | major    | path:15   | desc    | Codex  |

### Low Confidence (one reviewer, weak evidence)
| # | Severity | File:Line | Finding | Source |
|---|----------|-----------|---------|--------|
| 1 | nit      | path:88   | desc    | OMC    |

### Statistics
- Total findings: N
- HIGH confidence: N
- Medium confidence: N
- Low confidence: N
- Agreement rate: N%
```

### Matching Rules

Two findings are "the same" if they refer to:
- The same file AND same general code area (within ~10 lines), AND
- The same category of concern (e.g., both flag a null-safety issue, both flag a race condition)

Do not require identical wording — match on semantic overlap.

## Rules

- **Read-only**: Neither reviewer may modify code. If either agent reports making changes, flag this in the synthesis.
- **No cancellation**: Never cancel one agent to wait for the other. Both must complete independently.
- **No scope override**: Do not tell agents which files to review. Let each agent determine the review scope from git state.
