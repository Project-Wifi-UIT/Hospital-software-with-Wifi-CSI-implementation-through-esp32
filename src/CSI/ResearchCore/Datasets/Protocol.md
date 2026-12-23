# Offline dataset commands, pipe v1

Use PipeBackend.Datasets after an explicit user action. The four commands use
the existing v1 envelope. All request fields below are mandatory. Unknown
fields are rejected. Read calls throw BackendException on a negative reply.
Writes return BackendReply with null data. After an interrupted write, refresh
before making any new decision. Cancellation cannot roll a write back.

| Command | Request data | Success data |
| --- | --- | --- |
| datasetList | `{offset,limit}` | `{total,items:[item]}` |
| datasetDetails | `{id,version,offset,limit}` | `{id,version,state,daysLeft,export,total,sessions:[split]}` |
| datasetExport | `{id,version,confirm:"EXPORT_SUMMARY"}` | null |
| datasetWithdraw | `{id,version,confirm:"DELETE_STUDY"}` | null |

The adapter sends an internal Offline-only `datasetDrain` with null data
before withdrawal. It uses the reserved stream-stop slot and five-second
deadline. Admission closes before the request is queued. The owner cancels
outstanding list, details and export work together on receipt and stops replay.
All prior dataset requests must have terminal replies before a successful
null drain reply. An outstanding cancel acknowledgement cannot defer the
owner's cancellation decision. Export commits and drain acceptance use
the same lock. A completed publication can precede drain acceptance.

Cancelling withdrawal while waiting for the drain cancels the caller
immediately and skips deletion. The adapter still observes the drain
to completion. Other dataset requests and replay remain busy until its
terminal reply or session failure. A new withdrawal requires a new user
decision. Once deletion has started, re-list to check the remaining scope.

Offsets start at zero. List accepts 0–255 and limit 1–8. Details accepts
0–3 and limit 1–4. Total counts all studies or all reviewed sessions before
pagination. Each list item has exactly `{id,version,state,daysLeft,export,sessions:[split]}`
and includes all reviewed splits. The list sorts by opaque ID. The selected
pair consists of two lowercase 64-character hex strings. ID binds the direct
child name and filesystem identity. Version binds the recognized file inventory
and file stamps plus SHA-256 of authorized pinned evidence for valid studies.
A new study, changed evidence, or partial withdrawal requires a fresh selection.
Page requests are independent snapshots.

State is verified, unreviewed, denied, expired or withdrawn. DaysLeft is
1–90 while current, 0 when expired and null when denied or withdrawn.
Only verified returns reviewed sessions or permits export. Invalid, missing or
revoked evidence never returns partial counts. Unexpected contents or unsafe
paths fail the request. Active journals or lock contention return study_busy.

Each split has exactly `{split,permission,windows,measured,standing,sitting,walking}`.
Split order is train, validation, test, check-v2. Permission is train on
the first three and evaluate on the independent fresh check. Windows counts
all reviewed one-second rows. Measured counts verified CSI windows, including
unlabelled samples. Each label count uses windows as denominator. Subtract
the sum from windows to obtain the unlabelled count. A scored check is
never counted as another reviewed session. For `check-v2.json` the bridge
checks the nested `check.sources`, version, report structure and row alignment,
approval, separate evaluation permission, session independence and journal
payloads. It never runs inference or recomputes the scores. This does not
authenticate the reviewer or certify models.

Export also requires a separate, independently provisioned UTF-8 JSON file
`dataset-export-grants.json` beside the trusted bridge. No grant ships with
the software. The array must contain exactly one entry for this ID with
`{"id":"<id>","version":"<version>","export":true}`. Approval and the
exact version are rechecked under lock. The local output is exclusively
`summary-v1.json` inside the study with `{v:1,sessions:[split]}`. A pending
summary is never promoted on retry. No caller-selected destination is accepted.

For withdrawal show the selected ID and version, require fresh confirmation
of deleting the entire selected study including the local summary, and clear
previous views. The adapter drains replay first. Cleanup can resume only after
relisting and reconfirming the remaining scope. Once only the withdrawal
marker remains, the directory is renamed within recordings to a name bound
to its filesystem identity. If interrupted before or after marker removal,
this directory appears as withdrawn with a new selection. No arbitrary
empty directory qualifies. Never auto-retry writes.

### Rechecking displayed results

Offline datasetDetails also accepts the pair of additional fields split and models.
The split must be validation, test or check-v2. The models object contains one or
both of v1 and v2 mapped to the exact lower-case SHA-256 artifact digests currently
shown. Only v2 is valid for check-v2. Under the existing study lock the bridge
checks the independent reviews and the split before returning verified metadata.
Missing or changed approval invalidates the displayed results. The response shape
is unchanged. The check does not run scoring or open a replay stream.
