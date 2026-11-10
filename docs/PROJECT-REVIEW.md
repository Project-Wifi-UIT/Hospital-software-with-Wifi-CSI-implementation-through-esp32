# Project review — 23 October 2026

For current setup and deployment commands, see the [project README](../README.md) and [API deployment guide](../HospitalApi/README.md). This review records the October 2026 integration.

## Source of requirements

Reviewed the local assignment 2.2 requirements, the team design, course project requirements and repository-management material. The local learning guide describes implemented features separately from proposed cryptography/CSI work.

| Deliverable | Requirement | Implementation reference |
| --- | --- | --- |
| Assignment 2.2 | Three WinForms screens, direct SQL Server access through a repository, registration/login, salted password hashing, eight tests | `HospitalUsers/` and [October test evidence](../reports/evidence/2026-10-13/README.md) |
| UI redesign | Five preview states and adaptive layout | `UI-Preview/` |
| Course project | At least two GUI clients, server database, team-developed network stack, documented ports/messages and multiple connections | Future protocol/integration work; HTTPS API alone is not evidence of a custom network stack |
| Extended hospital design | Identity, role approval, auditing; proposed CSI and cryptography extensions | Read the learning guide's implemented/proposed labels |

## Repository findings and changes

- Main contains the business application and API alongside a separate UI preview project.
- Exclude nested bin/obj files from project items so stale build output from other branches cannot cause duplicate assembly attributes.
- Exclude local API address, generated artifacts, capture output and report scratch files from accidental commits. Existing files remain on disk.
- Align narrow registration layout with its existing 760-unit test and verify that widening restores two columns without losing input.
- The README uses repository-relative instructions and links to the deployment guide and final report.
- CONTRIBUTING records the requested new-branch-per-pushed-commit rule.

## Learning materials

The local Obsidian vault at `D:\Project\Hospital Knowledge` contains course readings, the final report, the learning guide and selected tracked source snapshots. Its Learning Library identifies source paths, dates and checksums. Imported snapshots are study copies; edit production code in the repository.

Historical SQL/API evidence remains dated 13 October. The UI validation recorded for this change does not claim a new SMTP or production SQL test.

## Validation on 23 October 2026

Release build: 0 warnings, 0 errors. Capture: 20 screenshots; 12 interaction checks pass, including narrow and wide registration layout. Logs: [interaction checks](evidence/2026-10-23/interaction-checks.txt) and [layout](evidence/2026-10-23/layout.txt).

## Main integration

On `main`, preview validation uses `--project UI-Preview/HospitalManagement.csproj` from the repository root. The application and API use separate project files.

Integration validation: Windows client and relocated preview Release builds passed. All 51 isolated API/OTP checks and 12 preview checks passed. NuGet reported NU1902/NU1903 advisories for the existing System.Security.Cryptography.Pkcs 10.0.0 dependency (GHSA-2fmv-rv2c-59x7 and GHSA-846f-f764-76mx); dependency remediation is not part of this branch integration. Production SQL and SMTP were not exercised.
