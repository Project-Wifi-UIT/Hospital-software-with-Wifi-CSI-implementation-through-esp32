namespace HospitalApi;

// Sink nhat ky tro ly cong benh nhan. Khi Audit bat: giao cho AuditDelivery (SQL + evidence, fail-closed).
// Khi Audit tat nhung tro ly bat: giu trong bo nho tien trinh cac su kien cung AuditEventFactory,
// toi da 500 nhom request (evict nhom cu nhat), khong bao gio bao "evidence acknowledged".
internal sealed class PatientAssistantAudit : IPatientAssistantAuditSink
{
    internal const int MaxMemoryGroups = 500;

    private readonly AuditDelivery? delivery;
    private readonly TimeProvider clock;
    private readonly object memoryGate = new();
    private readonly Dictionary<Guid, List<EvidenceSubmission>> memory = new();

    public PatientAssistantAudit(AuditDelivery? delivery = null, TimeProvider? clock = null)
    {
        this.delivery = delivery;
        this.clock = clock ?? TimeProvider.System;
    }

    // Sink chi dang ky khi tro ly duoc bat: hoac SQL fail-closed hoac bo nho trong tien trinh.
    public bool IsAuditEnabled => true;

    public async Task<bool> RecordDecisionAsync(
        PatientAssistantAuditContext context,
        CancellationToken cancellationToken)
    {
        var item = AuditEventFactory.CreateAssistantDecision(context, clock.GetUtcNow());
        if (delivery is null)
        {
            // Bo nho khong the that bai nen khong bao gio chan quyet dinh (fail-closed chi ap dung cho SQL delivery).
            RecordMemory(item);
            return true;
        }

        using var window = new ReceiptWindow(cancellationToken);
        return await delivery.DeliverAsync(item, window);
    }

    public async Task RecordOutcomeAsync(
        PatientAssistantAuditContext context,
        CancellationToken cancellationToken)
    {
        var item = AuditEventFactory.CreateAssistantOutcome(context, clock.GetUtcNow());
        if (delivery is null)
        {
            RecordMemory(item);
            return;
        }

        using var window = new ReceiptWindow(CancellationToken.None);
        await delivery.DeliverAsync(item, window);
    }

    // Doc toan bo su kien trong bo nho (khong proof, chua acknowledged) de kho quan tri anh xa giong nguon SQL.
    public IReadOnlyList<PatientAssistantAuditEventRow> SnapshotRows()
    {
        lock (memoryGate)
        {
            return memory.Values
                .SelectMany(list => list)
                .Select(item => new PatientAssistantAuditEventRow(
                    item.EventId, item.RequestId, item.RecordedAtUtc, item.EventJson, null, false))
                .ToArray();
        }
    }

    private void RecordMemory(EvidenceSubmission item)
    {
        lock (memoryGate)
        {
            if (!memory.TryGetValue(item.RequestId, out var events))
                memory[item.RequestId] = events = [];
            events.Add(item);
            if (memory.Count > MaxMemoryGroups)
            {
                var oldest = memory.MinBy(pair => pair.Value.Max(eventItem => eventItem.RecordedAtUtc)).Key;
                memory.Remove(oldest);
            }
        }
    }
}
