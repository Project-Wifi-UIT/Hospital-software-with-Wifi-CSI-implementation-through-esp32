# Require a receipt for every encrypted Observation version

Corrections preserve the clinical content of earlier versions. When Observation auditing is enabled, the API must verify an independent receipt for the access decision and then recheck authorization before releasing any encrypted version. This rule covers the record, its head and every numbered version.

Listing version numbers, authors and save times requires no receipt. Listing history and opening a numbered version both require `Read` and `ReadHistory`.

## Which version the receipt covers

Record the logical Observation ID and the resolved clinical version in both the decision and the outcome. Keep the requested number separate so a failed lookup cannot imply that the requested version existed. An encryption policy version can apply to several clinical versions.

If a clinician selects version 2 and a correction creates version 3 during the receipt wait, release version 2 only if its identity, policy and access checks still pass. A request for the latest version must stop if the current version changes during the wait.
