# Branch and commit workflow

For this project, create a **new branch for every new commit that will be pushed**. Finish the changes and checks before committing. Use one commit per newly published branch. For a follow-up change, create another branch before making its commit, even if it builds on the previous branch.

1. Run `git status` and `git fetch origin`.
2. Select the correct base: the UI preview and the business/API implementation currently have separate histories of work. Do not assume main contains the complete application.
3. Create a unique branch, for example `git switch -c fix/short-description-YYYYMMDD`.
4. Edit and validate. Stage only intended files using explicit paths.
5. Review `git diff --cached` and `git diff --cached --check`.
6. Create one commit, then `git push -u origin HEAD`.
7. For the next commit, create a new branch with a new name. Do not amend or force-push the published branch.

Existing branches should be integrated only after the base and tests have been reviewed. No automatic branch deletion or default-branch change is implied by this workflow.

## UI validation

```powershell
dotnet build HospitalManagement.csproj -c Release
dotnet run --project HospitalManagement.csproj -c Release --no-build -- --capture-ui test-output/ui-review
```

The capture command exits after producing screenshots, layout.txt and interaction-checks.txt. A nonzero exit means failure. The preview uses synthetic data and does not contact the production database.

Keep generated build/capture output and local configuration out of commits. Include selected source, migration, documentation and deliberate test evidence. Never stage the whole working directory without reviewing untracked files.
