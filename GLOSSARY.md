# Hospital access

These terms describe staff access and the evidence the hospital keeps about clinical reads.

## Language

### Staff accounts

**Rejection** means declining a pending staff registration during approval.

**Suspension** means temporarily withdrawing access from an approved staff account. Lifting the suspension restores the account to approved status.

**Account deletion** permanently ends access through a staff account and removes it from account management. Past approvals and audit entries remain attributable to the account.

**Protected appointment** is an appointment that gives its holder additional protection from account-management actions. Examples include Administrator and Privacy Officer.

### Observation access

**Clinical version** is a numbered revision of an Observation. Several clinical versions can share one encryption policy version.

**Current Observation** is the latest recorded version of a protected Observation. The original is current until the first correction.

**Prior version** is an earlier version of an Observation that a correction has superseded.

**Version history** lists all clinical versions of an Observation, including the current one, with the author and save time when available.

**Requested version** is the clinical version a reader selects by number.

**Resolved version** is the clinical version the hospital found for a read. An unsuccessful lookup can have a requested version and no resolved version.

**Observation release** occurs when the hospital sends the encrypted Observation to the requesting client. The client may decrypt it later.

**Independent receipt** is the evidence service's acknowledgment that it recorded a particular audit event.

**Rate-limit summary** is a count of clinical read attempts rejected by the rate limiter and recorded together for a specified time interval. It describes the volume of rejections without identifying individual attempts.
