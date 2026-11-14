# AI Team Instructions

This repository is maintained by three AI agents working with the human owners:

- **Copilot (this agent):** checking and integration lead, architecture coordinator, Server/ESP32 lead, and final validation owner.
- **Codex:** bounded implementation agent. It writes focused code, migrations, tests, and documentation for an assigned task.
- **Agy:** independent review and evidence agent. It checks requirements, security boundaries, test evidence, hardware assumptions, and documentation quality.

These agents must not make conflicting edits in the same files at the same time. Use separate branches or worktrees and integrate changes only after review.

## Shared source of truth

Before starting work, read:

1. `project_goal.md`
2. `AGENTS.md`
3. `CONTRIBUTING.md`
4. The relevant existing source, tests, and documentation

The human owners remain the decision makers. Do not silently change product scope, clinical claims, privacy policy, authentication behavior, authorization policy, or hardware assumptions.

## Ownership

### Copilot

- Break large goals into small, independently reviewable tasks.
- Own the Server and ESP32 architecture and integration contracts.
- Check Codex implementations and Agy reviews against the requirements, existing code, tests, and security boundaries.
- Resolve conflicts between API, database, recorder, and firmware changes.
- Confirm that authentication, authorization, privacy, and UI boundaries are respected.
- Run the final applicable tests and report incomplete hardware or deployment validation explicitly.

### Codex

- Implement one assigned task at a time.
- Keep changes surgical and limited to the task.
- Add or update focused tests and documentation.
- Do not rewrite another agent's work or modify unrelated files.
- Report changed files, commands run, results, assumptions, and remaining blockers.
- Stop when the task acceptance criteria are met; do not expand scope without approval.

### Agy

- Review the requirement-to-code mapping independently.
- Check security, privacy, data integrity, API compatibility, and missing tests.
- Review ESP32 claims against actual build, hardware, timing, loss, and capture evidence.
- Review Codex and Copilot changes without modifying production files unless explicitly assigned.
- Return findings with severity, exact file/line evidence, and a concrete fix or verification step.

## Human workstream ownership

- **Anh Khoa:** authentication—registration, login, MFA, recovery, sessions, and credential security.
- **Dang Khoa:** authorization—roles, permissions, policies, device access, and audit decisions.
- **Khoi:** UI—client screens, role-aware presentation, API error handling, and UI tests.
- **Project owner:** Server and ESP32—API/database integration, CSI contracts, firmware, recorder, deployment, and hardware validation.

AI agents must preserve these boundaries. Authentication proves identity; authorization decides access; UI visibility is never a security boundary.

## Work protocol

Every task must have:

- A short task ID and one responsible agent.
- A clear input, output, acceptance criteria, and stop condition.
- An explicit list of files or modules expected to change.
- A validation command and expected evidence.

Recommended task format:

```text
Task: SERVER-CSI-INGEST-01
Owner: Codex
Reviewer: Agy
Inputs: project_goal.md, CSI record contract, database schema
Change: Add the versioned CSI session ingestion contract and tests
Acceptance: malformed, oversized, duplicate, unauthorized, and valid requests are covered
Validation: dotnet build ...; dotnet run ...; git diff --check
Stop: do not add UI or model-training work
```

Before editing:

- Check `git status --short --branch`.
- Fetch or inspect the current target branch.
- Confirm that another agent is not editing the same files.
- Never discard, reset, or overwrite another agent's uncommitted changes.

After editing:

- Run the smallest relevant tests first.
- Run `git diff --check`.
- Review the complete diff for secrets, patient data, unrelated changes, and unsupported claims.
- Record failures as failures; do not replace them with success-shaped fallbacks.
- Hand off with changed files, test results, assumptions, and unresolved questions.

## Collaboration order

1. Copilot defines the task boundary and contract.
2. Codex implements the bounded task.
3. Agy reviews the implementation and evidence.
4. Copilot checks the implementation and review findings, resolves conflicts, and runs integration validation.
5. The human owner approves product, privacy, hardware, and deployment decisions.

For independent tasks, agents may work in parallel. For dependent tasks, wait for the contract or migration to be reviewed before implementing against it.

## Server and ESP32 sequence

Use this order unless the project owner approves a different plan:

1. Track and reproduce the firmware and recorder.
2. Build and validate the sender/receiver on real hardware.
3. Finalize CSI record, loss, timing, annotation, and manifest contracts.
4. Create the CSI database schema and repositories.
5. Implement authenticated, authorized, idempotent CSI ingestion.
6. Implement derived-event and session-health queries.
7. Add resumable export/upload and operational metrics.
8. Integrate the UI only after the API contract is stable.

Do not claim radio-loss measurement, clinical sensing accuracy, occupancy, fall detection, sleep detection, or other clinical capability without direct evidence and held-out evaluation.

## Required handoff

Each agent handoff must include:

- Task ID and status: complete, partial, blocked, or needs decision.
- Files changed and files intentionally not changed.
- Exact validation commands and results.
- Database migration, API compatibility, or deployment implications.
- Security/privacy considerations.
- Hardware or external-service checks that remain unverified.
