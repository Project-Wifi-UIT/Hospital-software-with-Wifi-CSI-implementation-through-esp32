using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using HospitalApi;
using HospitalUsers.Models;
using Microsoft.Extensions.DependencyInjection;

internal static partial class PatientAssistantChecks
{
    private const string WayfindingGuard = """{"topicClass":"wayfinding","allowed":true}""";

    private static async Task<PatientAssistantApiResponse> Route(Harness host, string token, string message,
        string? conversationId = null)
    {
        int before = host.Llm.AnswerCalls;
        using var response = await host.Send(HttpMethod.Post, "/api/patient-assistant",
            JsonSerializer.Serialize(new { message, conversationId }), token);
        var body = await response.Content.ReadFromJsonAsync<PatientAssistantApiResponse>();
        Check(response.StatusCode == HttpStatusCode.OK &&
            body is { Success: true, ResponseId: null, IsEmergency: false, GuardVerdict: PatientAssistantVerdicts.Allowed } &&
            (conversationId == null || body.ConversationId == conversationId) &&
            host.Llm.AnswerCalls == before && host.Llm.GuardInputs.Last() == PatientAssistantGuard.WrapGuardUserMessage(message) &&
            !host.Llm.GuardInputs.Last().Contains(PatientId) && !host.Llm.GuardInputs.Last().Contains("patient_profile"),
            $"Local route for '{message}' sends only the question to classification");
        return body!;
    }

    private static void ExpectCard(PatientAssistantApiResponse body, string code)
    {
        var card = DepartmentCatalog.Find(code)!.Card!;
        Check(JsonSerializer.Serialize(body.GuidanceCard) == JsonSerializer.Serialize(card) &&
            body.Clarification is null && body.QuickActions is null &&
            body.Message == $"Dữ liệu mô phỏng — {card.DepartmentName}\n{card.Location}\n{card.Hours}\n" +
                $"{string.Join(" • ", card.Services)}\n{card.Directions}\n{card.Note}",
            $"Only catalog metadata is displayed for {code} (received {body.GuidanceCard?.DepartmentName ?? "no card"})");
    }

    private static void ExpectReception(PatientAssistantApiResponse body)
    {
        using var stream = DepartmentCatalog.OpenReference();
        using var reference = JsonDocument.Parse(stream);
        var place = reference.RootElement.GetProperty("landmarks").EnumerateArray()
            .Single(p => p.GetProperty("nameVi").GetString() == "Quầy Tiếp nhận");
        Check(body is { GuidanceCard: null, Clarification: null, QuickActions: null } &&
            body.Message == $"Dữ liệu mô phỏng — Quầy Tiếp nhận\n{place.GetProperty("location").GetProperty("zoneLabelVi")}\n" +
                $"{place.GetProperty("operatingHours").GetProperty("scheduleVi")}\n{place.GetProperty("directionsFromMainEntranceVi")}",
            $"Fallback provides only the catalog reception directions (clarification={body.Clarification != null})");
    }

    private static async Task DepartmentChecks()
    {
        foreach (bool enabled in new[] { false, true })
        {
            await using var host = await Harness.Start(enabled: enabled);
            using var response = await host.Send(HttpMethod.Get, "/api/departments", null);
            var catalog = await response.Content.ReadFromJsonAsync<DepartmentCatalogResponse>();
            Check(response.StatusCode == HttpStatusCode.OK &&
                catalog is { Version: "2.0.0", DataClassification: "synthetic-demo", ClinicalReviewStatus: "pending" } &&
                catalog.Departments.Count == 21 && catalog.Departments.Count(d => d.PatientCare) == 20 &&
                catalog.Departments.Single(d => !d.PatientCare).Code == "CNTT" &&
                catalog.Departments.Select(d => d.Code).Distinct().Count() == 21 &&
                catalog.Departments.SequenceEqual(DepartmentCatalog.All.Select(d => d.Summary)),
                $"Public catalog contains 20 clinical departments and administrative CNTT with assistant enabled={enabled}");
            if (!enabled) continue;
            string token = (await host.Login(PatientId, Password)).Login.AccessToken!;
            foreach (var department in catalog!.Departments.Where(d => d.PatientCare))
            {
                host.Llm.GuardContent = JsonSerializer.Serialize(new
                    { topicClass = "wayfinding", allowed = true, departmentCode = department.Code });
                string message = department.Code switch
                {
                    "HOI_SUC" => "Giờ thăm Khoa Hồi sức",
                    "CHAN_DOAN_HINH_ANH" => "Đã có phiếu chỉ định Khoa Chẩn đoán hình ảnh",
                    _ => $"{department.DisplayName} ở đâu?"
                };
                ExpectCard(await Route(host, token, message), department.Code);
            }
        }

        await using var routing = await Harness.Start(audit: true);
        string patient = (await routing.Login(PatientId, Password)).Login.AccessToken!;
        routing.Llm.GuardContent = WayfindingGuard;
        var skin = await Route(routing, patient, "Khoa Da lieu o dau?", "private-directions");
        ExpectCard(skin, "DA_LIEU");
        var events = await routing.AwaitAuditEvents(skin.RequestId);
        Check(events.Length == 2 && events.Select(EventType).Order().SequenceEqual(new[] { "decision", "outcome" }) &&
            events.All(e => IsValidEvidence(e) && string.IsNullOrEmpty(Field(e, "responseId")) &&
                new[] { "Da lieu", "private-directions", PatientId, "guidanceCard", "quickActions",
                    "intentCode", "clarification", "patient_profile" }
                .All(term => !e.EventJson.Contains(term, StringComparison.OrdinalIgnoreCase))) &&
            string.IsNullOrEmpty(Field(events.Single(e => EventType(e) == "decision"), "departmentCode")) &&
            Field(events.Single(e => EventType(e) == "outcome"), "departmentCode") == "DA_LIEU",
            "Only the delivered catalog code is recorded, excluding prompts, profiles, conversation and model IDs");
        foreach (string message in new[] { "Khoa Hồi sức ở đâu?", "Khoa Chẩn đoán hình ảnh ở đâu?",
            "Chưa có phiếu chỉ định chụp MRI", "Dịch vụ laser ở đâu?", "Khoa Sao Hỏa ở đâu?", "CNTT ở đâu?" })
            ExpectReception(await Route(routing, patient, message));
        ExpectCard(await Route(routing, patient, "Bác sĩ đã chỉ định chụp MRI"), "CHAN_DOAN_HINH_ANH");
        routing.Llm.GuardContent = """{"topicClass":"wayfinding","allowed":true,"departmentCode":"DA_LIEU"}""";
        ExpectReception(await Route(routing, patient, "Khoa Mắt ở đâu?"));
        routing.Llm.GuardContent = """{"topicClass":"symptoms","allowed":true}""";
        var mild = await Route(routing, patient, "Tôi bị ngứa da nhẹ");
        ExpectCard(mild, "DA_LIEU");
        Check(mild.Disclaimer == PatientAssistantCopy.ClinicianDisclaimerVi, "Skin guidance retains the clinical disclaimer");
        ExpectReception(await Route(routing, patient, "Giờ thăm Khoa Hồi sức"));
        routing.Llm.GuardContent = """{"topicClass":"symptoms","allowed":true,"intentCode":"IMAGING_ORDERED"}""";
        ExpectReception(await Route(routing, patient, "Tôi cần hỗ trợ"));
        routing.Llm.GuardContent = """{"topicClass":"symptoms","allowed":true,"intentCode":"SKIN_CONCERN"}""";
        ExpectCard(await Route(routing, patient, "Da hơi khó chịu"), "DA_LIEU");
    }

    private const string VagueMessage = "Tôi nên đi đâu?";
    private const string AmbiguousGuard = """{"topicClass":"wayfinding","allowed":true,"needsClarification":true}""";

    private static async Task EyeVisit()
    {
        await using var host = await Harness.Start();
        string token = (await host.Login(PatientId, Password)).Login.AccessToken!;
        host.Llm.GuardContent = """{"topicClass":"symptoms","allowed":true,"intentCode":"EYE_VISIT"}""";
        ExpectCard(await Route(host, token, "Tôi bị ngứa nhẹ ở mắt"), "MAT");
        const string bothEyes = "Tôi đã bị ngứa cả hai mắt";
        ExpectCard(await Route(host, token, bothEyes), "MAT");

        host.Llm.GuardContent = """{"topicClass":"symptoms","allowed":true}""";
        foreach (string message in new[] { bothEyes, bothEyes.ToUpperInvariant().Normalize(System.Text.NormalizationForm.FormD),
            "Tôi đã bị ngứa", "Toi da bi ngua ca hai mat", "Tôi đã ngứa từ hôm qua", "Ngứa da và ngứa mắt",
            "Đã bị ngứa", "Đã hơi khó chịu", "Da bi ngua ca hai mat" })
        {
            var reply = await Route(host, token, message);
            Check(reply is { GuidanceCard: null, Clarification.Question.Length: > 0 } &&
                reply.Disclaimer == PatientAssistantCopy.ClinicianDisclaimerVi, $"Uncertain anatomy for '{message}'");
        }
        foreach (string message in new[] { "Da bị ngứa", "Da bi ngua", "Tôi đã bị ngứa da", "Vùng da bị ngứa" })
            ExpectCard(await Route(host, token, message), "DA_LIEU");
    }

    private static async Task AskOnce(Harness host, string token, string message = VagueMessage)
    {
        host.Llm.GuardContent = AmbiguousGuard;
        var body = await Route(host, token, message, ConversationId);
        Check(body is { GuidanceCard: null, Clarification.Question.Length: > 0, QuickActions.Count: > 0 } &&
            body.Message.Contains(body.Clarification.Question), $"Clarification expected for '{message}'");
    }

    private static async Task AmbiguousDepartments()
    {
        const string message = "Khoa Mắt hay Khoa Da liễu?";
        const string symptomsGuard = """{"topicClass":"symptoms","allowed":true,"needsClarification":true}""";
        await using (var symptoms = await Harness.Start())
        {
            string token = (await symptoms.Login(PatientId, Password)).Login.AccessToken!;
            symptoms.Llm.GuardContent = symptomsGuard;
            string[] concerns = ["Ngứa da và ngứa mắt", "Da khô và ngứa mắt", "Ho nhẹ và da khô",
                "Kích ứng da hoặc ho khan", "Mild cough or dry skin", "Ngứa ở đầu gối và da khô",
                "Da khô và ngứa ở đầu", "Ngứa ở đầu gối và ho nhẹ".Normalize(System.Text.NormalizationForm.FormD)];
            for (int i = 0; i < concerns.Length; i++)
            {
                string conversation = $"symptom-list-{i}";
                var first = await Route(symptoms, token, concerns[i], conversation);
                Check(first is { GuidanceCard: null, Clarification.Question.Length: > 0, QuickActions.Count: > 0 } &&
                    first.Disclaimer == PatientAssistantCopy.ClinicianDisclaimerVi,
                    $"One clarification for '{concerns[i]}'");
                ExpectReception(await Route(symptoms, token, concerns[i], conversation));
            }
        }
        // Keep destination controls independent of the per-IP request limit.
        await using (var symptoms = await Harness.Start())
        {
            string token = (await symptoms.Login(PatientId, Password)).Login.AccessToken!;
            symptoms.Llm.GuardContent = symptomsGuard;
            foreach (string mixed in new[] { "Ngứa da và Khoa Hồi sức", "Chụp MRI hoặc ngứa mắt",
                "Ngứa da và Khoa Sao Hỏa", "Ngứa da và Khoa Mắt", "Ngứa da và CNTT",
                "Ngứa da và Sao Hỏa ở đâu?", "Sao Hoa o dau hay ho nhe?", "Where is Mars or mild cough?" })
                ExpectReception(await Route(symptoms, token, mixed));
        }
        foreach (string classification in new[] { AmbiguousGuard, symptomsGuard })
        {
            await using var host = await Harness.Start();
            string token = (await host.Login(PatientId, Password)).Login.AccessToken!;
            host.Llm.GuardContent = classification;
            var reply = await Route(host, token, message, ConversationId);
            Check(reply is { GuidanceCard: null, Clarification.Question.Length: > 0, QuickActions.Count: 2 } &&
                reply.QuickActions.Select(action => action.Label).ToHashSet().SetEquals(
                    new[] { DepartmentCatalog.Find("MAT")!.Summary.DisplayName, DepartmentCatalog.Find("DA_LIEU")!.Summary.DisplayName }),
                $"Offer only the two permitted departments for {reply.PromptTopicClass}");
            ExpectReception(await Route(host, token, message, ConversationId));
            foreach (string mixed in new[] { "Khoa Mắt hay Khoa Hồi sức?", "Khoa Chẩn đoán hình ảnh hoặc Khoa Mắt?",
                "Khoa Mắt hay Khoa Sao Hỏa?", "Khoa Mắt hay CNTT?", "Khoa Mắt hay Quầy Tiếp nhận?" })
                ExpectReception(await Route(host, token, mixed));
        }
    }

    private static readonly string[] RestrictedDestinations =
    [
        "Khoa Hồi sức ở đâu?", "Khoa Chẩn đoán hình ảnh ở đâu?", "Chưa có phiếu chỉ định chụp MRI",
        "CNTT ở đâu?", "Khoa Sao Hỏa ở đâu?", "Dịch vụ laser ở đâu?"
    ];

    private static async Task RestrictedDestination(string message)
    {
        await using var host = await Harness.Start();
        string token = (await host.Login(PatientId, Password)).Login.AccessToken!;
        host.Llm.GuardContent = AmbiguousGuard;
        ExpectReception(await Route(host, token, message));
        await AskOnce(host, token);
        ExpectReception(await Route(host, token, message, ConversationId));
    }

    private static async Task UnavailableReply()
    {
        await using var host = await Harness.Start();
        string token = (await host.Login(PatientId, Password)).Login.AccessToken!;
        await AskOnce(host, token);
        host.Llm.Unavailable = true;
        using var response = await host.Send(HttpMethod.Post, AssistantPath,
            JsonSerializer.Serialize(new { message = VagueMessage, conversationId = ConversationId }), token);
        var body = await response.Content.ReadFromJsonAsync<PatientAssistantApiResponse>();
        Check(response.StatusCode == HttpStatusCode.ServiceUnavailable && host.Llm.AnswerCalls == 0 &&
            host.Llm.ClassificationCalls == 2 &&
            body is { Success: false, GuardVerdict: PatientAssistantVerdicts.NotEvaluated, Clarification: null,
                QuickActions: null, GuidanceCard: null, ResponseId: null },
            "Unavailable classification returns 503 without resolving the question");
        host.Llm.Unavailable = false;
        ExpectReception(await Route(host, token, VagueMessage, ConversationId));
    }

    private static async Task OverlappingReplies(bool olderFirst)
    {
        await using var host = await Harness.Start();
        string token = (await host.Login(PatientId, Password)).Login.AccessToken!;
        await AskOnce(host, token);
        var timeout = TimeSpan.FromSeconds(5);
        var older = host.Llm.PauseNextGuard();
        var first = Route(host, token, VagueMessage, ConversationId);
        try
        {
            await older.Entered.Task.WaitAsync(timeout);
            var newer = host.Llm.PauseNextGuard();
            // Enter the service directly so the second turn is queued before releasing the first.
            var service = host.App.Services.GetRequiredService<PatientAssistantService>();
            var session = host.App.Services.GetRequiredService<PatientSessionStore>().Find(token);
            var second = service.ProcessAsync(Guid.NewGuid(), PatientId, VagueMessage, ConversationId,
                new PatientAssistantAuditState(), CancellationToken.None, session);
            try
            {
                Check(session != null && !second.IsCompleted && !newer.Entered.Task.IsCompleted,
                    "The second turn waits behind the first classification");
                if (!olderFirst) newer.Resume.TrySetResult();
                older.Resume.TrySetResult();
                await newer.Entered.Task.WaitAsync(timeout);
                newer.Resume.TrySetResult();
                var early = await first.WaitAsync(timeout);
                var late = await second.WaitAsync(timeout);
                Check(early.RequestId != late.RequestId && host.Llm.ClassificationCalls == 3,
                    "Both overlapping replies were independently classified");
                ExpectReception(early);
                Check(late is { HttpStatus: 200, GuidanceCard: null, Clarification: null, QuickActions: null }
                    && late.Message == early.Message && host.Llm.AnswerCalls == 0,
                    "The queued reply also goes to reception without a new question");
            }
            finally { newer.Resume.TrySetResult(); }
        }
        finally { older.Resume.TrySetResult(); }
    }

    private static async Task ExpiredConversation()
    {
        await using var host = await Harness.Start();
        var login = (await host.Login(PatientId, Password)).Login;
        string token = login.AccessToken!;
        // Keep the pending question younger than the conversation TTL when its session expires.
        host.Clock.Advance(login.ExpiresAt!.Value - host.Clock.GetUtcNow() - TimeSpan.FromMinutes(1));
        await AskOnce(host, token);
        host.Clock.Advance(TimeSpan.FromMinutes(2));
        using var expired = await host.Send(HttpMethod.Post, AssistantPath,
            JsonSerializer.Serialize(new { message = VagueMessage, conversationId = ConversationId }), token);
        Check(expired.StatusCode == HttpStatusCode.Unauthorized && host.Llm.ClassificationCalls == 1 &&
            host.Llm.AnswerCalls == 0,
            "Expired session cannot submit another reply");
        string fresh = (await host.Login(PatientId, Password)).Login.AccessToken!;
        await AskOnce(host, fresh);
        ExpectReception(await Route(host, fresh, VagueMessage, ConversationId));
    }

    private static async Task ClarificationLifecycle()
    {
        const string vague = "Tôi nên đi đâu?";
        const string ambiguousGuard = """{"topicClass":"wayfinding","allowed":true,"needsClarification":true}""";
        await using var host = await Harness.Start();
        string patient = (await host.Login(PatientId, Password)).Login.AccessToken!;
        string other = (await host.Login("BN-202602", Password)).Login.AccessToken!;

        async Task<PatientAssistantApiResponse> Ask(string token, string id)
        {
            host.Llm.GuardContent = ambiguousGuard;
            return await Route(host, token, vague, id);
        }

        async Task<PatientAssistantApiResponse> ExpectQuestion(string token, string id)
        {
            var body = await Ask(token, id);
            Check(body is { GuidanceCard: null, Clarification.Question.Length: > 0, QuickActions.Count: > 0 } &&
                body.Message.Contains(body.Clarification.Question) &&
                body.QuickActions.All(a => !string.IsNullOrWhiteSpace(a.Label) && !string.IsNullOrWhiteSpace(a.Message)),
                $"Fresh clarification and usable actions in {id}");
            return body;
        }

        var question = await ExpectQuestion(patient, "reply");
        var action = question.QuickActions!.Single(a => a.Label.Contains("Da liễu"));
        host.Llm.GuardContent = WayfindingGuard;
        ExpectCard(await Route(host, patient, action.Message, "reply"), "DA_LIEU");
        await ExpectQuestion(patient, "reply");
        await ExpectQuestion(patient, "new-conversation");

        await ExpectQuestion(patient, "topic");
        host.Llm.GuardContent = QaGuard;
        using (var qa = await host.Send(HttpMethod.Post, "/api/patient-assistant",
            JsonSerializer.Serialize(new { message = "Hồ sơ của tôi", conversationId = "topic" }), patient))
        {
            var result = await qa.Content.ReadFromJsonAsync<PatientAssistantApiResponse>();
            Check(qa.StatusCode == HttpStatusCode.OK && result is { ResponseId: not null, Clarification: null } &&
                host.Llm.Answers.Last().PriorTurns.Count == 0, "QA changes topic without carrying pending directions");
        }
        await ExpectQuestion(patient, "topic");

        await ExpectQuestion(patient, "logout");
        using (var logout = await host.Send(HttpMethod.Post, "/api/patient/auth/logout", "{}", patient))
            Check(logout.StatusCode == HttpStatusCode.OK, "Logout succeeds with a pending clarification");
        patient = (await host.Login(PatientId, Password)).Login.AccessToken!;
        await ExpectQuestion(patient, "logout");

        await ExpectQuestion(patient, "ttl");
        host.Clock.Advance(TimeSpan.FromMinutes(31));
        await ExpectQuestion(patient, "ttl");

        await ExpectQuestion(patient, ConversationId);
        await ExpectQuestion(other, ConversationId);
        var second = await Ask(patient, ConversationId);
        var otherSecond = await Ask(other, ConversationId);

        const string path = "/api/patient-assistant/conversations/clear";
        await ExpectQuestion(patient, "clear");
        using var anonymous = await host.Send(HttpMethod.Delete, path, null);
        using var deleted = await host.Send(HttpMethod.Delete, path, null, patient);
        await ExpectQuestion(patient, "clear");

        // Report independent endpoint and fallback failures together.
        var failures = new List<string>();
        void Verify(Action check)
        {
            try { check(); }
            catch (InvalidOperationException ex) { failures.Add(ex.Message); }
        }
        Verify(() => Check(anonymous.StatusCode == HttpStatusCode.Unauthorized,
            $"Anonymous conversation deletion expects 401, received {(int)anonymous.StatusCode}"));
        Verify(() => Check(deleted.StatusCode == HttpStatusCode.NoContent,
            $"Authenticated conversation deletion expects 204, received {(int)deleted.StatusCode}"));
        Verify(() => ExpectReception(second));
        Verify(() => ExpectReception(otherSecond));
        if (failures.Count > 0) throw new InvalidOperationException(string.Join(Environment.NewLine, failures));
    }
}
