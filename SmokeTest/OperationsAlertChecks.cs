using System.Net.Mail;
using System.Text.Json;
using HospitalApi;
using Microsoft.Extensions.Logging.Abstractions;

internal static class OperationsAlertChecks
{
    public static async Task Run()
    {
        var temp = Directory.CreateTempSubdirectory("hospital-operations-");
        try
        {
            await CheckOutbox(Path.Combine(temp.FullName, "ops.json"));
            await CheckRequestTrackingCap(Path.Combine(temp.FullName, "ops-cap.json"));
        }
        finally { temp.Delete(recursive: true); }
    }

    private static async Task CheckRequestTrackingCap(string path)
    {
        var now = new MutableClock();
        using (var queue = new OpsAlertQueue(path, "test", now))
        {
            for (int i = 0; i < 4100; i++)
                await queue.Observe("decision", "receipt_timeout", Guid.NewGuid(), now.Now, default);
            var next = (await queue.Next(default))!.Value;
            Check(next.Excerpt.AffectedRequests == 4100,
                "Overflow counter preserves total affected request count past 4096");
        }
        using var store = new FileWorkflowStore(path);
        var state = await store.ReadAsync<OpsState>("operations/evidence", default);
        var incident = state!.Incidents.Single();
        Check(incident.Requests.Count <= 4096 && incident.OverflowRequests == 4,
            "Tracked request set stays capped at 4096 while counting distinct overflow requests");
    }

    private static async Task CheckOutbox(string path)
    {
        var now = new MutableClock();
        var request = Guid.NewGuid();
        using (var initial = new OpsAlertQueue(path, "test", now))
        {
            await initial.Observe("decision", "receipt_invalid", request, now.Now, default);
            await initial.Observe("decision", "receipt_invalid", request, now.Now, default);
            await initial.Observe("decision", "receipt_invalid", Guid.NewGuid(), now.Now, default);
            await initial.Observe("outcome", null, Guid.NewGuid(), now.Now, default);
        }
        using var queue = new OpsAlertQueue(path, "test", now);
        var review = new FakeReview();
        var mail = new FakeMail();
        var worker = new OperationsAlertWorker(queue, review, mail, now, NullLogger<OperationsAlertWorker>.Instance);
        var first = (await queue.Next(default))!.Value;
        Check(first.Excerpt.AffectedRequests == 2 && first.Notice.Kind == "opened", "Durable pending alerts survive restart and count distinct affected requests");
        await queue.Observe("decision", null, Guid.NewGuid(), now.Now, default);
        Check((await queue.Next(default))?.Notice.Kind == "combined", "Only the recovered operation closes its incident; confirmed-unsent alert and recovery combine");
        await worker.DispatchOne(default);
        var combined = mail.Sent.Single();
        Check(combined.Kind == "combined" && combined.Body.Contains("AI assessment") && combined.Body.Contains(review.Text) &&
            !combined.Body.Contains(request.ToString()) && review.Excerpts.Single().AffectedRequests == 2,
            "One email combines the original allowlisted excerpt and review without request identifiers");
        var serialized = JsonSerializer.SerializeToElement(review.Excerpts.Single(), JsonSerializerOptions.Web);
        Check(serialized.EnumerateObject().Select(p => p.Name).Order().SequenceEqual(new[]
            { "incidentId","environment","service","failureCode","firstFailureUtc","lastFailureUtc","affectedRequests","recoveredUtc","message" }.Order()),
            "Review input exposes only allowlisted operational fields");

        await queue.Observe("decision", "evidence_tls_failed", Guid.NewGuid(), now.Now, default);
        mail.NextFailure = new IOException("Uncertain remote acceptance.");
        await worker.DispatchOne(default);
        var uncertain = mail.Sent.Last();
        await queue.Observe("decision", null, Guid.NewGuid(), now.Now, default);
        await worker.DispatchOne(default);
        Check(mail.Sent.Last().Kind == "recovered" && mail.Sent.Last().Incident == uncertain.Incident,
            "Uncertain opening sends a separate recovery for the same incident");
        now.Now += TimeSpan.FromSeconds(6);
        int before = review.Excerpts.Count;
        await worker.DispatchOne(default);
        Check(mail.Sent.Last() == uncertain && review.Excerpts.Count == before,
            "SMTP retry preserves the prepared email, incident ID and Message-ID without rerunning review");
        Check(await queue.Next(default) is null, "Mail acceptance drains completed notices");

        await queue.Observe("decision", "event_id_conflict", Guid.NewGuid(), now.Now, default);
        // Move almost to the original 10-second deadline; worker must only wait for the remaining fraction.
        now.Now += TimeSpan.FromMilliseconds(9950);
        review.Stall = true;
        await worker.DispatchOne(default);
        Check(mail.Sent.Last().Body.EndsWith("AI review unavailable.") && review.Cancelled,
            "Slow AI review uses the original 10-second deadline and sends the fallback");
        review.Stall = false;

        await queue.Observe("decision", null, Guid.NewGuid(), now.Now, default);
        await worker.DispatchOne(default);
        await queue.Observe("decision", "receipt_timeout", Guid.NewGuid(), now.Now, default);
        var beforeReview = review.Excerpts.Count;
        now.Now += TimeSpan.FromSeconds(15);
        await worker.DispatchOne(default);
        Check(review.Excerpts.Count == beforeReview && mail.Sent.Last().Body.EndsWith("AI review unavailable."),
            "An expired review budget after downtime goes straight to the fallback");

        await queue.Observe("decision", null, Guid.NewGuid(), now.Now, default);
        await worker.DispatchOne(default);
        await queue.Observe("decision", "receipt_timeout", Guid.NewGuid(), now.Now, default);
        mail.NextFailure = new SmtpFailedRecipientException("Recipient rejected");
        await worker.DispatchOne(default);
        await queue.Observe("decision", null, Guid.NewGuid(), now.Now, default);
        await worker.DispatchOne(default);
        Check(mail.Sent.Last().Kind == "combined", "A confirmed recipient rejection permits a combined recovery");
    }

    private static void Check(bool result, string text)
    {
        if (!result) throw new InvalidOperationException(text);
        Console.WriteLine("PASS: " + text);
    }

    private sealed class FakeReview : IOperationsReview
    {
        public string Text => "Verify the issuer trust and certificate validity.";
        public readonly List<AlertExcerpt> Excerpts = [];
        public bool Stall;
        public bool Cancelled;
        public async Task<string?> Review(AlertExcerpt excerpt, CancellationToken token)
        {
            Excerpts.Add(excerpt);
            if (Stall)
            {
                using var registration = token.Register(() => Cancelled = true);
                await Task.Delay(Timeout.InfiniteTimeSpan, token);
            }
            return Text;
        }
    }

    private sealed class FakeMail : IOperationsMail
    {
        public readonly List<(Guid Id, Guid Incident, string Kind, string Body)> Sent = [];
        public Exception? NextFailure;
        public Task Send(OpsNotice notice, string body, CancellationToken token)
        {
            Sent.Add((notice.Id, notice.Incident, notice.Kind, body));
            var failure = Interlocked.Exchange(ref NextFailure, null);
            return failure is null ? Task.CompletedTask : Task.FromException(failure);
        }
    }
}
