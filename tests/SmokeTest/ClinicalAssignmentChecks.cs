using HospitalApi;

internal static class ClinicalAssignmentChecks
{
    // Dữ liệu giả lập do nhà cung cấp đáng tin cậy trả về sau khi xác minh danh tính và phạm vi.
    public static void Run()
    {
        var now = new DateTimeOffset(2030, 1, 1, 8, 0, 0, TimeSpan.Zero);
        var scope = Guid.NewGuid();
        var other = Guid.NewGuid();
        var terms = new ImagingAssignmentTerms(scope, 11, "BV-D011", "ReadImaging", now, now.AddHours(2));
        var target = new VerifiedAssignmentAppointment(Guid.NewGuid(), 11, "BV-D011", scope,
            AssignmentRole.ResidentDoctor, AssignmentCapability.None, true, now.AddDays(-1), now.AddDays(1));
        var sponsor = target with { AppointmentId = Guid.NewGuid(), AccountId = 12, StaffId = "BV-D012",
            Role = AssignmentRole.DepartmentChief, Capabilities = AssignmentCapability.Sponsor };
        var approver = sponsor with { AppointmentId = Guid.NewGuid(), AccountId = 13, StaffId = "BV-D013",
            Capabilities = AssignmentCapability.Approve };
        var officer = sponsor with { AppointmentId = Guid.NewGuid(), AccountId = 14, StaffId = "BV-A014",
            Role = AssignmentRole.StaffAccessOfficer, Capabilities = AssignmentCapability.Activate };
        var assignment = new ClinicalAssignment(terms);
        int checks = 0;
        void Check(bool ok, string name)
        {
            if (!ok) throw new InvalidOperationException("FAIL: " + name);
            checks++;
        }

        bool Act(AssignmentStep step, VerifiedAssignmentAppointment actor, int revision,
            VerifiedAssignmentAppointment? recipient = null, ImagingAssignmentTerms? requested = null,
            DateTimeOffset? at = null, string need = "Theo dõi sau mổ") =>
            assignment.TryAdvance(step, requested ?? terms, revision, actor, recipient ?? target,
                at ?? now.AddMinutes(assignment.State.Revision), need);

        var invalidTerms = new[] { terms with { PatientScope = Guid.Empty }, terms with { Permission = "Read" },
            terms with { StaffId = "unknown" }, terms with { AccountId = 0 }, terms with { StartsAt = terms.EndsAt },
            terms with { StartsAt = default }, terms with { EndsAt = DateTimeOffset.MaxValue },
            terms with { StartsAt = now.ToOffset(TimeSpan.FromHours(7)) } };
        foreach (var invalid in invalidTerms)
            Check(!new ClinicalAssignment(invalid).TryAdvance(AssignmentStep.Sponsor, invalid, 0, sponsor, target, now, "Theo dõi"),
                "invalid assignment terms " + invalid);

        Check(!Act(AssignmentStep.Approve, approver, 0), "approval requires sponsorship");
        Check(!Act(AssignmentStep.Activate, officer, 0), "activation requires approval");
        Check(!Act(AssignmentStep.Sponsor, sponsor, 0, need: " "), "clinical need required");

        var stages = new[] { (AssignmentStep.Sponsor, sponsor), (AssignmentStep.Approve, approver), (AssignmentStep.Activate, officer) };
        foreach (var (step, actor) in stages)
        {
            int revision = assignment.State.Revision;
            var before = assignment.State;
            var badActors = new[] { actor with { Current = false }, actor with { PatientScope = other },
                actor with { ValidUntil = now }, actor with { ValidFrom = now.AddHours(1) },
                actor with { Capabilities = AssignmentCapability.None }, actor with { Role = AssignmentRole.Other },
                actor with { AccountId = 0 }, actor with { StaffId = "" }, actor with { AppointmentId = Guid.Empty },
                actor with { Role = step == AssignmentStep.Activate ? AssignmentRole.DepartmentChief : AssignmentRole.StaffAccessOfficer } };
            foreach (var bad in badActors)
                Check(!Act(step, bad, revision), step + " refused invalid appointment " + bad);
            foreach (var bad in new[] { target with { Current = false }, target with { Role = AssignmentRole.Other },
                target with { AccountId = 15 }, target with { StaffId = "BV-D015" },
                target with { PatientScope = other }, target with { ValidUntil = now },
                target with { ValidUntil = terms.EndsAt.AddSeconds(-1) } })
                Check(!Act(step, actor, revision, recipient: bad), step + " refused invalid target " + bad);

            foreach (var changed in new[] { terms with { PatientScope = other }, terms with { AccountId = 15 },
                terms with { StaffId = "BV-D015" }, terms with { Permission = "Read" },
                terms with { StartsAt = now.AddMinutes(1) }, terms with { EndsAt = now.AddMinutes(90) },
                terms with { EndsAt = terms.EndsAt.ToOffset(TimeSpan.FromHours(7)) } })
                Check(!Act(step, actor, revision, requested: changed), step + " refused mismatched binding " + changed);

            Check(!Act(step, actor, revision - 1), step + " rejected stale revision");
            Check(!Act(step, actor, revision, at: terms.EndsAt), step + " refused expired window");
            if (step == AssignmentStep.Approve)
            {
                Check(!Act(step, actor with { AccountId = sponsor.AccountId, StaffId = sponsor.StaffId }, revision),
                    "sponsor cannot approve under another appointment");
                Check(!Act(step, actor with { AccountId = target.AccountId, StaffId = target.StaffId }, revision),
                    "recipient cannot approve under another appointment");
            }
            if (step == AssignmentStep.Activate)
                Check(!Act(step, actor, revision, at: now), "activation cannot predate approval");
            Check(assignment.State == before, step + " denials preserve evidence and revision");
            Check(Act(step, actor, revision, at: now.AddMinutes(revision)), step + " accepted");
            Check(!Act(step, actor, revision), step + " rejected replay");
        }
        var final = assignment.State;
        Check(final.Revision == 3 && final.CareNeed == "Theo dõi sau mổ", "clinical need retained");
        Check(final.Sponsorship == new AssignmentDecision(sponsor.AccountId, sponsor.StaffId, sponsor.AppointmentId, now)
            && final.Approval == new AssignmentDecision(approver.AccountId, approver.StaffId, approver.AppointmentId, now.AddMinutes(1))
            && final.Activation == new AssignmentDecision(officer.AccountId, officer.StaffId, officer.AppointmentId, now.AddMinutes(2)),
            "identities, appointments and timestamps retained");
        Check(assignment.Terms == terms, "activation retains exact grant terms");
        var race = new ClinicalAssignment(terms);
        int accepted = 0;
        Parallel.For(0, 8, _ =>
        {
            if (race.TryAdvance(AssignmentStep.Sponsor, terms, 0, sponsor, target, now, "Theo dõi"))
                Interlocked.Increment(ref accepted);
        });
        Check(accepted == 1 && race.State.Revision == 1, "one winner for concurrent sponsorship");
        Console.WriteLine($"PASS {checks} clinical assignment checks");
    }
}
