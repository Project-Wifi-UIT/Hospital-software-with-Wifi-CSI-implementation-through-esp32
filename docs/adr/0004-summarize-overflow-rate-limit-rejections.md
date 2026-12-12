# Summarize rate-limit rejections when the audit queue fills

Waiting for an independent receipt on every rate-limited read can consume the evidence capacity needed for clinical releases. Use a bounded queue for individual rejections. When the queue fills, record overflow rejections together in a durable summary with a count and time interval.

Each response carries its own public support ID. Return `429 RATE_LIMITED` as soon as the attempt is durably queued or counted locally. If neither succeeds, return `503 TEMPORARY_SERVICE_ERROR`.

## What the summary proves

Count each captured rejection once, either individually or in a summary. Obtain and verify one independent receipt for each closed summary in the background. The verifier compares the summary across both stores without expecting a separate response outcome for it.

Omit individual support IDs from overflow storage to keep its size independent of the number of attempts in the interval. The receipt confirms the reported count and interval. It cannot establish whether a particular support ID contributed to that count.
