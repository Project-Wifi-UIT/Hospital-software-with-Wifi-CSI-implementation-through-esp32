# Project review — 23 October 2026

## Source of requirements

Reviewed the local assignment 2.2 requirements, the team design, course project requirements and repository-management material. The local learning guide describes implemented features separately from proposed cryptography/CSI work.

| Deliverable | Requirement | Implementation reference |
| --- | --- | --- |
| Assignment 2.2 | Three WinForms screens, direct SQL Server access through a repository, registration/login, salted password hashing, eight tests | feature/hospital-internet-api; stored evidence from 13 October |
| UI redesign | Five preview states and adaptive layout | feature/UI and its follow-up branches |
| Course project | At least two GUI clients, server database, team-developed network stack, documented ports/messages and multiple connections | Future protocol/integration work; HTTPS API alone is not evidence of a custom network stack |
| Extended hospital design | Identity, role approval, auditing; proposed CSI and cryptography extensions | Read the learning guide's implemented/proposed labels |

## Repository findings and changes

- Remote default branch is main. The UI and business/API implementations remain on distinct branches. The current work creates a new branch rather than merging incompatible layouts automatically.
- Exclude nested bin/obj files from project items so stale build output from other branches cannot cause duplicate assembly attributes.
- Exclude local API address, generated artifacts, capture output and report scratch files from accidental commits. Existing files remain on disk.
- Align narrow registration layout with its existing 760-unit test and verify that widening restores two columns without losing input.
- README uses repository-relative instructions and points to the business branch and final report.
- CONTRIBUTING records the requested new-branch-per-pushed-commit rule.

## Learning materials

The local Obsidian vault at `D:\Project\Hospital Knowledge` contains course readings, the final report, the learning guide and selected tracked source snapshots. Its Learning Library identifies source paths, dates and checksums. Imported snapshots are study copies; edit production code in the repository.

Historical SQL/API evidence remains dated 13 October. The UI validation recorded for this change does not claim a new SMTP or production SQL test.

## Validation on 23 October 2026

Release build: 0 warnings, 0 errors. Capture: 20 screenshots; 12 interaction checks pass, including narrow and wide registration layout. Logs: [interaction checks](evidence/2026-10-23/interaction-checks.txt) and [layout](evidence/2026-10-23/layout.txt).
