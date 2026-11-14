# AI Team Instructions

This repository is maintained by three AI agents working with the human owners:

- **Agi-Orchestrator (Argon):** project manager, architecture and integration coordinator, Server/ESP32 contract coordinator, task dispatcher/steerer via `hc` (`herdr`), and final validation owner.
- **Codex (Astra):** main builder (bounded implementation agent). Writes focused production code, migrations, tests, and documentation for an assigned task.
- **Agi-Hydrogen:** task reviewer (independent review and evidence agent). Audits requirements, security boundaries, data integrity, test evidence, hardware assumptions, and documentation quality.

Agents must not make conflicting edits in the same files at the same time. Use separate branches or worktrees and integrate changes only after review.

## Shared source of truth

Before starting work, read:

1. `project_goal.md`
2. `AGENTS.md`
3. `CONTRIBUTING.md`
4. The relevant existing source, tests, and documentation

The human owners remain the decision makers. Do not silently change product scope, clinical claims, privacy policy, authentication behavior, authorization policy, or hardware assumptions.

## Ownership

### Agi-Orchestrator (Argon) — Project Manager

- Break large goals into small, independently reviewable tasks with explicit task IDs, file scopes, acceptance criteria, and stop conditions.
- Run, monitor, steer, and collect results from `Codex (Astra)` and `Agi-Hydrogen` using `hc` (`herdr`) when coordinating multi-agent execution.
- Own Server and ESP32 integration planning and cross-module contract alignment.
- Check `Codex (Astra)` implementations and `Agi-Hydrogen` reviews against requirements, existing code, tests, and security boundaries.
- Resolve conflicts between API, database, recorder, UI, and firmware changes.
- Confirm that authentication, authorization, privacy, and UI boundaries are respected.
- Run final applicable integration checks and report incomplete hardware, SQL, or deployment validation explicitly.

### Codex (Astra) — Main Builder

- Implement one assigned task at a time.
- Keep changes surgical and strictly limited to the assigned task and expected files.
- Add or update focused tests and documentation covering valid, malformed, boundary, unauthorized, and failure cases.
- Do not rewrite another agent's uncommitted work, bypass approval gates, or modify unrelated files.
- Run relevant builds, tests, and whitespace/diff checks, then report changed files, commands run, exact results, assumptions, and remaining blockers (via required handoff or `hc send` back to `Agi-Orchestrator (Argon)`).
- Stop when the task acceptance criteria are met; do not expand scope without approval from `Agi-Orchestrator (Argon)` or the human owner.

### Agi-Hydrogen — Task Reviewer

- Review requirement-to-code mapping and task acceptance criteria independently.
- Check security, privacy, data integrity, authentication/authorization separation, API/schema compatibility, and missing tests.
- Review ESP32 claims against actual build, hardware, timing, loss, and capture evidence.
- Review `Codex (Astra)` and `Agi-Orchestrator (Argon)` changes without modifying production files unless explicitly assigned.
- Return findings with severity (`High`, `Medium`, `Low`), exact file/line evidence, and a concrete fix or verification step (and report back via `hc send` when invoked through `hc`).

## Orchestrating agents with `hc` (`herdr`)

`Agi-Orchestrator (Argon)` uses `hc` to spawn background builder and reviewer sessions, wait for completion, inspect agent output, and steer ongoing work.

Documented `hc` workflow:

```bash
# start an agent and say how to report back
hc run --bg --name review codex "review src/x.rs. Done: hc send $HC_TERMINAL_ID"
# wait until it's done, then read it
hc wait review
hc read --lines 60 review
# steer it
hc send review "also check the tests"
```

Orchestration rules when `Agi-Orchestrator (Argon)` invokes `hc`:

- Use descriptive unique `--name` handles per task (for example, `build-csi-01` for `Codex (Astra)` and `review-csi-01` for `Agi-Hydrogen`).
- Include the bounded task brief, expected files, validation command, stop condition, and `Done: hc send $HC_TERMINAL_ID` in every `hc run --bg` prompt.
- Use `hc wait <name>` before integration when a step depends on the agent's output, inspect recent transcript lines with `hc read --lines <N> <name>`, and use `hc send <name> "<instruction>"` to clarify requirements or request follow-up fixes/tests.
- Never launch two concurrent `--bg` builders targeting the same files; isolate parallel build tasks by module ownership or branch/worktree.

## Per-AI instruction files

In addition to this shared `AGENTS.md`, each AI has dedicated role instructions:

- **Agi-Orchestrator (Argon):** [.agents/agents/argon.md](.agents/agents/argon.md) (Antigravity custom agent with `hc` orchestration rules)
- **Agi-Hydrogen:** [.agents/agents/hydrogen.md](.agents/agents/hydrogen.md) (Antigravity custom reviewer agent, read/audit-only by default)
- **Codex (Astra):** [.codex/agents/astra.toml](.codex/agents/astra.toml) (Codex custom subagent), [.codex/astra-home/AGENTS.md](.codex/astra-home/AGENTS.md) (`CODEX_HOME` / prompt role file), and [.codex/config.toml](.codex/config.toml) (`[profiles.astra]`)

## Human workstream ownership

- **Anh Khoa:** authentication—registration, login, MFA, recovery, sessions, and credential security.
- **Dang Khoa:** authorization—roles, permissions, policies, device access, and audit decisions.
- **Khoi:** UI—client screens, role-aware presentation, API error handling, and UI tests.
- **Project owner:** Server and ESP32—API/database integration, CSI contracts, firmware, recorder, deployment, and hardware validation.

AI agents must preserve these boundaries. Authentication proves identity; authorization decides access; UI visibility is never a security boundary.

## Work protocol

Every task must have:

- A short task ID, project manager, assigned builder, and assigned reviewer.
- Clear inputs, outputs, acceptance criteria, and a stop condition.
- An explicit list of files or modules expected to change.
- A validation command and expected evidence.

Recommended task format:

```text
Task: SERVER-CSI-INGEST-01
Manager: Agi-Orchestrator (Argon)
Owner: Codex (Astra)
Reviewer: Agi-Hydrogen
Inputs: project_goal.md, CSI record contract, database schema
Change: Add the versioned CSI session ingestion contract and tests
Expected files: HospitalApi/..., HospitalApi.SmokeTests/...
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

1. `Agi-Orchestrator (Argon)` defines the task boundary, contract, file scope, and validation plan (and dispatches/steers workers via `hc` when applicable).
2. `Codex (Astra)` implements the bounded task and runs scoped validation.
3. `Agi-Hydrogen` reviews the implementation, diff, security boundaries, and test evidence.
4. `Agi-Orchestrator (Argon)` checks the implementation and `Agi-Hydrogen` findings, steers follow-up fixes via `hc send` if needed, resolves conflicts, and runs final integration validation.
5. The human owner approves product, privacy, hardware, and deployment decisions.

For independent tasks, agents may work in parallel on non-overlapping files. For dependent tasks, wait for the contract, migration, or review gate before implementing against it.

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
