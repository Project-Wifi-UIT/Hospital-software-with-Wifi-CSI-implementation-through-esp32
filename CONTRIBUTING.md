# Required branch rule

Create a new branch for every new commit that will be pushed. Prepare and validate the complete change, publish one commit on that branch, then integrate it into main. Never amend or force-push a published branch. A fast-forward of main to an already published integration commit does not create another commit.

# Team Git and release workflow

This is the team's proposed engineering workflow, not a certification. Repository rules must also be enabled on GitHub to enforce reviews. The course submission branch is main; keep it runnable. If the lecturer requires dev, integrate features there through PRs, then submit a tested dev-to-main PR. Otherwise use short-lived feature branches directly against main.

## Before coding

Create an issue with the problem, acceptance criteria, owner and test plan. Check `git status` first. Do not discard another person's changes or switch branches blindly with unfinished work. Current OTP and other local changes must be reviewed before being committed; do not treat them as an already released version.

For a clean checkout:

```powershell
git switch main
git pull --ff-only origin main
git switch -c feature/short-description
```

Use feature/, fix/ or docs/ names. Keep each change focused and reviewable. Commit source, migrations and documentation; exclude bin/obj/artifacts, local configuration, credentials, private keys and real patient data. .gitignore does not remove a secret already tracked. If a secret leaks, revoke/rotate it first and coordinate history cleanup.

## Validate and review the staged changes

```powershell
dotnet build HospitalUsers/HospitalUsers.csproj -c Release
dotnet run --project HospitalApi.SmokeTests/HospitalApi.SmokeTests.csproj -c Release
git diff --check
git status --short
git diff
git add -- path/to/intended-file
git diff --cached
git commit -m "feat(client): describe the user-visible change"
git push -u origin feature/short-description
```

Replace example paths/names. Stage deliberately, especially in a checkout containing other unfinished work. The smoke suite uses test storage/mail, not the production database. Passing it does not prove database migrations or real email delivery work. Test those separately in a controlled environment when affected.

Open a PR with the problem, behavior change, tests/evidence, migrations, compatibility and rollback notes. One teammate other than the author reviews it. Resolve review conversations and rerun affected checks. Avoid force-pushing shared main/dev. If remote history changed, fetch and integrate it; do not use force push as a fix for rejection. Rebase only your own branch with team agreement; use --force-with-lease only when intentionally updating that branch's reviewed history.

## GitHub enforcement to configure

Protect main (and dev if used): require PRs, at least one independent approval, passing `build-and-test`, resolved conversations, and no force pushes/deletions. Dismiss stale approval after substantive changes. Enable available secret scanning/push protection and dependency alerts. These remote settings are not enabled merely by adding this document or a workflow file.

CI runs with read-only repository permissions and no production credentials. Never execute untrusted PR code using production secrets. Review dependency updates and pin release-critical tooling as your team matures.

## Publish a test executable

```powershell
.\Publish-Client.ps1 -ApiUrl 'https://api.uitenglishclub.link' -Version 0.1.0
```

Check the deployed API at `https://api.uitenglishclub.link/health` before publishing. Use a different HTTPS base URL for a separate environment. See the [server deployment and verification guide](HospitalApi/README.md) and the [packaged client instructions](docs/CLIENT-QUICKSTART.txt).

Requires a .NET 10 SDK on the build computer. Produces a self-contained Windows x64 folder, ZIP, SHA-256 sidecar and release-info.json under ignored artifacts/. Test the extracted ZIP on a separate Windows machine. Keep the entire folder together. The included configuration contains only the API address. A release from a dirty checkout is labeled UncommittedChanges=true; use it for internal testing only.

For a public release: merge the reviewed PR, build from the clean approved commit, run checks, create an annotated version tag such as v0.1.0, push that tag deliberately and create a GitHub Release with ZIP/checksum assets. Document client/API compatibility, schema changes, known limitations and setup instructions. Do not put binaries into ordinary source commits. Do not overwrite existing version assets; publish a new version. The script generates an unsigned test build; production distribution additionally needs publisher code signing and a maintained update process. Rebuild self-contained packages when bundled runtime security updates are needed.

Rollback must consider API/schema compatibility; restoring an old executable alone may not reverse a database migration. Back up and test database migrations before release.

## References

- [Microsoft .NET publishing](https://learn.microsoft.com/en-us/dotnet/core/deploying/)
- [GitHub protected branches](https://docs.github.com/en/repositories/configuring-branches-and-merges-in-your-repository/managing-protected-branches/about-protected-branches)
