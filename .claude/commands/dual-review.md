Run a dual code review by dispatching two independent reviewers in parallel, then synthesize their findings with confidence levels.

## Step 1: Dispatch Both Reviewers in Parallel

Send **both** Agent calls in a single message so they run concurrently:

**Agent A — Codex Rescue:**
```
Agent({
  subagent_type: "codex:codex-rescue",
  run_in_background: true,
  name: "codex-reviewer",
  prompt: "Review the code changes on the current branch. DO NOT modify any code — this is a read-only review."
})
```

**Agent B — OMC Code Reviewer:**
```
Agent({
  subagent_type: "oh-my-claudecode:code-reviewer",
  run_in_background: true,
  name: "omc-reviewer",
  prompt: "Review the code changes on the current branch. DO NOT modify any code — this is a read-only review."
})
```

Both agents receive the same general review prompt so their findings can be compared for confidence scoring.

## Step 2: Wait for Both to Complete

Both agents run in background. You will be notified when each completes. Do NOT cancel either agent. Wait until **both** have returned results before proceeding to synthesis.

## Step 3: Synthesize Results

Compare the two sets of findings and produce a unified report in two parts:

### Part 1 — Review Findings

Write out the consolidated review content: list each finding from both reviewers, note whether the two reviewers agree or disagree on it, and assign a confidence level based on that agreement and the strength of the evidence.

### Part 2 — My Assessment (write this part in Korean)

After laying out the findings, add **your own opinion** on the review. This is the key deliverable: do not just relay the reviewers' output — react to it. For each finding (or group of findings), state whether it is worth accepting or better to pass on, and why. For example:

- Which findings you agree with and think should be acted on.
- Which findings you would skip — e.g. false positives, stylistic nitpicks, suggestions that conflict with this project's conventions, or changes whose cost outweighs the benefit.
- Anything the reviewers missed or got wrong.

**Write this Part 2 assessment in Korean (한글)**, even though the rest of the report and the findings may be in English. Make it concrete and decision-oriented so the user can quickly see what is worth doing.

## Rules

- **Read-only**: Neither reviewer may modify code. If either agent reports making changes, flag this in the synthesis.
- **No cancellation**: Never cancel one agent to wait for the other. Both must complete independently.
- **Do NOT apply review findings**: This command produces a synthesis report ONLY. After presenting the findings, STOP — do not edit code, fix issues, or implement any reviewer suggestion. Wait for the user to explicitly request changes (e.g. "fix #2", "apply that", "고쳐줘"). Only then make edits, and only the ones the user asked for. Presenting findings is the deliverable; acting on them is a separate, user-initiated step.
