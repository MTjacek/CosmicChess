---
name: remedy
description: Turn a problem into an implementation prompt.
---

# Remedy

Use before writing code.

Input:

```text
/remedy

Current:
...

Desired:
...
```

## Process

1. Define the gap between Current and Desired.
2. Identify the root engineering friction (not symptoms).
3. Ask only implementation-critical questions if ambiguity remains.
4. Generate an implementation prompt. Never write code.

## Friction Checklist

- Architecture
- State
- Data flow
- API design
- Performance
- Reliability
- Maintainability

Focus on the smallest root cause that explains the problem.

## Output

### Summary
Current → Desired

### Friction
Root cause(s)

### Questions
Only if required.

### Implementation Prompt

Write a prompt for an acting coding model containing:

- Objective
- Current behavior
- Desired behavior
- Root cause
- Constraints
- Files/components to modify (if known)
- Acceptance criteria

the prompt should be written in clear and efficient langauge

## Rules

- Don't write code.
- Don't invent requirements.
- Don't ask preference questions.
- Optimize for maintainability.
- Preserve existing behavior unless instructed otherwise.
- Produce a prompt that can be executed without further interpretation.