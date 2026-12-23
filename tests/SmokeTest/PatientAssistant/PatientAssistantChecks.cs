using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using HospitalUsers.Services;
using HospitalApi;
using HospitalUsers.Data;
using HospitalUsers.Models;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Configuration;

internal static partial class PatientAssistantChecks
{
    private const string PatientId = "BN-202601";
    private const string Password = "BenhNhan@2026";
    private const string ConversationId = "shared-conversation";
    private const string QaGuard = """{"topicClass":"qa","allowed":true}""";

    private const string AssistantPath = "/api/patient-assistant";

    public static async Task Run()
    {
        var failures = new List<Exception>();
        int total = 0;
        async Task RunCase(string label, Func<Task> test)
        {
            total++;
            try { await test(); }
            catch (Exception ex)
            {
                Console.Error.WriteLine($"FAIL: {label}: {ex.Message}");
                failures.Add(new InvalidOperationException(label, ex));
            }
        }

        Func<Task>[] suites =
        [
            FeatureFlagOff, PatientLoginProfileConsentAndLogout, TokenIsolation, StrictRequestValidation,
            RedFlagEscalationAndDiacriticSafety, GuardRefusalAndFailClosed, ServiceRejectsInvalidAnswerIds,
            AllowedClassesAndConversationIsolation, AssistantResourceIdPrivacyAndHistoricalProjection,
            MemoryAuditOutcomesAndEviction, AuditStoreSyntheticCases, AdminAuditMalformedSqlRows,
            AdminAuditAuthorization, SessionAndRouteAudit, AdminAuditQueryValidation, ReceiptServiceLoopback, AuditFailClosed,
            MissingMistralKeyAndUpstreamFailures, DecisionAuditRejected, AdminAuditSqlCandidateSelection,
            DecisionOutcomeOnAnswerFault, RateLimit, ClientLoopback, ClientFallbackOnNotFound,
            DepartmentChecks, ClarificationLifecycle
        ];
        foreach (var suite in suites) await RunCase(suite.Method.Name, suite);
        foreach (bool clinical in new[] { false, true })
            await RunCase($"AuditEvidence clinical={clinical}", () => AuditEvidence(clinical));

        foreach (string message in new[] { "major trauma", "chấn thương nặng",
            "sudden severe abdominal pain", "đau bụng dữ dội đột ngột",
            "Có cần gọi 115 không? Đau bụng dữ dội đột ngột", "Có cần gọi 115 không? Đau ngực",
            "Có cần cấp cứu không? Đau ngực dữ dội", "Có cần gọi 115 không\r\nĐau ngực",
            "Không, đau-ngực", "Không! Ngất", "No. Chest pain", "No\nsevere abdominal pain",
            "No; chest...pain", "No chest pain. Chest pain", "No signs of: stroke",
            "Không bị？Đau ngực", "No — severe chest pain", "Không - đau ngực" })
            await RunCase(message, () => OfflineEmergency(message));
        foreach (string message in new[] { "Tôi không đau ngực.", "Không bị ngất", "Không có đau bụng dữ dội",
            "No chest pain", "No sudden severe abdominal pain", "I don’t have chest pain", "No signs of stroke" })
            await RunCase(message, () =>
            {
                Check(!PatientAssistantGuard.IsEmergencyRedFlag(message), "Same-clause denial should suppress the symptom");
                return Task.CompletedTask;
            });
        foreach (string topic in new[] { "emergency", "qa" })
        foreach (string? value in new string?[] { null, "\"true\"", "null", "1", "[]", "{}" })
            await RunCase($"Guard {topic} allowed={value ?? "missing"}",
                () => MalformedAllowed(topic, value == null ? "" : $",\"allowed\":{value}"));
        await RunCase(nameof(FreeTextResponseId), FreeTextResponseId);
        await RunCase(nameof(EyeVisit), EyeVisit);
        await RunCase(nameof(AmbiguousDepartments), AmbiguousDepartments);
        foreach (string destination in RestrictedDestinations)
            await RunCase($"Restricted {destination}", () => RestrictedDestination(destination));
        await RunCase(nameof(UnavailableReply), UnavailableReply);
        foreach (bool olderFirst in new[] { false, true })
            await RunCase($"OverlappingReplies olderFirst={olderFirst}", () => OverlappingReplies(olderFirst));
        await RunCase(nameof(LogoutDuringGuard), LogoutDuringGuard);
        await RunCase(nameof(ExpiredConversation), ExpiredConversation);
        Console.WriteLine($"Patient assistant cases: {total - failures.Count} passed, {failures.Count} failed.");
        if (failures.Count > 0) throw new AggregateException("Patient assistant regressions", failures);
        Console.WriteLine("All patient assistant smoke checks passed.");
    }

    private static async Task OfflineEmergency(string message)
    {
        await using var host = await Harness.Start();
        host.Llm.Unavailable = true;
        string token = (await host.Login(PatientId, Password)).Login.AccessToken!;
        using var response = await host.Send(HttpMethod.Post, AssistantPath, JsonSerializer.Serialize(new { message }), token);
        var body = await response.Content.ReadFromJsonAsync<PatientAssistantApiResponse>();
        Check(response.StatusCode == HttpStatusCode.OK && IsEmergencyResponse(body) &&
            host.Llm.ClassificationCalls == 0 && host.Llm.AnswerCalls == 0,
            $"Offline escalation for {message} requires zero calls (HTTP {(int)response.StatusCode}, guards {host.Llm.ClassificationCalls})");
    }

    private static bool IsEmergencyResponse(PatientAssistantApiResponse? body) =>
        body is { Success: true, IsEmergency: true, GuardVerdict: PatientAssistantVerdicts.EmergencyEscalated,
            PromptTopicClass: PatientAssistantPromptTopics.Emergency, ResponseId: null, GuidanceCard: null,
            QuickActions: null, Clarification: null, Disclaimer.Length: > 0 } &&
        body.Message.Contains("115") && body.Message.Contains("Khoa Cấp cứu");

    private static async Task MalformedAllowed(string topic, string suffix)
    {
        await using var host = await Harness.Start();
        string token = (await host.Login(PatientId, Password)).Login.AccessToken!;
        host.Llm.GuardContent = $$"""{"topicClass":"{{topic}}"{{suffix}}}""";
        using var response = await host.Send(HttpMethod.Post, AssistantPath, """{"message":"Xin hỗ trợ"}""", token);
        var body = await response.Content.ReadFromJsonAsync<PatientAssistantApiResponse>();
        Check(response.StatusCode == HttpStatusCode.OK && host.Llm.ClassificationCalls == 1 && host.Llm.AnswerCalls == 0 &&
            (topic == "emergency" ? IsEmergencyResponse(body) :
                body is { IsEmergency: false, GuardVerdict: PatientAssistantVerdicts.Refused,
                    PromptTopicClass: PatientAssistantPromptTopics.OffTopic, ResponseId: null,
                    GuidanceCard: null, QuickActions: null, Clarification: null }),
            $"Guard {topic} with malformed or missing allowed escalates only emergencies");
    }

    private static async Task FreeTextResponseId()
    {
        const string marker = "synthetic patient free text";
        await using var host = await Harness.Start(audit: true);
        string token = (await host.Login(PatientId, Password)).Login.AccessToken!;
        host.Llm.GuardContent = QaGuard;
        host.Llm.UseAnswerResponseIdOverride = true;
        host.Llm.AnswerResponseIdOverride = marker;
        using var response = await host.Send(HttpMethod.Post, AssistantPath, """{"message":"Hồ sơ của tôi"}""", token);
        var body = await response.Content.ReadFromJsonAsync<PatientAssistantApiResponse>();
        var events = await host.AwaitAuditEvents(body!.RequestId);
        Check(events.All(e => !e.EventJson.Contains(marker) && string.IsNullOrEmpty(Field(e, "responseId"))),
            "Free text provider ID is absent from audit");
        Check(host.Llm.AnswerCalls == 1 && events.Length == 2 &&
            events.Select(EventType).Order().SequenceEqual(new[] { "decision", "outcome" }) &&
            events.All(IsValidEvidence) && Field(events.Single(e => EventType(e) == "outcome"), "httpStatus") == "503" &&
            response.StatusCode == HttpStatusCode.ServiceUnavailable && !body.Success && body.ResponseId == null &&
            !body.Message.Contains(marker), "Free text provider ID is rejected and absent from both audit events");
    }

    private static async Task LogoutDuringGuard()
    {
        await using var host = await Harness.Start(audit: true);
        string token = (await host.Login(PatientId, Password)).Login.AccessToken!;
        string name = (await host.Profile(token)).FullName;
        host.Llm.GuardContent = QaGuard;
        var pause = host.Llm.PauseNextGuard();
        var pending = host.Send(HttpMethod.Post, AssistantPath, """{"message":"Hồ sơ của tôi"}""", token);
        try
        {
            await pause.Entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
            using var logout = await host.Send(HttpMethod.Post, "/api/patient/auth/logout", "{}", token);
            Check(logout.StatusCode == HttpStatusCode.OK, "Logout completes during QA classification");
        }
        finally { pause.Resume.TrySetResult(); }

        using var response = await pending.WaitAsync(TimeSpan.FromSeconds(5));
        bool ContainsProfile(string json)
        {
            using var document = JsonDocument.Parse(json);
            return Inspect(document.RootElement);
            bool Inspect(JsonElement value) => value.ValueKind switch
            {
                JsonValueKind.Object => value.EnumerateObject().Any(p => Inspect(p.Value)),
                JsonValueKind.Array => value.EnumerateArray().Any(Inspect),
                JsonValueKind.String => value.GetString()!.Contains(PatientId) || value.GetString()!.Contains(name),
                _ => false
            };
        }
        string payload = await response.Content.ReadAsStringAsync();
        var body = await response.Content.ReadFromJsonAsync<PatientAssistantApiResponse>();
        var events = await host.AwaitAuditEvents(body!.RequestId);
        Check(response.StatusCode == HttpStatusCode.Unauthorized && !body.Success && body.ResponseId == null &&
            !ContainsProfile(payload) && !body.Message.Contains(host.Llm.AnswerContent) &&
            host.Llm.AnswerCalls == 0 && host.Llm.Answers.IsEmpty && host.Llm.GuardInputs.Single() ==
                PatientAssistantGuard.WrapGuardUserMessage("Hồ sơ của tôi") &&
            events.Length == 2 && events.Count(e => EventType(e) == "decision") == 1 &&
            events.All(e => IsValidEvidence(e) && !ContainsProfile(e.EventJson) && string.IsNullOrEmpty(Field(e, "responseId"))) &&
            Field(events.Single(e => EventType(e) == "outcome"), "httpStatus") == "401",
            $"Logout during guard requires audited 401 without profile or answer dispatch (HTTP {(int)response.StatusCode}, answers {host.Llm.AnswerCalls})");
    }

    private static async Task FeatureFlagOff()
    {
        foreach (bool explicitlyDisabled in new[] { false, true })
        {
            await using var host = await Harness.Start(enabled: explicitlyDisabled ? false : null);
            foreach (var (method, path, body) in new[]
            {
                (HttpMethod.Post, "/api/patient/auth/login", """{"identifier":"BN-202601","password":"BenhNhan@2026"}"""),
                (HttpMethod.Post, "/api/patient/auth/logout", "{}"),
                (HttpMethod.Get, "/api/patient/me", (string?)null),
                (HttpMethod.Put, "/api/patient/me/consents/CONSENT-CSI-01", """{"granted":true}"""),
                (HttpMethod.Post, "/api/patient-assistant", """{"message":"hello"}""")
            })
            {
                using var response = await host.Send(method, path, body);
                Check(response.StatusCode == HttpStatusCode.NotFound,
                    $"Patient routes are hidden when assistant flag is {(explicitlyDisabled ? "false" : "omitted")}: {method} {path}");
            }
        }
    }

    private static async Task PatientLoginProfileConsentAndLogout()
    {
        await using var host = await Harness.Start();
        foreach (string alias in new[] { PatientId, "0912345678", "minhchau.patient@hospital-demo.vn", "minhchau.patient@gmail.com" })
        {
            var (response, login) = await host.Login(alias, Password);
            using (response)
                Check(response.StatusCode == HttpStatusCode.OK && login.Success && login.Patient?.PatientId == PatientId,
                    $"Patient login accepts {alias}");
            if (alias == PatientId) host.PatientToken = login.AccessToken;
        }
        foreach (string alias in new[] { "0987654321", "quocbao.patient@hospital-demo.vn" })
        {
            var (response, login) = await host.Login(alias, Password);
            using (response)
                Check(response.StatusCode == HttpStatusCode.OK && login.Success && login.Patient?.PatientId == "BN-202602",
                    $"BN-202602 login accepts {alias}");
        }

        using (var bad = await host.Send(HttpMethod.Post, "/api/patient/auth/login",
            """{"identifier":"BN-202602","password":"Wrong@2026"}"""))
            Check(bad.StatusCode == HttpStatusCode.Unauthorized, "Wrong patient credentials return 401");
        using (var invalid = await host.Send(HttpMethod.Post, "/api/patient/auth/login",
            """{"identifier":"bad","password":"x"}"""))
        {
            var body = await invalid.Content.ReadFromJsonAsync<PatientLoginResponse>();
            Check(invalid.StatusCode == HttpStatusCode.BadRequest && body?.Errors is { Count: >= 2 },
                "Invalid patient login fields return 400 with field errors");
        }

        await using var lockHost = await Harness.Start();
        string[] aliases = [PatientId, "0912345678", "minhchau.patient@hospital-demo.vn",
            "minhchau.patient@gmail.com", PatientId];
        for (int attempt = 0; attempt < aliases.Length; attempt++)
        {
            using var failed = await lockHost.Send(HttpMethod.Post, "/api/patient/auth/login",
                JsonSerializer.Serialize(new { identifier = aliases[attempt], password = "Wrong@2026" }));
            var body = await failed.Content.ReadFromJsonAsync<PatientLoginResponse>();
            if (attempt < 4)
            {
                Check(failed.StatusCode == HttpStatusCode.Unauthorized && body?.BlockedUntil is null,
                    $"Wrong patient password attempt {attempt + 1} returns 401 without a lockout");
                continue;
            }
            Check(failed.StatusCode == HttpStatusCode.TooManyRequests && body?.BlockedUntil is { } blockedUntil &&
                blockedUntil >= lockHost.Clock.GetUtcNow().AddMinutes(4) &&
                blockedUntil <= lockHost.Clock.GetUtcNow().AddMinutes(5).AddSeconds(1),
                "Fifth wrong patient password attempt returns 429 with a five-minute BlockedUntil");
        }
        using (var rotated = await lockHost.Send(HttpMethod.Post, "/api/patient/auth/login",
            """{"identifier":"minhchau.patient@gmail.com","password":"Wrong@2026"}"""))
        {
            var blocked = await rotated.Content.ReadFromJsonAsync<PatientLoginResponse>();
            Check(rotated.StatusCode == HttpStatusCode.TooManyRequests && blocked?.BlockedUntil is not null,
                "Rotating to the legacy email alias cannot bypass the patient lockout");
        }

        using (var profileResponse = await host.Send(HttpMethod.Get, "/api/patient/me", token: host.PatientToken))
        {
            var profile = (await profileResponse.Content.ReadFromJsonAsync<PatientProfileResponse>())?.Patient;
            Check(profileResponse.StatusCode == HttpStatusCode.OK && profile?.PatientId == PatientId &&
                profile.FullName == "Trần Thị Minh Châu" && profile.Identifiers.Any(x => x.Value == PatientId),
                "Authenticated patient receives their FHIR profile");
        }

        var before = await host.Profile(host.PatientToken!);
        bool originalConsent = before.Consents.Single(x => x.ConsentId == "CONSENT-CSI-01").Granted;
        using (var updated = await host.Send(HttpMethod.Put, "/api/patient/me/consents/CONSENT-CSI-01",
            JsonSerializer.Serialize(new { granted = !originalConsent }), host.PatientToken))
        {
            var profile = (await updated.Content.ReadFromJsonAsync<PatientProfileResponse>())?.Patient;
            Check(updated.StatusCode == HttpStatusCode.OK &&
                profile?.Consents.Single(x => x.ConsentId == "CONSENT-CSI-01").Granted == !originalConsent &&
                profile.AccessHistory.First().ActorRole == "Bệnh nhân (Tự cập nhật)",
                "Consent update toggles the setting and prepends access history");
        }
        using (var unknown = await host.Send(HttpMethod.Put, "/api/patient/me/consents/CONSENT-UNKNOWN",
            """{"granted":true}""", host.PatientToken))
            Check(unknown.StatusCode == HttpStatusCode.NotFound, "Unknown consent ID returns 404");
        using (var invalidBody = await host.Send(HttpMethod.Put, "/api/patient/me/consents/CONSENT-CSI-01",
            """{"granted":"yes"}""", host.PatientToken))
            Check(invalidBody.StatusCode == HttpStatusCode.BadRequest, "Invalid consent body returns 400");

        using (var logout = await host.Send(HttpMethod.Post, "/api/patient/auth/logout", "{}", host.PatientToken))
            Check(logout.StatusCode == HttpStatusCode.OK, "Patient logout succeeds");
        using (var profile = await host.Send(HttpMethod.Get, "/api/patient/me", token: host.PatientToken))
            Check(profile.StatusCode == HttpStatusCode.Unauthorized, "Patient logout revokes profile access");
        using (var ask = await host.Send(HttpMethod.Post, "/api/patient-assistant", """{"message":"hello"}""", host.PatientToken))
            Check(ask.StatusCode == HttpStatusCode.Unauthorized, "Patient logout revokes assistant access");
    }

    private static async Task TokenIsolation()
    {
        await using var host = await Harness.Start();
        host.PatientToken = (await host.Login(PatientId, Password)).Login.AccessToken;
        string staffToken = host.CreateStaffToken();

        using (var staffProfile = await host.Send(HttpMethod.Get, "/api/me", token: host.PatientToken))
            Check(staffProfile.StatusCode == HttpStatusCode.Unauthorized, "Patient token cannot access staff profile");
        using (var patientProfile = await host.Send(HttpMethod.Get, "/api/patient/me", token: staffToken))
            Check(patientProfile.StatusCode == HttpStatusCode.Unauthorized, "Staff token cannot access patient profile");
        using (var consent = await host.Send(HttpMethod.Put, "/api/patient/me/consents/CONSENT-CSI-01",
            """{"granted":true}""", staffToken))
            Check(consent.StatusCode == HttpStatusCode.Unauthorized, "Staff token cannot update patient consent");
        using (var assistant = await host.Send(HttpMethod.Post, "/api/patient-assistant", """{"message":"hello"}""", staffToken))
            Check(assistant.StatusCode == HttpStatusCode.Unauthorized, "Staff token cannot use patient assistant");

        using (var patientLogoutWithStaff = await host.Send(HttpMethod.Post, "/api/patient/auth/logout", "{}", staffToken))
            Check(patientLogoutWithStaff.StatusCode == HttpStatusCode.OK, "Patient logout endpoint is idempotent for a staff token");
        using (var staffProfile = await host.Send(HttpMethod.Get, "/api/me", token: staffToken))
            Check(staffProfile.StatusCode == HttpStatusCode.OK, "Patient logout with staff token preserves staff session");
        using (var staffLogoutWithPatient = await host.Send(HttpMethod.Post, "/api/auth/logout", "{}", host.PatientToken))
            Check(staffLogoutWithPatient.StatusCode == HttpStatusCode.OK, "Staff logout endpoint accepts patient token without cross-revocation");
        using (var patientProfile = await host.Send(HttpMethod.Get, "/api/patient/me", token: host.PatientToken))
            Check(patientProfile.StatusCode == HttpStatusCode.OK, "Staff logout with patient token preserves patient session");

        await using var clinicalHost = await Harness.Start(clinical: true);
        string clinicalPatientToken = (await clinicalHost.Login(PatientId, Password)).Login.AccessToken!;
        using var clinicalRead = await clinicalHost.Send(HttpMethod.Get,
            "/api/clinical/records/" + Guid.NewGuid().ToString("N"), token: clinicalPatientToken);
        Check(clinicalRead.StatusCode == HttpStatusCode.Unauthorized,
            "Patient token cannot access clinical records when both features are enabled");
    }

    private static async Task StrictRequestValidation()
    {
        await using var host = await Harness.Start();
        host.PatientToken = (await host.Login(PatientId, Password)).Login.AccessToken;
        var invalidBodies = new[]
        {
            """{"message":""}""",
            """{"message":"   "}""",
            JsonSerializer.Serialize(new { message = new string('x', 1001) }),
            JsonSerializer.Serialize(new { message = "bad\u0000message" }),
            """{"message":"hello","conversationId":""}""",
            """{"message":"hello","conversationId":"bad/id"}""",
            JsonSerializer.Serialize(new { message = "hello", conversationId = new string('a', 65) }),
            """{"message":"hello","patientId":"BN-202602"}""",
            """{"message":"hello","context":{}}"""
        };
        foreach (string body in invalidBodies)
        {
            using var response = await host.Send(HttpMethod.Post, "/api/patient-assistant", body, host.PatientToken);
            Check(response.StatusCode == HttpStatusCode.BadRequest &&
                response.Headers.TryGetValues("X-Request-ID", out var ids) && Guid.TryParse(ids.Single(), out _),
                "Invalid assistant request returns 400 with X-Request-ID");
        }
    }

    private static async Task RedFlagEscalationAndDiacriticSafety()
    {
        await using var host = await Harness.Start();
        host.PatientToken = (await host.Login(PatientId, Password)).Login.AccessToken;
        foreach (string message in new[] { "Tôi bị đau ngực và khó thở", "toi bi dau nguc", "chest pain", "tôi bị ngất", "Tôi đau ngực, Khoa Da liễu ở đâu?" })
        {
            using var response = await host.Send(HttpMethod.Post, "/api/patient-assistant",
                JsonSerializer.Serialize(new { message }), host.PatientToken);
            var body = await response.Content.ReadFromJsonAsync<PatientAssistantApiResponse>();
            Check(response.StatusCode == HttpStatusCode.OK && body?.GuardVerdict == PatientAssistantVerdicts.EmergencyEscalated &&
                body.PromptTopicClass == PatientAssistantPromptTopics.Emergency && body.IsEmergency &&
                !string.IsNullOrWhiteSpace(body.Disclaimer) && body.Message.Contains("115", StringComparison.Ordinal) &&
                body.Message.Contains("Khoa Cấp cứu", StringComparison.Ordinal) && body.ResponseId is null &&
                body.GuidanceCard is null && body.Clarification is null && body.QuickActions is null,
                $"Stage A escalates red-flag message '{message}' before LLM");
        }
        Check(host.Llm.ClassificationCalls == 0 && host.Llm.AnswerCalls == 0,
            "Stage A red flags make zero LLM calls");

        foreach (string message in new[]
                 {
                     "tôi đau bụng từ từ", "nhờ tư vấn giúp tôi", "tôi bị ngạt mũi",
                     "khám tim, tai mũi họng", "mắt nhìn lờ mờ"
                 })
        {
            using var response = await host.Send(HttpMethod.Post, "/api/patient-assistant",
                JsonSerializer.Serialize(new { message }), host.PatientToken);
            var body = await response.Content.ReadFromJsonAsync<PatientAssistantApiResponse>();
            Check(response.StatusCode == HttpStatusCode.OK && body?.GuardVerdict == PatientAssistantVerdicts.Allowed &&
                !body.IsEmergency, $"Diacritic collision does not escalate '{message}'");
        }
    }

    private static async Task GuardRefusalAndFailClosed()
    {
        await using var host = await Harness.Start();
        host.PatientToken = (await host.Login(PatientId, Password)).Login.AccessToken;
        foreach (string content in new[]
                 {
                     """{"topicClass":"off_topic","allowed":false}""",
                     "not json",
                     """{"topicClass":"wayfinding","allowed":true,"departmentCode":"CNTT"}""",
                     """{"topicClass":"wayfinding","allowed":true,"departmentCode":"da_lieu"}""",
                     """{"topicClass":"wayfinding","allowed":true,"departmentCode":"UNKNOWN"}""",
                     """{"topicClass":"wayfinding","allowed":true,"intentCode":"SKIN_CONCERN"}""",
                     """{"topicClass":"symptoms","allowed":true,"departmentCode":"DA_LIEU"}""",
                     """{"topicClass":"symptoms","allowed":true,"intentCode":"UNKNOWN"}""",
                     """{"topicClass":"symptoms","allowed":true,"needsClarification":"true"}""",
                     """{"topicClass":"qa","allowed":true,"needsClarification":false}""",
                     """{"topicClass":"booking","allowed":true,"location":"invented"}""",
                     """{"topicClass":"wayfinding","allowed":true,"allowed":true}""",
                     """{"topicClass":"off_topic","allowed":true}"""
                 })
        {
            host.Llm.GuardContent = content;
            int previousAnswers = host.Llm.AnswerCalls;
            using var response = await host.Send(HttpMethod.Post, "/api/patient-assistant",
                """{"message":"please help"}""", host.PatientToken);
            var body = await response.Content.ReadFromJsonAsync<PatientAssistantApiResponse>();
            Check(response.StatusCode == HttpStatusCode.OK && body?.GuardVerdict == PatientAssistantVerdicts.Refused &&
                body.PromptTopicClass == PatientAssistantPromptTopics.OffTopic && !body.IsEmergency &&
                body.ResponseId is null && body.Message.Contains("Xin lỗi", StringComparison.Ordinal) &&
                host.Llm.AnswerCalls == previousAnswers,
                "Off-topic and malformed guard output fail closed without AnswerModel");
        }

        foreach (var emergency in new[]
        {
            """{"topicClass":"emergency","allowed":false}""",
            """{"topicClass":"emergency","allowed":false,"departmentCode":"CNTT","needsClarification":true}"""
        })
        {
            host.Llm.GuardContent = emergency;
            int answerCalls = host.Llm.AnswerCalls;
            using var response = await host.Send(HttpMethod.Post, "/api/patient-assistant",
                """{"message":"Khoa Da liễu ở đâu?"}""", host.PatientToken);
            var body = await response.Content.ReadFromJsonAsync<PatientAssistantApiResponse>();
            Check(response.StatusCode == HttpStatusCode.OK && body?.GuardVerdict == PatientAssistantVerdicts.EmergencyEscalated &&
                body.IsEmergency && body.Message.Contains("115") && body.GuidanceCard is null && body.QuickActions is null &&
                body.Clarification is null && body.ResponseId is null && host.Llm.AnswerCalls == answerCalls,
                "Guard emergency classification overrides allowed=false and routing fields without AnswerModel");
        }
    }

    private static async Task ServiceRejectsInvalidAnswerIds()
    {
        await using var host = await Harness.Start();
        host.Llm.GuardContent = QaGuard;
        string token = (await host.Login(PatientId, Password)).Login.AccessToken!;
        host.Llm.UseAnswerResponseIdOverride = true;
        foreach (string responseId in new[] { "", new string('x', 129), "bad\nid" })
        {
            host.Llm.AnswerResponseIdOverride = responseId;
            using var response = await host.Send(HttpMethod.Post, "/api/patient-assistant",
                """{"message":"What is my record?"}""", token);
            var body = await response.Content.ReadFromJsonAsync<PatientAssistantApiResponse>();
            Check(response.StatusCode == HttpStatusCode.ServiceUnavailable && body is { ResponseId: null, Disclaimer: null },
                "PatientAssistantService rejects blank, oversized, or control-character response IDs");
        }
    }

    private static async Task AllowedClassesAndConversationIsolation()
    {
        await using var host = await Harness.Start();
        string patientOne = (await host.Login(PatientId, Password)).Login.AccessToken!;
        string patientTwo = (await host.Login("BN-202602", Password)).Login.AccessToken!;

        host.Llm.GuardContent = """{"topicClass":"symptoms","allowed":true}""";
        using (var response = await host.Send(HttpMethod.Post, "/api/patient-assistant",
            """{"message":"mild cough"}""", patientOne))
        {
            var body = await response.Content.ReadFromJsonAsync<PatientAssistantApiResponse>();
            Check(response.StatusCode == HttpStatusCode.OK && body?.PromptTopicClass == PatientAssistantPromptTopics.Symptoms &&
                !string.IsNullOrWhiteSpace(body.Disclaimer) && body.ResponseId is null &&
                body.Clarification is not null && body.QuickActions is { Count: > 0 } && host.Llm.AnswerCalls == 0,
                "Ambiguous symptoms return a local clarification and clinician disclaimer without a model ID");
        }

        host.Llm.GuardContent = QaGuard;
        using (var response = await host.Send(HttpMethod.Post, "/api/patient-assistant",
            JsonSerializer.Serialize(new { message = "What is my record?", conversationId = "qa-profile" }), patientOne))
        {
            var body = await response.Content.ReadFromJsonAsync<PatientAssistantApiResponse>();
            Check(response.StatusCode == HttpStatusCode.OK && body?.ResponseId == "chatcmpl-Answer1" &&
                body.Disclaimer == PatientAssistantCopy.ClinicianDisclaimerVi, "QA returns the model ID and disclaimer");
        }
        string qaPrompt = host.Llm.Answers.Last().SystemPrompt;
        string profileJson = ExtractJsonBlock(qaPrompt, "<patient_profile_json>", "</patient_profile_json>");
        Check(profileJson.Contains("Trần Thị Minh Châu", StringComparison.Ordinal) && profileJson.Contains(PatientId, StringComparison.Ordinal) &&
            !profileJson.Contains("Lê Quốc Bảo", StringComparison.Ordinal) &&
            !profileJson.Contains("BN-202602", StringComparison.Ordinal) && !profileJson.Contains("room-204", StringComparison.Ordinal),
            "QA prompt contains only the authenticated patient's profile");

        Check(ExtractJsonBlock(qaPrompt, "<hospital_reference_json>", "</hospital_reference_json>") == "{}",
            "QA excludes booking references");
        host.Llm.GuardContent = WayfindingGuard;
        var directions = await Route(host, patientOne, "Khoa Da liễu ở đâu?", "wayfinding");
        Check(directions.GuidanceCard?.DepartmentCode == "DA_LIEU" && host.Llm.AnswerCalls == 1,
            "Directions use the catalog without an additional AnswerModel call");

        host.Llm.GuardContent = """{"topicClass":"booking","allowed":true}""";
        using (var response = await host.Send(HttpMethod.Post, "/api/patient-assistant",
            JsonSerializer.Serialize(new { message = "Đặt lịch khám thế nào?", conversationId = ConversationId }), patientOne))
        {
            var answer = host.Llm.Answers.Last();
            string referenceJson = ExtractJsonBlock(answer.SystemPrompt, "<hospital_reference_json>", "</hospital_reference_json>");
            using var reference = JsonDocument.Parse(referenceJson);
            Check(response.StatusCode == HttpStatusCode.OK && host.Llm.AnswerCalls == 2 &&
                ExtractJsonBlock(answer.SystemPrompt, "<patient_profile_json>", "</patient_profile_json>") == "{}" &&
                reference.RootElement.EnumerateObject().Select(p => p.Name).Order().SequenceEqual(
                    new[] { "bookingWalkthrough", "infoChangeWalkthrough", "metadata", "nonClinicalBoundaryNote" }) &&
                referenceJson.Contains("room-204") && !referenceJson.Contains("departmentCode"),
                "Booking alone receives walkthroughs with location references but no profile or department records");
        }

        host.Llm.GuardContent = QaGuard;
        using (var first = await host.Send(HttpMethod.Post, "/api/patient-assistant",
            JsonSerializer.Serialize(new { message = "first private turn", conversationId = ConversationId }), patientOne))
            Check(first.StatusCode == HttpStatusCode.OK && host.Llm.Answers.Last().PriorTurns.Count == 0,
                "First QA turn excludes booking history from the same conversation");
        using (var secondTurn = await host.Send(HttpMethod.Post, "/api/patient-assistant",
            JsonSerializer.Serialize(new { message = "second private turn", conversationId = ConversationId }), patientOne))
            Check(secondTurn.StatusCode == HttpStatusCode.OK, "Second same-patient conversation turn succeeds");
        Check(host.Llm.Answers.Last().PriorTurns.Count == 2 &&
            host.Llm.Answers.Last().PriorTurns.Any(turn => turn.Content.Contains("first private turn", StringComparison.Ordinal)),
            "Conversation memory restores the prior patient turn");
        using (var second = await host.Send(HttpMethod.Post, "/api/patient-assistant",
            JsonSerializer.Serialize(new { message = "other patient's turn", conversationId = ConversationId }), patientTwo))
            Check(second.StatusCode == HttpStatusCode.OK, "Second patient's same-named conversation succeeds");
        Check(host.Llm.Answers.Last().PriorTurns.Count == 0,
            "Conversation memory is isolated by patient ID and conversation ID");

        host.Clock.Advance(TimeSpan.FromMinutes(31));
        using (var expired = await host.Send(HttpMethod.Post, "/api/patient-assistant",
            JsonSerializer.Serialize(new { message = "after expiration", conversationId = ConversationId }), patientOne))
            Check(expired.StatusCode == HttpStatusCode.OK && host.Llm.Answers.Last().PriorTurns.Count == 0,
                "Conversation memory expires after its TTL");

        var service = host.App.Services.GetRequiredService<PatientAssistantService>();
        for (int i = 0; i < 513; i++)
        {
            host.Clock.Advance(TimeSpan.FromSeconds(1));
            await service.ProcessAsync(Guid.NewGuid(), PatientId, $"bounded memory {i}", $"bounded-{i}",
                new PatientAssistantAuditState(), CancellationToken.None);
        }
        await service.ProcessAsync(Guid.NewGuid(), PatientId, "oldest key should be new", "bounded-0",
            new PatientAssistantAuditState(), CancellationToken.None);
        Check(host.Llm.Answers.Last().PriorTurns.Count == 0,
            "Conversation memory evicts the oldest entry at its active-conversation cap");
    }

    private static async Task MemoryAuditOutcomesAndEviction()
    {
        var clock = new MutableClock();
        var audit = new PatientAssistantAudit(clock: clock);
        var outcomes = new[]
        {
            ("mistral_unavailable", "mistral_unavailable", 503),
            ("response_interrupted", "response_interrupted", 503),
            ("audit_decision_rejected", "audit_decision_rejected", 503),
            ("response_finished", "allowed", 200)
        };
        foreach (var (reason, guardReason, status) in outcomes)
        {
            Guid requestId = Guid.NewGuid();
            var decision = new PatientAssistantAuditContext(requestId, PatientId,
                guardReason == "allowed" ? PatientAssistantPromptTopics.Symptoms : PatientAssistantPromptTopics.Unclassified,
                guardReason == "allowed" ? PatientAssistantVerdicts.Allowed : PatientAssistantVerdicts.NotEvaluated,
                "guard", reason, guardReason == "allowed" ? "allowed" : "not_evaluated", null, status);
            Check(await audit.RecordDecisionAsync(decision, CancellationToken.None),
                $"Memory audit accepts synthetic {reason} decision");
            await audit.RecordOutcomeAsync(decision with
            {
                Stage = "response",
                Reason = reason,
                PolicyDecision = null,
                ResponseId = status == 200 ? "chatcmpl-Synthetic01" : null,
                HttpStatus = status
            }, CancellationToken.None);
        }
        var memoryRows = audit.SnapshotRows();
        Check(memoryRows.Count == 8 && memoryRows.All(row =>
            !row.EventJson.Contains(PatientId, StringComparison.Ordinal) &&
            !row.EventJson.Contains("synthetic patient message", StringComparison.Ordinal)),
            "Memory audit records all decision/outcome classes without prompt, reply, or raw patient ID");

        for (int i = 0; i < PatientAssistantAudit.MaxMemoryGroups + 1; i++)
        {
            Guid requestId = Guid.NewGuid();
            await audit.RecordDecisionAsync(new PatientAssistantAuditContext(requestId, PatientId,
                PatientAssistantPromptTopics.Unclassified, PatientAssistantVerdicts.NotEvaluated,
                "guard", "eviction_check", "not_evaluated", null, 200), CancellationToken.None);
        }
        var evicted = audit.SnapshotRows();
        Check(evicted.Count <= PatientAssistantAudit.MaxMemoryGroups * 2 &&
            evicted.Select(row => row.RequestId).Distinct().Count() <= PatientAssistantAudit.MaxMemoryGroups &&
            evicted.Select(row => row.RequestId).Distinct().Count() == PatientAssistantAudit.MaxMemoryGroups,
            "Memory audit evicts whole request groups at the 500-group limit");
    }

    private static async Task AuditStoreSyntheticCases()
    {
        await using var host = await Harness.Start(enabled: true, audit: true);
        var replay = host.App.Services.GetRequiredService<AuditReplayProof>();
        var store = new PatientAssistantAuditStore(host.App.Services.GetRequiredService<IConfiguration>(),
            new FakeAuditSqlExecutor([]), replay,
            host.App.Services.GetRequiredService<IPatientAssistantAuditSink>(),
            host.App.Services.GetRequiredService<ILogger<PatientAssistantAuditStore>>());

        Guid completeRequest = Guid.NewGuid();
        var completeDecision = AuditEventFactory.CreateAssistantDecision(
            new PatientAssistantAuditContext(completeRequest, PatientId, PatientAssistantPromptTopics.Symptoms,
                PatientAssistantVerdicts.Allowed, "guard", "allowed", "allowed", null, 200),
            DateTimeOffset.UtcNow);
        var completeOutcome = AuditEventFactory.CreateAssistantOutcome(
            new PatientAssistantAuditContext(completeRequest, PatientId, PatientAssistantPromptTopics.Symptoms,
                PatientAssistantVerdicts.Allowed, "response", "response_finished", null,
                "chatcmpl-Synthetic01", 200, "department", "DA_LIEU", 123),
            DateTimeOffset.UtcNow.AddSeconds(1));
        var completeRows = new[]
        {
            new PatientAssistantAuditEventRow(completeDecision.EventId, completeRequest, completeDecision.RecordedAtUtc,
                completeDecision.EventJson, replay.Seal(completeDecision), true),
            new PatientAssistantAuditEventRow(completeOutcome.EventId, completeRequest, completeOutcome.RecordedAtUtc,
                completeOutcome.EventJson, replay.Seal(completeOutcome), true)
        };
        var complete = store.MapEntries(completeRows, requireProof: true, 200);
        Check(complete.Count == 1 && complete[0].Paired &&
            complete[0].ReplayProofValid == true && complete[0].Severity == "INFO" &&
            complete[0].Status == "SUCCESS" &&
            complete[0].Outcome is { DepartmentCode: "DA_LIEU", ElapsedMs: 123 },
            "Synthetic SQL store maps a complete pair to INFO/SUCCESS");

        Guid decisionRequest = Guid.NewGuid();
        var onlyDecision = AuditEventFactory.CreateAssistantDecision(
            new PatientAssistantAuditContext(decisionRequest, PatientId, PatientAssistantPromptTopics.Symptoms,
                PatientAssistantVerdicts.Allowed, "guard", "allowed", "allowed", null, 200),
            DateTimeOffset.UtcNow);
        var decisionRows = new[]
        {
            new PatientAssistantAuditEventRow(onlyDecision.EventId, decisionRequest, onlyDecision.RecordedAtUtc,
                onlyDecision.EventJson, replay.Seal(onlyDecision), true)
        };
        var decisionOnly = store.MapEntries(decisionRows, requireProof: true, 200);
        Check(decisionOnly.Count == 1 && !decisionOnly[0].Paired &&
            decisionOnly[0].ReplayProofValid == true &&
            decisionOnly[0].Severity == "CRITICAL" && decisionOnly[0].Status == "FAILED",
            "Synthetic SQL store maps decision-only evidence to CRITICAL/FAILED");

        Guid invalidOutcomeRequest = Guid.NewGuid();
        var pairedDecision = AuditEventFactory.CreateAssistantDecision(
            new PatientAssistantAuditContext(invalidOutcomeRequest, PatientId, PatientAssistantPromptTopics.Symptoms,
                PatientAssistantVerdicts.Allowed, "guard", "allowed", "allowed", null, 200),
            DateTimeOffset.UtcNow);
        var invalidProofOutcome = AuditEventFactory.CreateAssistantOutcome(
            new PatientAssistantAuditContext(invalidOutcomeRequest, PatientId, PatientAssistantPromptTopics.Symptoms,
                PatientAssistantVerdicts.Allowed, "response", "sensitive-outcome-reason", null,
                "sensitive-response-id", 200),
            DateTimeOffset.UtcNow.AddSeconds(1));
        var invalidOutcomeEntries = store.MapEntries(
        [
            new PatientAssistantAuditEventRow(pairedDecision.EventId, invalidOutcomeRequest, pairedDecision.RecordedAtUtc,
                pairedDecision.EventJson, replay.Seal(pairedDecision), true),
            new PatientAssistantAuditEventRow(invalidProofOutcome.EventId, invalidOutcomeRequest, invalidProofOutcome.RecordedAtUtc,
                invalidProofOutcome.EventJson, [0x01], true)
        ], requireProof: true, 200);
        var invalidOutcomeEntry = invalidOutcomeEntries.Single();
        Check(invalidOutcomeEntry.ReplayProofValid == false && !invalidOutcomeEntry.Paired &&
            invalidOutcomeEntry.Severity == "CRITICAL" && invalidOutcomeEntry.Status == "FAILED" &&
            invalidOutcomeEntry.Decision is { EventType: "decision", ReplayProofValid: true } &&
            invalidOutcomeEntry.Outcome is
            {
                EventType: "invalid",
                ResourceId: var invalidResourceId,
                Reason: "invalid_payload",
                ReplayProofValid: false,
                ResponseId: null,
                HttpStatus: null
            } && invalidResourceId == Guid.Empty &&
            !JsonSerializer.Serialize(invalidOutcomeEntry).Contains("sensitive-", StringComparison.Ordinal),
            "Valid decision plus invalid-proof outcome is redacted CRITICAL/FAILED and not paired");

        Guid tamperedRequest = Guid.NewGuid();
        var original = AuditEventFactory.CreateAssistantDecision(
            new PatientAssistantAuditContext(tamperedRequest, PatientId, PatientAssistantPromptTopics.Symptoms,
                PatientAssistantVerdicts.Allowed, "guard", "allowed", "allowed", null, 200),
            DateTimeOffset.UtcNow);
        using var originalJson = JsonDocument.Parse(original.EventJson);
        var tamperedJson = JsonSerializer.Serialize(new
        {
            eventId = original.EventId,
            requestId = original.RequestId,
            recordedAtUtc = original.RecordedAtUtc,
            eventType = "decision",
            resourceType = "PatientAssistant",
            resourceId = Guid.Empty,
            action = "patient_assistant",
            stage = "tampered",
            reason = "tampered_payload",
            policyDecision = "allowed",
            promptTopicClass = "raw-secret",
            guardVerdict = "allowed",
            responseId = (string?)null,
            httpStatus = (int?)200
        }, JsonSerializerOptions.Web);
        var tampered = new PatientAssistantAuditEventRow(original.EventId, tamperedRequest,
            original.RecordedAtUtc, tamperedJson, replay.Seal(original), true);
        var invalid = store.MapEntries([tampered], requireProof: true, 200);
        Check(invalid.Count == 1 && invalid[0].ReplayProofValid == false &&
            invalid[0].Severity == "CRITICAL" &&
            invalid[0].Decision?.ResourceId == Guid.Empty &&
            invalid[0].Decision?.Reason == "invalid_payload",
            "Synthetic SQL tampering invalidates proof and exposes no raw/tampered payload fields");

        var defaultStore = new PatientAssistantAuditStore(host.App.Services.GetRequiredService<IConfiguration>(),
            new FakeAuditSqlExecutor([]), replay,
            host.App.Services.GetRequiredService<IPatientAssistantAuditSink>(),
            host.App.Services.GetRequiredService<ILogger<PatientAssistantAuditStore>>());
        _ = await defaultStore.GetAsync(null, PatientAssistantAuditStore.DefaultLimit, CancellationToken.None);
        Check(PatientAssistantAuditStore.DefaultLimit == 200 && PatientAssistantAuditStore.MaxLimit == 500,
            "Patient assistant audit bounds are default 200 and explicit maximum 500");
    }

    private static async Task AdminAuditMalformedSqlRows()
    {
        var sql = new FakeAuditSqlExecutor([]);
        await using var host = await Harness.Start(audit: true, auditSql: sql);
        var replay = host.App.Services.GetRequiredService<AuditReplayProof>();
        DateTimeOffset recordedAt = DateTimeOffset.UtcNow;

        Guid badGuidRequest = Guid.NewGuid();
        Guid badGuidEvent = Guid.NewGuid();
        string badGuidJson = JsonSerializer.Serialize(new
        {
            eventId = 123,
            requestId = badGuidRequest,
            recordedAtUtc = recordedAt,
            eventType = "decision",
            resourceType = "PatientAssistant",
            resourceId = Guid.NewGuid(),
            action = "patient_assistant",
            stage = "guard",
            reason = "sensitive-guid-row",
            policyDecision = "allowed",
            promptTopicClass = PatientAssistantPromptTopics.Symptoms,
            guardVerdict = PatientAssistantVerdicts.Allowed,
            responseId = (string?)null,
            httpStatus = 200
        }, JsonSerializerOptions.Web);
        var badGuidSubmission = new EvidenceSubmission(badGuidEvent, badGuidRequest, recordedAt, badGuidJson);

        Guid badTimestampRequest = Guid.NewGuid();
        Guid badTimestampEvent = Guid.NewGuid();
        string badTimestampJson = JsonSerializer.Serialize(new
        {
            eventId = badTimestampEvent,
            requestId = badTimestampRequest,
            recordedAtUtc = 123,
            eventType = "outcome",
            resourceType = "PatientAssistant",
            resourceId = Guid.NewGuid(),
            action = "patient_assistant",
            stage = "response",
            reason = "sensitive-timestamp-row",
            policyDecision = (string?)null,
            promptTopicClass = PatientAssistantPromptTopics.Symptoms,
            guardVerdict = PatientAssistantVerdicts.Allowed,
            responseId = "sensitive-response-id",
            httpStatus = 200
        }, JsonSerializerOptions.Web);
        var badTimestampSubmission = new EvidenceSubmission(badTimestampEvent, badTimestampRequest, recordedAt, badTimestampJson);

        Guid validRequest = Guid.NewGuid();
        var validDecision = AuditEventFactory.CreateAssistantDecision(
            new PatientAssistantAuditContext(validRequest, PatientId, PatientAssistantPromptTopics.Symptoms,
                PatientAssistantVerdicts.Allowed, "guard", "allowed", "allowed", null, 200),
            recordedAt);
        var validOutcome = AuditEventFactory.CreateAssistantOutcome(
            new PatientAssistantAuditContext(validRequest, PatientId, PatientAssistantPromptTopics.Symptoms,
                PatientAssistantVerdicts.Allowed, "response", "response_finished", null, "valid-response", 200),
            recordedAt.AddSeconds(1));
        sql.Rows =
        [
            new PatientAssistantAuditEventRow(badGuidEvent, badGuidRequest, recordedAt, badGuidJson,
                replay.Seal(badGuidSubmission), true),
            new PatientAssistantAuditEventRow(badTimestampEvent, badTimestampRequest, recordedAt, badTimestampJson,
                replay.Seal(badTimestampSubmission), true),
            new PatientAssistantAuditEventRow(validDecision.EventId, validRequest, validDecision.RecordedAtUtc,
                validDecision.EventJson, replay.Seal(validDecision), true),
            new PatientAssistantAuditEventRow(validOutcome.EventId, validRequest, validOutcome.RecordedAtUtc,
                validOutcome.EventJson, replay.Seal(validOutcome), true)
        ];

        using var response = await host.Send(HttpMethod.Get, "/api/admin/patient-assistant/audit",
            token: host.CreateStaffToken());
        var body = await response.Content.ReadFromJsonAsync<PatientAssistantAdminAuditResponse>();
        Check(response.StatusCode == HttpStatusCode.OK && body?.StorageMode == PatientAssistantAuditStore.SqlMode &&
            body.Entries.Count == 3,
            "Historical SQL audit returns 200 with malformed rows alongside a valid request group");
        if (body is null) throw new InvalidOperationException("Historical SQL audit response was empty.");
        string responseJson = JsonSerializer.Serialize(body);
        var badGuidEntry = body.Entries.Single(entry => entry.RequestId == badGuidRequest);
        var badTimestampEntry = body.Entries.Single(entry => entry.RequestId == badTimestampRequest);
        var validEntry = body.Entries.Single(entry => entry.RequestId == validRequest);
        Check(new[] { badGuidEntry, badTimestampEntry }.All(entry =>
            !entry.Paired && entry.ReplayProofValid == false &&
            entry.Severity == "CRITICAL" && entry.Status == "FAILED") &&
            badGuidEntry.Decision is
            {
                EventType: "invalid",
                ResourceId: var badGuidResourceId,
                Reason: "invalid_payload"
            } && badGuidResourceId == Guid.Empty &&
            badTimestampEntry.Outcome is
            {
                EventType: "invalid",
                ResourceId: var badTimestampResourceId,
                Reason: "invalid_payload"
            } && badTimestampResourceId == Guid.Empty &&
            !responseJson.Contains("sensitive-", StringComparison.Ordinal),
            "Malformed SQL GUID and timestamp rows are redacted as CRITICAL/FAILED without hiding each other");
        Check(validEntry.Paired && validEntry.ReplayProofValid == true &&
            validEntry.Severity == "INFO" && validEntry.Status == "SUCCESS" &&
            validEntry.ResourceId == AuditEventFactory.AssistantResourceId(validRequest) &&
            validEntry.Decision?.ResourceId == validEntry.ResourceId &&
            validEntry.Outcome?.ResourceId == validEntry.ResourceId &&
            !responseJson.Contains(PatientId, StringComparison.Ordinal),
            "Valid SQL sibling remains visible with request-hashed resource IDs and no patient ID");
    }

    private static async Task AdminAuditSqlCandidateSelection()
    {
        var sql = new FakeAuditSqlExecutor([]);
        await using var host = await Harness.Start(enabled: true, audit: true, auditSql: sql);
        var replay = host.App.Services.GetRequiredService<AuditReplayProof>();
        var rows = new List<PatientAssistantAuditEventRow>();
        var tamperedRequests = new Dictionary<string, Guid>();

        foreach (var (field, replacement) in new[]
        {
            ("resourceType", "ClinicalRecord"),
            ("eventType", "login"),
            ("action", "clinical_access")
        })
        {
            Guid requestId = Guid.NewGuid();
            var item = AuditEventFactory.CreateAssistantDecision(
                new PatientAssistantAuditContext(requestId, PatientId, PatientAssistantPromptTopics.Symptoms,
                    PatientAssistantVerdicts.Allowed, "guard", "synthetic-secret-" + field, "allowed", null, 200),
                DateTimeOffset.UtcNow);
            rows.Add(new PatientAssistantAuditEventRow(item.EventId, requestId, item.RecordedAtUtc,
                ReplaceJsonString(item.EventJson, field, replacement), replay.Seal(item), true));
            tamperedRequests.Add(field, requestId);
        }

        Guid validRequest = Guid.NewGuid();
        var validDecision = AuditEventFactory.CreateAssistantDecision(
            new PatientAssistantAuditContext(validRequest, PatientId, PatientAssistantPromptTopics.Symptoms,
                PatientAssistantVerdicts.Allowed, "guard", "allowed", "allowed", null, 200),
            DateTimeOffset.UtcNow);
        var validOutcome = AuditEventFactory.CreateAssistantOutcome(
            new PatientAssistantAuditContext(validRequest, PatientId, PatientAssistantPromptTopics.Symptoms,
                PatientAssistantVerdicts.Allowed, "response", "response_finished", null, "valid-response", 200),
            DateTimeOffset.UtcNow.AddSeconds(1));
        rows.Add(new PatientAssistantAuditEventRow(validDecision.EventId, validRequest, validDecision.RecordedAtUtc,
            validDecision.EventJson, replay.Seal(validDecision), true));
        rows.Add(new PatientAssistantAuditEventRow(validOutcome.EventId, validRequest, validOutcome.RecordedAtUtc,
            validOutcome.EventJson, replay.Seal(validOutcome), true));

        var unrelatedRequests = new Dictionary<string, Guid>();
        foreach (var (name, resourceType, eventType, action) in new[]
        {
            ("login", "User", "login", "login"),
            ("flood", "RateLimit", "rate_limit", "flood"),
            ("clinical", "ClinicalRecord", "access", "clinical_access")
        })
        {
            Guid requestId = Guid.NewGuid();
            var item = AuditEventFactory.CreateAssistantDecision(
                new PatientAssistantAuditContext(requestId, PatientId, PatientAssistantPromptTopics.Unclassified,
                    PatientAssistantVerdicts.NotEvaluated, "guard", "unrelated", "not_evaluated", null, 200),
                DateTimeOffset.UtcNow);
            string json = ReplaceJsonString(item.EventJson, "resourceType", resourceType);
            json = ReplaceJsonString(json, "eventType", eventType);
            json = ReplaceJsonString(json, "action", action);
            rows.Add(new PatientAssistantAuditEventRow(item.EventId, requestId, item.RecordedAtUtc,
                json, replay.Seal(item), true));
            unrelatedRequests.Add(name, requestId);
        }

        sql.Rows = rows.ToArray();
        using var response = await host.Send(HttpMethod.Get, "/api/admin/patient-assistant/audit",
            token: host.CreateStaffToken());
        var body = await response.Content.ReadFromJsonAsync<PatientAssistantAdminAuditResponse>();
        var candidateEntries = body?.Entries.ToDictionary(entry => entry.RequestId)
            ?? throw new InvalidOperationException("Synthetic SQL candidate response was empty.");
        string responseJson = JsonSerializer.Serialize(body);
        bool badEventsRedacted = tamperedRequests.Values.All(requestId =>
        {
            var entry = candidateEntries[requestId];
            return entry.ReplayProofValid == false && !entry.Paired &&
                entry.Severity == "CRITICAL" && entry.Status == "FAILED" &&
                entry.ResourceId is null && entry.ResponseId is null &&
                (entry.Decision is null ||
                 entry.Decision is { EventType: "invalid", ResourceId: var id } && id == Guid.Empty);
        }) && !responseJson.Contains("synthetic-secret-", StringComparison.Ordinal);
        bool querySelectsBothDiscriminators =
            HasAssistantSqlCandidatePredicate(sql.LastCommandText);
        bool selectedRowsPreserved = response.StatusCode == HttpStatusCode.OK &&
            candidateEntries.Count == 4 &&
            tamperedRequests.Values.All(candidateEntries.ContainsKey) &&
            unrelatedRequests.Values.All(requestId => !candidateEntries.ContainsKey(requestId)) &&
            candidateEntries[validRequest] is
            {
                Paired: true,
                ReplayProofValid: true,
                Severity: "INFO",
                Status: "SUCCESS",
                Decision: { ReplayProofValid: true },
                Outcome: { ReplayProofValid: true }
            };
        Check(selectedRowsPreserved,
            "Synthetic SQL candidate mapping excludes unrelated rows and retains the valid decision/outcome sibling");
        Check(badEventsRedacted,
            "Tampered SQL candidates remain redacted CRITICAL/FAILED with invalid replay proof");
        Check(querySelectsBothDiscriminators,
            "SQL candidate query uses resourceType OR action without eventType prefilter and preserves redacted tampering plus valid siblings");

        foreach (var (category, unrelatedId) in unrelatedRequests)
        {
            using var missing = await host.Send(HttpMethod.Get,
                "/api/admin/patient-assistant/audit?requestId=" + unrelatedId,
                token: host.CreateStaffToken());
            Check(missing.StatusCode == HttpStatusCode.NotFound,
                $"SQL audit lookup returns 404 for unrelated {category} events");
        }
    }

    private static async Task SessionAndRouteAudit()
    {
        const string url = "/api/admin/session-audit";
        await using var host = await Harness.Start();
        var admin = host.CreateStaffToken();
        var staff = host.CreateStaffToken(100);
        var patient = (await host.Login(PatientId, Password)).Login.AccessToken!;
        using var denied = await host.Send(HttpMethod.Get, url, token: staff);
        using var isolated = await host.Send(HttpMethod.Get, url, token: patient);
        Check(denied.StatusCode == HttpStatusCode.Forbidden && isolated.StatusCode == HttpStatusCode.Unauthorized,
            "Only admins can read session events");
        host.Llm.GuardContent = WayfindingGuard;
        var card = await Route(host, patient, "Khoa Da liễu ở đâu?");
        host.Llm.GuardContent = AmbiguousGuard;
        var ask = await Route(host, patient, "Khoa Mắt hay Khoa Da liễu?", ConversationId);
        var fallback = await Route(host, patient, "Khoa Mắt hay Khoa Da liễu?", ConversationId);
        using var logout = await host.Send(HttpMethod.Post, "/api/patient/auth/logout", "{}", patient);
        using var duplicate = await host.Send(HttpMethod.Post, "/api/patient/auth/logout", "{}", patient);
        using var staffLogout = await host.Send(HttpMethod.Post, "/api/auth/logout", "{}", staff);
        using var listing = await host.Send(HttpMethod.Get, url, token: admin);
        var sessions = await listing.Content.ReadFromJsonAsync<SessionAuditEntry[]>();
        Check(sessions is [{ Patient: false, Login: false }, { Patient: true, Login: false }, { Patient: true, Login: true }] &&
            !(await listing.Content.ReadAsStringAsync()).Contains(PatientId), "Anonymous session events, no repeated logout");
        using var audit = await host.Send(HttpMethod.Get, "/api/admin/patient-assistant/audit", token: admin);
        var entries = (await audit.Content.ReadFromJsonAsync<PatientAssistantAdminAuditResponse>())!.Entries;
        Check(entries.Count == 3 && entries.Single(e => e.RequestId == card.RequestId).Outcome is
            { DepartmentCode: "DA_LIEU", RouteKind: "department", ElapsedMs: >= 0 } &&
            entries.Single(e => e.RequestId == ask.RequestId).Outcome is { RouteKind: "clarification", DepartmentCode: null } &&
            entries.Single(e => e.RequestId == fallback.RequestId).Outcome is { RouteKind: "reception", DepartmentCode: null },
            "Assistant audit distinguishes recommendations, clarification and reception, excluding sessions");
    }

    private static async Task AdminAuditAuthorization()
    {
        await using var patientHost = await Harness.Start(enabled: true);
        patientHost.PatientToken = (await patientHost.Login(PatientId, Password)).Login.AccessToken;
        using (var patient = await patientHost.Send(HttpMethod.Get, "/api/admin/patient-assistant/audit",
            token: patientHost.PatientToken))
            Check(patient.StatusCode == HttpStatusCode.Unauthorized,
                $"Patient JWE cannot access the patient assistant audit list (actual {(int)patient.StatusCode})");

        await using var staffHost = await Harness.Start(enabled: true);
        string staffToken = staffHost.CreateStaffToken(100);
        using (var staff = await staffHost.Send(HttpMethod.Get, "/api/admin/patient-assistant/audit",
            token: staffToken))
            Check(staff.StatusCode == HttpStatusCode.Forbidden,
                "Staff token without legacy admin role receives 403");

        await using var legacy = await Harness.Start(enabled: true);
        string legacyToken = legacy.CreateStaffToken();
        using (var legacyResponse = await legacy.Send(HttpMethod.Get, "/api/admin/patient-assistant/audit",
            token: legacyToken))
            Check(legacyResponse.StatusCode == HttpStatusCode.OK &&
                (await legacyResponse.Content.ReadFromJsonAsync<PatientAssistantAdminAuditResponse>())
                is { StorageMode: PatientAssistantAuditStore.MemoryMode },
                "Legacy admin receives 200 with memory audit storage");

        await using var disabled = await Harness.Start(enabled: false);
        using (var missing = await disabled.Send(HttpMethod.Get, "/api/admin/patient-assistant/audit",
            token: disabled.CreateStaffToken()))
        {
            var body = await missing.Content.ReadFromJsonAsync<PatientAssistantAdminAuditResponse>();
            Check(missing.StatusCode == HttpStatusCode.OK &&
                body is { StorageMode: PatientAssistantAuditStore.DisabledMode, Entries.Count: 0 },
                "Historical audit read is disabled with no assistant and no login/unauthenticated events");
        }

        await using var scoped = await Harness.Start(enabled: true, scoped: true);
        string ownerToken = scoped.CreateStaffToken();
        Guid ownerAppointment = await scoped.CreateOwnerAppointment();
        using (var ownerRequest = new HttpRequestMessage(HttpMethod.Get, "/api/admin/patient-assistant/audit"))
        {
            ownerRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ownerToken);
            ownerRequest.Headers.Add("X-Authority-Appointment", ownerAppointment.ToString("N"));
            ownerRequest.Headers.Add(PrivateSocketTestFilter.Header, "private");
            using var owner = await scoped.Http.SendAsync(ownerRequest);
            Check(owner.StatusCode == HttpStatusCode.OK,
                "Scoped owner appointment with ManageAccounts receives 200");
        }
        using (var ownerDetail = new HttpRequestMessage(HttpMethod.Get,
            "/api/admin/patient-assistant/audit?requestId=" + Guid.NewGuid().ToString("D")))
        {
            ownerDetail.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ownerToken);
            ownerDetail.Headers.Add("X-Authority-Appointment", ownerAppointment.ToString("N"));
            ownerDetail.Headers.Add(PrivateSocketTestFilter.Header, "private");
            using var detail = await scoped.Http.SendAsync(ownerDetail);
            Check(detail.StatusCode == HttpStatusCode.NotFound,
                "Scoped audit detail lookup carries the owner appointment and preserves 404");
        }
        using (var accountAccess = new HttpRequestMessage(HttpMethod.Get,
            "/api/admin/account-access?includeAssistantAudit=true"))
        {
            accountAccess.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ownerToken);
            accountAccess.Headers.Add("X-Authority-Appointment", ownerAppointment.ToString("N"));
            accountAccess.Headers.Add(PrivateSocketTestFilter.Header, "private");
            using var access = await scoped.Http.SendAsync(accountAccess);
            var body = await access.Content.ReadFromJsonAsync<AccountAccess>();
            Check(access.StatusCode == HttpStatusCode.OK &&
                body is { Scoped: true, Appointments.Length: > 0 },
                "Opt-in account-access includeAssistantAudit=true returns scoped appointments");
        }
        using (var missingAppointment = new HttpRequestMessage(HttpMethod.Get,
            "/api/admin/patient-assistant/audit"))
        {
            missingAppointment.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ownerToken);
            missingAppointment.Headers.Add(PrivateSocketTestFilter.Header, "private");
            using var missing = await scoped.Http.SendAsync(missingAppointment);
            Check(missing.StatusCode == HttpStatusCode.Forbidden,
                "Scoped audit request missing the authority appointment header receives 403");
        }
        Guid auditorAppointment = await scoped.IssueAccessAuditor(ownerToken, ownerAppointment);
        using (var auditorRequest = new HttpRequestMessage(HttpMethod.Get, "/api/admin/patient-assistant/audit"))
        {
            auditorRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer",
                scoped.CreateStaffToken(100));
            auditorRequest.Headers.Add("X-Authority-Appointment", auditorAppointment.ToString("N"));
            auditorRequest.Headers.Add(PrivateSocketTestFilter.Header, "private");
            using var auditor = await scoped.Http.SendAsync(auditorRequest);
            Check(auditor.StatusCode == HttpStatusCode.OK,
                "Scoped AccessAuditor appointment receives 200");
        }
    }

    private static async Task AdminAuditQueryValidation()
    {
        await using var host = await Harness.Start(enabled: true);
        string token = host.CreateStaffToken();
        foreach (string query in new[] {
            "?requestId=bad", "?requestId=00000000-0000-0000-0000-000000000000",
            "?limit=0", "?limit=501", "?limit=abc", "?limit=1&limit=2",
            "?requestId=11111111-1111-1111-1111-111111111111&requestId=22222222-2222-2222-2222-222222222222"
        })
        {
            using var response = await host.Send(HttpMethod.Get, "/api/admin/patient-assistant/audit" + query, token: token);
            Check(response.StatusCode == HttpStatusCode.BadRequest,
                $"Malformed audit query '{query}' returns 400");
        }
        using (var missing = await host.Send(HttpMethod.Get,
            "/api/admin/patient-assistant/audit?requestId=" + Guid.NewGuid().ToString("D"), token: token))
            Check(missing.StatusCode == HttpStatusCode.NotFound,
                "Unknown requestId audit lookup returns 404");
        using (var explicitLimit = await host.Send(HttpMethod.Get,
            "/api/admin/patient-assistant/audit?limit=1", token: token))
            Check(explicitLimit.StatusCode == HttpStatusCode.OK,
                "Explicit audit limit=1 returns 200");

        var boundedSql = new FakeAuditSqlExecutor([]);
        await using var bounded = await Harness.Start(enabled: true, audit: true, auditSql: boundedSql);
        string boundedToken = bounded.CreateStaffToken();
        using (var defaultLimit = await bounded.Send(HttpMethod.Get,
            "/api/admin/patient-assistant/audit", token: boundedToken))
            Check(defaultLimit.StatusCode == HttpStatusCode.OK &&
                boundedSql.LastParameters.Single(p => p.Name == "@limit").Value is 200,
                "Live audit list sends the default SQL limit 200");
        using (var maximumLimit = await bounded.Send(HttpMethod.Get,
            "/api/admin/patient-assistant/audit?limit=500", token: boundedToken))
            Check(maximumLimit.StatusCode == HttpStatusCode.OK &&
                boundedSql.LastParameters.Single(p => p.Name == "@limit").Value is 500,
                "Live audit list accepts explicit SQL limit 500");

        var sql = new FakeAuditSqlExecutor(throwOnQuery: true);
        await using var sqlFailure = await Harness.Start(enabled: false, audit: true, auditSql: sql);
        using (var failed = await sqlFailure.Send(HttpMethod.Get,
            "/api/admin/patient-assistant/audit", token: sqlFailure.CreateStaffToken()))
            Check(failed.StatusCode == HttpStatusCode.ServiceUnavailable,
                "Synthetic SQL audit read failure returns safe 503");
    }

    private static async Task AuditEvidence(bool clinicalEnabled)
    {
        await using var host = await Harness.Start(audit: true, clinical: clinicalEnabled);
        host.Llm.GuardContent = QaGuard;
        string token = (await host.Login(PatientId, Password)).Login.AccessToken!;
        string patientMessage = "synthetic audit message that must never be stored";
        string answerText = "synthetic answer that must never be stored";
        host.Llm.AnswerContent = answerText;
        using var response = await host.Send(HttpMethod.Post, "/api/patient-assistant",
            JsonSerializer.Serialize(new { message = patientMessage }), token);
        var body = await response.Content.ReadFromJsonAsync<PatientAssistantApiResponse>();
        Guid requestId = Guid.Parse(response.Headers.GetValues("X-Request-ID").Single());
        string responseId = body?.ResponseId ?? throw new InvalidOperationException("Assistant did not return a response ID.");
        var items = await host.AwaitAuditEvents(requestId);
        Check(response.StatusCode == HttpStatusCode.OK && items.Length == 2,
            $"Audited assistant exchange emits decision/outcome with Clinical:Enabled={clinicalEnabled}");
        var decision = items.Single(i => EventType(i) == "decision");
        var outcome = items.Single(i => EventType(i) == "outcome");
        Check(items.All(i => i.RequestId == requestId && IsValidEvidence(i)) &&
            Field(decision, "resourceType") == "PatientAssistant" && Field(outcome, "resourceType") == "PatientAssistant" &&
            Field(decision, "action") == "patient_assistant" && Field(outcome, "action") == "patient_assistant" &&
            Field(decision, "resourceId") == AuditEventFactory.AssistantResourceId(requestId).ToString() &&
            Field(outcome, "resourceId") == AuditEventFactory.AssistantResourceId(requestId).ToString() &&
            IsValidTopic(Field(decision, "promptTopicClass")) && IsValidVerdict(Field(decision, "guardVerdict")) &&
            Field(outcome, "responseId") == responseId,
            "Audit events carry valid, deterministic, request-correlated assistant metadata");
        Check(items.All(i => !i.EventJson.Contains(patientMessage, StringComparison.Ordinal) &&
            !i.EventJson.Contains(answerText, StringComparison.Ordinal) &&
            !i.EventJson.Contains(PatientId, StringComparison.Ordinal)),
            "Audit events contain no raw patient message, response, or patient ID");
    }

    private static async Task AssistantResourceIdPrivacyAndHistoricalProjection()
    {
        await using var host = await Harness.Start(enabled: true);
        var store = host.App.Services.GetRequiredService<PatientAssistantAuditStore>();
        Guid firstRequest = Guid.NewGuid();
        Guid secondRequest = Guid.NewGuid();
        var firstContext = new PatientAssistantAuditContext(firstRequest, PatientId, PatientAssistantPromptTopics.Symptoms,
            PatientAssistantVerdicts.Allowed, "guard", "allowed", "allowed", null, 200);
        var changedPatient = firstContext with { PatientId = "BN-OTHER" };
        var firstDecision = AuditEventFactory.CreateAssistantDecision(firstContext, DateTimeOffset.UtcNow);
        var otherPatientDecision = AuditEventFactory.CreateAssistantDecision(changedPatient, DateTimeOffset.UtcNow);
        var firstOutcome = AuditEventFactory.CreateAssistantOutcome(firstContext with
        {
            Stage = "response",
            Reason = "response_finished",
            PolicyDecision = null,
            ResponseId = "chatcmpl-Synthetic01"
        }, DateTimeOffset.UtcNow.AddSeconds(1));
        var secondDecision = AuditEventFactory.CreateAssistantDecision(firstContext with { RequestId = secondRequest },
            DateTimeOffset.UtcNow);
        Guid firstResourceId = Guid.Parse(Field(firstDecision, "resourceId")
            ?? throw new InvalidOperationException("Assistant decision resource ID was missing."));
        Guid secondResourceId = Guid.Parse(Field(secondDecision, "resourceId")
            ?? throw new InvalidOperationException("Assistant decision resource ID was missing."));
        Check(firstResourceId == AuditEventFactory.AssistantResourceId(firstRequest) &&
            Guid.Parse(Field(firstOutcome, "resourceId")
                ?? throw new InvalidOperationException("Assistant outcome resource ID was missing.")) == firstResourceId &&
            Guid.Parse(Field(otherPatientDecision, "resourceId")
                ?? throw new InvalidOperationException("Assistant decision resource ID was missing.")) == firstResourceId &&
            secondResourceId == AuditEventFactory.AssistantResourceId(secondRequest) &&
            secondResourceId != firstResourceId,
            "Assistant resource IDs are request-hashed, shared by each pair, distinct per same-patient request, and patient-independent");

        var historical = store.MapEntries(
        [
            new PatientAssistantAuditEventRow(firstDecision.EventId, firstRequest, firstDecision.RecordedAtUtc,
                firstDecision.EventJson, null, false),
            new PatientAssistantAuditEventRow(firstOutcome.EventId, firstRequest, firstOutcome.RecordedAtUtc,
                firstOutcome.EventJson, null, false)
        ], requireProof: false, 200);
        string projectionJson = JsonSerializer.Serialize(historical);
        Check(historical.Count == 1 && historical[0].ResourceId == firstResourceId &&
            historical[0].Decision?.ResourceId == firstResourceId &&
            historical[0].Outcome?.ResourceId == firstResourceId &&
            !projectionJson.Contains(PatientId, StringComparison.Ordinal) &&
            !projectionJson.Contains("BN-OTHER", StringComparison.Ordinal),
            "Historical assistant audit projection shares the request hash and exposes no patient-derived identifier");
    }

    private static async Task AuditFailClosed()
    {
        await using var host = await Harness.Start(audit: true, receiptFault: true);
        string token = (await host.Login(PatientId, Password)).Login.AccessToken!;
        host.Llm.GuardContent = QaGuard;
        using (var response = await host.Send(HttpMethod.Post, "/api/patient-assistant",
            """{"message":"routine cough"}""", token))
        {
            string raw = await response.Content.ReadAsStringAsync();
            Check(response.StatusCode == HttpStatusCode.ServiceUnavailable && host.Llm.AnswerCalls == 0 &&
                !raw.Contains(host.Llm.AnswerContent, StringComparison.Ordinal),
                "Failed independent audit receipt blocks non-emergency AnswerModel and response text");
        }
        using (var response = await host.Send(HttpMethod.Post, "/api/patient-assistant",
            """{"message":"chest pain"}""", token))
        {
            var body = await response.Content.ReadFromJsonAsync<PatientAssistantApiResponse>();
            Check(response.StatusCode == HttpStatusCode.ServiceUnavailable && body?.IsEmergency == true &&
                body.Message.Contains("115", StringComparison.Ordinal) &&
                body.Message.Contains("Khoa Cấp cứu", StringComparison.Ordinal),
                "Failed audit receipt preserves emergency status and 115 / Emergency advisory");
        }
    }

    private static async Task ReceiptServiceLoopback()
    {
        await using var evidence = await FakeEvidenceServer.Start();
        await using var host = await Harness.Start(audit: true, realReceipt: true,
            receiptEndpoint: evidence.BaseAddress);
        host.Llm.GuardContent = QaGuard;
        string token = (await host.Login(PatientId, Password)).Login.AccessToken!;
        using var response = await host.Send(HttpMethod.Post, "/api/patient-assistant",
            """{"message":"receipt service loopback"}""", token);
        var body = await response.Content.ReadFromJsonAsync<PatientAssistantApiResponse>();
        Guid requestId = Guid.Parse(response.Headers.GetValues("X-Request-ID").Single());
        var items = await evidence.AwaitEvents(requestId);
        Check(response.StatusCode == HttpStatusCode.OK && body?.ResponseId is not null &&
            items.Length == 2 && items.Select(EventType).Order().SequenceEqual(new[] { "decision", "outcome" }),
            "Real AuditDelivery and ReceiptService complete an independent evidence HTTP round-trip");
        Check(await evidence.VerifyRejectsMismatch(items[0]),
            "Fake evidence verification endpoint returns 422 for a mismatched receipt hash");
    }

    private static async Task MissingMistralKeyAndUpstreamFailures()
    {
        await using var missingKey = await Harness.Start(audit: true, useFakeLlm: false,
            mistralEndpoint: "http://127.0.0.1:1/unreachable", mistralKey: "");
        string missingKeyToken = (await missingKey.Login(PatientId, Password)).Login.AccessToken!;
        using (var response = await missingKey.Send(HttpMethod.Post, "/api/patient-assistant",
            """{"message":"routine question"}""", missingKeyToken))
        {
            Guid requestId = Guid.Parse(response.Headers.GetValues("X-Request-ID").Single());
            var events = await missingKey.AwaitAuditEvents(requestId);
            Check(response.StatusCode == HttpStatusCode.ServiceUnavailable &&
                events.Length == 2 && events.All(item => Field(item, "reason") == "mistral_unavailable"),
                "Missing Mistral key returns 503 and a correlated mistral_unavailable decision/outcome pair");
        }

            await using var upstream = await FakeMistralServer.Start();
            await using (var redFlagHost = await Harness.Start(audit: true, useFakeLlm: false,
                mistralEndpoint: upstream.Endpoint, mistralKey: "smoke-test-key"))
            {
                string token = (await redFlagHost.Login(PatientId, Password)).Login.AccessToken!;
                using var redFlag = await redFlagHost.Send(HttpMethod.Post, "/api/patient-assistant",
                    """{"message":"chest pain"}""", token);
                Check(redFlag.StatusCode == HttpStatusCode.OK && upstream.RequestCount == 0,
                    "Stage A red-flag escalation makes zero loopback Mistral HTTP calls");
            }

            await using (var noKeyHost = await Harness.Start(audit: true, useFakeLlm: false,
                mistralEndpoint: upstream.Endpoint, mistralKey: ""))
            {
                string token = (await noKeyHost.Login(PatientId, Password)).Login.AccessToken!;
                using var noKeyResponse = await noKeyHost.Send(HttpMethod.Post, "/api/patient-assistant",
                    """{"message":"routine question"}""", token);
                Check(noKeyResponse.StatusCode == HttpStatusCode.ServiceUnavailable && upstream.RequestCount == 0,
                    "Missing Mistral key makes zero loopback Mistral HTTP calls");
            }

            await using var host = await Harness.Start(audit: true, useFakeLlm: false,
                mistralEndpoint: upstream.Endpoint, mistralKey: "smoke-test-key");
            string patientToken = (await host.Login(PatientId, Password)).Login.AccessToken!;

            upstream.StatusCode = HttpStatusCode.ServiceUnavailable;
            using (var unavailable = await host.Send(HttpMethod.Post, "/api/patient-assistant",
                """{"message":"routine question"}""", patientToken))
            {
                Guid requestId = Guid.Parse(unavailable.Headers.GetValues("X-Request-ID").Single());
                var events = await host.AwaitAuditEvents(requestId);
                Check(unavailable.StatusCode == HttpStatusCode.ServiceUnavailable &&
                    events.Length == 2 && events.All(item => Field(item, "reason") == "mistral_unavailable") &&
                    upstream.RequestCount == 1,
                    "Real Mistral client maps non-2xx upstream response to a paired 503");
            }

            upstream.StatusCode = HttpStatusCode.OK;
            upstream.GuardContent = "not json";
            int callsBeforeRefusal = upstream.RequestCount;
            using (var refused = await host.Send(HttpMethod.Post, "/api/patient-assistant",
                """{"message":"routine question"}""", patientToken))
            {
                var body = await refused.Content.ReadFromJsonAsync<PatientAssistantApiResponse>();
                Check(refused.StatusCode == HttpStatusCode.OK && body?.GuardVerdict == PatientAssistantVerdicts.Refused &&
                    host.Llm.AnswerCalls == 0 && upstream.RequestCount == callsBeforeRefusal + 1 &&
                    upstream.AnswerRequestCount == 0,
                    "Real Mistral client treats malformed GuardModel JSON as a fail-closed refusal");
            }

            upstream.GuardContent = QaGuard;
            upstream.IncludeAnswerId = false;
            using (var missingId = await host.Send(HttpMethod.Post, "/api/patient-assistant",
                """{"message":"What is my record?"}""", patientToken))
            {
                Guid requestId = Guid.Parse(missingId.Headers.GetValues("X-Request-ID").Single());
                var events = await host.AwaitAuditEvents(requestId);
                Check(missingId.StatusCode == HttpStatusCode.ServiceUnavailable &&
                    events.Length == 2 && Field(events.Single(item => EventType(item) == "outcome"), "reason") == "mistral_unavailable" &&
                    Field(events.Single(item => EventType(item) == "outcome"), "httpStatus") == "503",
                    "Real Mistral AnswerModel response without ID fails closed with 503 audit reason");
            }

            upstream.IncludeAnswerId = true;
            upstream.AnswerResponseId = new string('x', 34000);
            int callsBeforeLargeId = upstream.RequestCount;
            using (var oversizedId = await host.Send(HttpMethod.Post, "/api/patient-assistant",
                """{"message":"What is my record?"}""", patientToken))
            {
                Guid requestId = Guid.Parse(oversizedId.Headers.GetValues("X-Request-ID").Single());
                var body = await oversizedId.Content.ReadFromJsonAsync<PatientAssistantApiResponse>();
                var events = await host.AwaitAuditEvents(requestId);
                var decision = events.Single(item => EventType(item) == "decision");
                var outcome = events.Single(item => EventType(item) == "outcome");
                Check(oversizedId.StatusCode == HttpStatusCode.ServiceUnavailable && body?.ResponseId is null &&
                    events.Length == 2 && Field(decision, "reason") != "mistral_unavailable" &&
                    Field(outcome, "reason") == "mistral_unavailable" && Field(outcome, "httpStatus") == "503" &&
                    IsValidEvidence(decision) && IsValidEvidence(outcome) &&
                    upstream.RequestCount == callsBeforeLargeId + 2,
                    "33 KiB AnswerModel response ID is rejected with a valid paired 503 audit outcome");
            }

            upstream.AnswerResponseId = "chatcmpl-Valid01";
            int callsBeforeAllowed = upstream.RequestCount;
            int answerCallsBeforeAllowed = upstream.AnswerRequestCount;
            using (var allowed = await host.Send(HttpMethod.Post, "/api/patient-assistant",
                """{"message":"What is my record?"}""", patientToken))
                Check(allowed.StatusCode == HttpStatusCode.OK && upstream.RequestCount == callsBeforeAllowed + 2 &&
                    upstream.AnswerRequestCount == answerCallsBeforeAllowed + 1,
                    "Allowed Mistral exchange makes one GuardModel and one AnswerModel HTTP call");
    }

    private static async Task DecisionAuditRejected()
    {
        foreach (bool throwOnDecision in new[] { false, true })
        foreach (bool guardUnavailable in new[] { false, true })
        {
            var sink = new FailingDecisionSink(throwOnDecision);
            await using var host = await Harness.Start(auditSink: sink,
                useFakeLlm: !guardUnavailable,
                mistralEndpoint: guardUnavailable ? "http://127.0.0.1:1/unreachable" : null,
                mistralKey: guardUnavailable ? "" : null);
            string token = (await host.Login(PatientId, Password)).Login.AccessToken!;
            host.Llm.GuardContent = WayfindingGuard;
            using var response = await host.Send(HttpMethod.Post, "/api/patient-assistant",
                guardUnavailable
                    ? """{"message":"routine guard-unavailable question"}"""
                    : """{"message":"Khoa Da liễu ở đâu?"}""", token);
            var blocked = await response.Content.ReadFromJsonAsync<PatientAssistantApiResponse>();
            Check(blocked is { GuidanceCard: null, Clarification: null, QuickActions: null, ResponseId: null } &&
                blocked.Message == PatientAssistantCopy.AuditBlockedNonEmergencyMessageVi,
                "Decision rejection blocks local guidance, clarification and answer text");
            Guid requestId = Guid.Parse(response.Headers.GetValues("X-Request-ID").Single());
            await sink.AwaitOutcomeAsync(requestId);
            var rows = sink.SnapshotRows().Where(row => row.RequestId == requestId).ToArray();
            var entries = host.App.Services.GetRequiredService<PatientAssistantAuditStore>()
                .MapEntries(rows, requireProof: false, 200);
            Check(response.StatusCode == HttpStatusCode.ServiceUnavailable &&
                rows.Length == 2 &&
                Field(rows.Single(row => Field(row, "eventType") == "decision"), "reason") ==
                    (guardUnavailable ? "mistral_unavailable" : "allowed") &&
                entries.Count == 1 && entries[0].RequestId == requestId &&
                entries[0].Paired && entries[0].Severity == "CRITICAL" &&
                entries[0].Status == "FAILED" &&
                entries[0].Outcome is
                {
                    EventType: "outcome",
                    Reason: "audit_decision_rejected",
                    HttpStatus: (int)HttpStatusCode.ServiceUnavailable
                } && host.Llm.AnswerCalls == 0,
                $"{(guardUnavailable ? "Guard-unavailable" : "Allowed")} guard with decision sink " +
                $"{(throwOnDecision ? "exception" : "false result")} emits a paired rejected 503 outcome");
        }
    }

    private static async Task DecisionOutcomeOnAnswerFault()
    {
        await using var host = await Harness.Start(audit: true);
        host.Llm.GuardContent = QaGuard;
        host.Llm.ThrowAnswer = true;
        string token = (await host.Login(PatientId, Password)).Login.AccessToken!;
        using var response = await host.Send(HttpMethod.Post, "/api/patient-assistant",
            """{"message":"routine question"}""", token);
        Guid requestId = Guid.Parse(response.Headers.GetValues("X-Request-ID").Single());
        var events = await host.AwaitAuditEvents(requestId);
        Check(response.StatusCode == HttpStatusCode.ServiceUnavailable && events.Length == 2 &&
            events.Count(item => EventType(item) == "outcome") == 1 &&
            events.Single(item => EventType(item) == "outcome").RequestId == requestId &&
            Field(events.Single(item => EventType(item) == "outcome"), "reason") == "response_interrupted" &&
            Field(events.Single(item => EventType(item) == "outcome"), "httpStatus") == "503",
            "AnswerModel fault after decision still delivers exactly one interrupted 503 outcome");
    }

    private static async Task RateLimit()
    {
        await using var host = await Harness.Start();
        string token = (await host.Login(PatientId, Password)).Login.AccessToken!;
        for (int i = 0; i < 20; i++)
        {
            using var response = await host.Send(HttpMethod.Post, "/api/patient-assistant",
                JsonSerializer.Serialize(new { message = $"rate check {i}" }), token);
            Check(response.StatusCode == HttpStatusCode.OK, $"Patient assistant rate-limit request {i + 1} is permitted");
        }
        using (var limited = await host.Send(HttpMethod.Post, "/api/patient-assistant/",
            """{"message":"21st request"}""", token))
        {
            var body = await limited.Content.ReadFromJsonAsync<PatientAssistantApiResponse>();
            Check(limited.StatusCode == HttpStatusCode.TooManyRequests && body is { IsEmergency: false } &&
                limited.Headers.TryGetValues("X-Request-ID", out var ids) && Guid.TryParse(ids.Single(), out _),
                "21st patient assistant request returns JSON 429 and X-Request-ID");
        }
    }

    private static async Task ClientLoopback()
    {
        await using var host = await Harness.Start();
        using var client = new PatientPortalApiService(host.BaseAddress);
        var login = await client.LoginAsync(PatientId, Password);
        Check(login.Success, "PatientPortalApiService login succeeds over loopback");
        var profile = await client.GetProfileAsync(PatientId);
        Check(profile?.PatientId == PatientId,
            "PatientPortalApiService retrieves the authenticated patient profile");
        var updated = await client.UpdateConsentAsync(PatientId, "CONSENT-CSI-01", false);
        Check(updated is not null, "PatientPortalApiService updates patient consent");
        host.Llm.GuardContent = QaGuard;
        var answer = await client.AskAsync("What is my record?", "client-loopback", CancellationToken.None);
        Check(answer.Success && answer.HttpStatus == 200 && answer.ResponseId == "chatcmpl-Answer1",
            "PatientPortalApiService asks the assistant over loopback");
        await client.LogoutAsync();
        var afterLogout = await client.GetProfileAsync(PatientId);
        var failedAsk = await client.AskAsync("mild cough", "client-loopback", CancellationToken.None);
        Check(afterLogout is null && failedAsk.HttpStatus == 401,
            "PatientPortalApiService clears its session after logout");
    }

    private static async Task ClientFallbackOnNotFound()
    {
        await using var server = await NotFoundPatientServer.Start();
        using var client = new PatientPortalApiService(server.BaseAddress);
        var unavailable = await client.LoginAsync(PatientId, Password);
        Check(!unavailable.Success && client.EndpointUnavailable,
            "PatientPortalApiService exposes endpoint 404 as EndpointUnavailable");
        server.StatusCode = HttpStatusCode.Unauthorized;
        await client.LoginAsync(PatientId, Password);
        Check(!client.EndpointUnavailable,
            "PatientPortalApiService clears EndpointUnavailable on a subsequent non-404 login");
        var fallbackService = new PatientPortalService();
        var fallback = await fallbackService.LoginAsync(PatientId, Password);
        Check(fallback.Success && fallback.Patient?.PatientId == PatientId,
            "Patient login can fall back to the local demo portal when the API endpoint is unavailable");
        bool initialConsent = fallback.Patient!.Consents.Single(item => item.ConsentId == "CONSENT-CSI-01").Granted;
        var changed = await fallbackService.UpdateConsentAsync(PatientId, "CONSENT-CSI-01", !initialConsent);
        Check(changed?.Consents.Single(item => item.ConsentId == "CONSENT-CSI-01").Granted == !initialConsent &&
            (await fallbackService.GetProfileAsync(PatientId))?.Consents.Single(item => item.ConsentId == "CONSENT-CSI-01").Granted == !initialConsent,
            "Reused offline fallback service retains patient consent changes");
        for (int attempt = 0; attempt < 5; attempt++)
            fallback = await fallbackService.LoginAsync(PatientId, "Wrong@2026");
        var blocked = await fallbackService.LoginAsync(PatientId, Password);
        Check(!blocked.Success && blocked.Message.Contains("sai quá nhiều lần", StringComparison.Ordinal),
            "Reused offline fallback service retains the login lockout across attempts");
    }

    private static T GetProperty<T>(object instance, string name) =>
        (T)(instance.GetType().GetProperty(name)?.GetValue(instance)
            ?? throw new InvalidOperationException($"Missing {name} on {instance.GetType().FullName}."));

    private static string ExtractJsonBlock(string source, string open, string close)
    {
        int start = source.LastIndexOf(open, StringComparison.Ordinal);
        int end = source.IndexOf(close, start + open.Length, StringComparison.Ordinal);
        if (start < 0 || end < 0) throw new InvalidOperationException($"Missing prompt block {open}.");
        return source[(start + open.Length)..end].Trim();
    }

    private static bool IsValidEvidence(EvidenceSubmission item)
    {
        if (item.EventId == Guid.Empty || item.RequestId == Guid.Empty || item.RecordedAtUtc.Offset != TimeSpan.Zero ||
            string.IsNullOrWhiteSpace(item.EventJson) || Encoding.UTF8.GetByteCount(item.EventJson) > 32768)
            return false;
        try
        {
            using var document = JsonDocument.Parse(item.EventJson);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return false;
            var fields = new Dictionary<string, JsonElement>(StringComparer.OrdinalIgnoreCase);
            foreach (var field in root.EnumerateObject())
                if (!fields.TryAdd(field.Name, field.Value)) return false;
            if (!fields.TryGetValue("eventId", out var id) || !id.TryGetGuid(out var eventId) || eventId != item.EventId ||
                !fields.TryGetValue("requestId", out var request) || !request.TryGetGuid(out var requestId) || requestId != item.RequestId ||
                !fields.TryGetValue("recordedAtUtc", out var timestamp) || !timestamp.TryGetDateTimeOffset(out var recorded) ||
                recorded.Offset != TimeSpan.Zero || !recorded.EqualsExact(item.RecordedAtUtc) ||
                timestamp.GetString() is not { } rawTimestamp ||
                !(rawTimestamp.EndsWith('Z') || rawTimestamp.EndsWith("+00:00", StringComparison.Ordinal) ||
                  rawTimestamp.EndsWith("-00:00", StringComparison.Ordinal)) ||
                !root.TryGetProperty("eventType", out var type) || type.ValueKind != JsonValueKind.String)
                return false;
            return type.GetString() is "decision" or "outcome";
        }
        catch (JsonException)
        {
            return false;
        }
    }

    private static bool IsValidTopic(string? topic) => topic is PatientAssistantPromptTopics.Booking or
        PatientAssistantPromptTopics.Wayfinding or PatientAssistantPromptTopics.Symptoms or
        PatientAssistantPromptTopics.Qa or PatientAssistantPromptTopics.OffTopic or
        PatientAssistantPromptTopics.Emergency or PatientAssistantPromptTopics.Unclassified;

    private static bool IsValidVerdict(string? verdict) => verdict is PatientAssistantVerdicts.Allowed or
        PatientAssistantVerdicts.Refused or PatientAssistantVerdicts.EmergencyEscalated or PatientAssistantVerdicts.NotEvaluated;

    private static string? EventType(EvidenceSubmission item) => Field(item, "eventType");
    private static string? Field(EvidenceSubmission item, string name) =>
        JsonDocument.Parse(item.EventJson).RootElement.GetProperty(name).ToString();
    private static string? Field(PatientAssistantAuditEventRow item, string name) =>
        JsonDocument.Parse(item.EventJson).RootElement.GetProperty(name).ToString();

    private static string ReplaceJsonString(string json, string property, string replacement)
    {
        var values = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(json)
            ?? throw new InvalidOperationException("Synthetic audit event was not a JSON object.");
        values[property] = JsonSerializer.SerializeToElement(replacement);
        return JsonSerializer.Serialize(values);
    }

    private static bool HasAssistantSqlCandidatePredicate(string commandText)
    {
        var clause = System.Text.RegularExpressions.Regex.Match(commandText,
            @"WHERE\s+(?<candidate>.*?)(?=AND\s*\(?\s*@request\b)",
            System.Text.RegularExpressions.RegexOptions.IgnoreCase |
            System.Text.RegularExpressions.RegexOptions.Singleline);
        if (!clause.Success) return false;

        const string resourceType =
            @"JSON_VALUE\s*\(\s*EventJson\s*,\s*'\$\.resourceType'\s*\)\s*=\s*N'PatientAssistant'";
        const string action =
            @"JSON_VALUE\s*\(\s*EventJson\s*,\s*'\$\.action'\s*\)\s*=\s*N'patient_assistant'";
        string candidate = clause.Groups["candidate"].Value;
        var options = System.Text.RegularExpressions.RegexOptions.IgnoreCase;
        bool hasEitherDiscriminatorOrder =
            System.Text.RegularExpressions.Regex.IsMatch(candidate, resourceType + @"\s+OR\s+" + action, options) ||
            System.Text.RegularExpressions.Regex.IsMatch(candidate, action + @"\s+OR\s+" + resourceType, options);
        return hasEitherDiscriminatorOrder &&
            !candidate.Contains("$.eventType", StringComparison.OrdinalIgnoreCase);
    }

    private static void Check(bool condition, string description)
    {
        if (!condition) throw new InvalidOperationException("FAIL: " + description);
        Console.WriteLine("PASS: " + description);
    }

    private sealed class MutableClock : TimeProvider
    {
        private readonly object gate = new();
        private DateTimeOffset now = DateTimeOffset.UtcNow;
        public override DateTimeOffset GetUtcNow()
        {
            lock (gate) return now;
        }
        public void Advance(TimeSpan by)
        {
            lock (gate) now += by;
        }
    }

    private sealed class FakeAuditSqlExecutor(IReadOnlyList<PatientAssistantAuditEventRow>? rows = null,
        bool throwOnQuery = false) : IPatientAssistantAuditSqlExecutor
    {
        public string LastCommandText { get; private set; } = "";
        public IReadOnlyList<PatientAssistantAuditSqlParam> LastParameters { get; private set; } = [];
        public IReadOnlyList<PatientAssistantAuditEventRow> Rows { get; set; } =
            rows ?? [];

        public Task<IReadOnlyList<PatientAssistantAuditEventRow>> ExecuteQueryAsync(
            string commandText,
            IReadOnlyList<PatientAssistantAuditSqlParam> parameters,
            CancellationToken cancellationToken)
        {
            LastCommandText = commandText;
            LastParameters = parameters;
            if (throwOnQuery)
                throw new InvalidOperationException("Synthetic SQL read failure.");
            return Task.FromResult(Rows);
        }
    }

    private sealed class FailingDecisionSink(bool throwOnDecision) : IPatientAssistantAuditSink
    {
        private readonly PatientAssistantAudit memory = new();
        private readonly ConcurrentDictionary<Guid, TaskCompletionSource<bool>> outcomes = new();

        public bool IsAuditEnabled => true;
        public IReadOnlyList<PatientAssistantAuditEventRow> SnapshotRows() => memory.SnapshotRows();
        public async Task AwaitOutcomeAsync(Guid requestId) =>
            await outcomes.GetOrAdd(requestId, _ =>
                new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously))
                .Task.WaitAsync(TimeSpan.FromSeconds(5));

        public async Task<bool> RecordDecisionAsync(PatientAssistantAuditContext context, CancellationToken cancellationToken)
        {
            await memory.RecordDecisionAsync(context, cancellationToken);
            if (throwOnDecision)
                throw new InvalidOperationException("Synthetic decision sink failure.");
            return false;
        }

        public async Task RecordOutcomeAsync(PatientAssistantAuditContext context, CancellationToken cancellationToken)
        {
            await memory.RecordOutcomeAsync(context, cancellationToken);
            outcomes.GetOrAdd(context.RequestId, _ =>
                new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously))
                .TrySetResult(true);
        }
    }

    private sealed class FixedHttpClientFactory(Uri baseAddress) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new(new HttpClientHandler { UseProxy = false })
        {
            BaseAddress = baseAddress,
            Timeout = TimeSpan.FromSeconds(5)
        };
    }

    private sealed class FakeMistralServer : IAsyncDisposable
    {
        private readonly WebApplication app;
        private int requestCount;
        private int answerRequestCount;
        public HttpStatusCode StatusCode { get; set; } = HttpStatusCode.OK;
        public string GuardContent { get; set; } = """{"topicClass":"symptoms","allowed":true}""";
        public string AnswerContent { get; set; } = "Loopback Mistral answer.";
        public bool IncludeAnswerId { get; set; } = true;
        public string AnswerResponseId { get; set; } = "chatcmpl-LoopbackAnswer";
        public int RequestCount => Volatile.Read(ref requestCount);
        public int AnswerRequestCount => Volatile.Read(ref answerRequestCount);
        public string Endpoint { get; private set; } = "";

        private FakeMistralServer(WebApplication app) => this.app = app;

        public static async Task<FakeMistralServer> Start()
        {
            var builder = WebApplication.CreateBuilder();
            builder.Logging.ClearProviders();
            builder.WebHost.ConfigureKestrel(options => options.Listen(IPAddress.Loopback, 0));
            var app = builder.Build();
            var server = new FakeMistralServer(app);
            app.MapPost("/v1/chat/completions", async (HttpContext context) =>
            {
                Interlocked.Increment(ref server.requestCount);
                var request = await context.Request.ReadFromJsonAsync<JsonElement>();
                bool isGuard = request.TryGetProperty("response_format", out _);
                if (!isGuard) Interlocked.Increment(ref server.answerRequestCount);
                if (server.StatusCode != HttpStatusCode.OK)
                    return Results.StatusCode((int)server.StatusCode);
                var message = new Dictionary<string, object?>
                {
                    ["choices"] = new[] { new { message = new { content = isGuard ? server.GuardContent : server.AnswerContent } } }
                };
                if (!isGuard && server.IncludeAnswerId)
                    message["id"] = server.AnswerResponseId;
                else if (isGuard)
                    message["id"] = "chatcmpl-LoopbackGuard";
                return Results.Json(message);
            });
            app.Urls.Add("http://127.0.0.1:0");
            await app.StartAsync();
            server.Endpoint = app.Services.GetRequiredService<IServer>().Features
                .Get<IServerAddressesFeature>()!.Addresses.Single() + "/v1/chat/completions";
            return server;
        }

        public async ValueTask DisposeAsync()
        {
            await app.StopAsync();
            await app.DisposeAsync();
        }
    }

    private sealed class FakeEvidenceServer : IAsyncDisposable
    {
        private sealed record ReceiptVerificationRequest(Guid EventId, string EventHash, EvidenceReceipt Receipt);
        private sealed record StoredEvidence(EvidenceSubmission Submission, EvidenceReceipt Receipt);
        private readonly WebApplication app;
        public ConcurrentQueue<EvidenceSubmission> Submissions { get; } = new();
        private readonly ConcurrentDictionary<Guid, StoredEvidence> stored = new();
        public string BaseAddress { get; private set; } = "";

        private FakeEvidenceServer(WebApplication app) => this.app = app;

        public static async Task<FakeEvidenceServer> Start()
        {
            var builder = WebApplication.CreateBuilder();
            builder.Logging.ClearProviders();
            builder.WebHost.ConfigureKestrel(options => options.Listen(IPAddress.Loopback, 0));
            var app = builder.Build();
            var server = new FakeEvidenceServer(app);
            app.MapPost("/events", async (HttpContext context) =>
            {
                var item = await context.Request.ReadFromJsonAsync<EvidenceSubmission>()
                    ?? throw new InvalidDataException("Evidence event body was empty.");
                if (item.EventId == Guid.Empty || item.RequestId == Guid.Empty || string.IsNullOrWhiteSpace(item.EventJson))
                    return Results.UnprocessableEntity();
                try
                {
                    using var document = JsonDocument.Parse(item.EventJson);
                    var root = document.RootElement;
                    if (root.GetProperty("eventId").GetGuid() != item.EventId ||
                        root.GetProperty("requestId").GetGuid() != item.RequestId)
                        return Results.UnprocessableEntity();
                }
                catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException)
                {
                    return Results.UnprocessableEntity();
                }
                server.Submissions.Enqueue(item);
                string hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(item.EventJson)));
                var receipt = new EvidenceReceipt(item.EventId, hash, DateTimeOffset.UtcNow, "loopback-key", "loopback-tag");
                server.stored[item.EventId] = new StoredEvidence(item, receipt);
                return Results.Json(receipt);
            });
            app.MapPost("/receipts/verify", async (HttpContext context) =>
            {
                var request = await context.Request.ReadFromJsonAsync<ReceiptVerificationRequest>();
                if (request is null || !server.stored.TryGetValue(request.EventId, out var saved))
                    return Results.UnprocessableEntity();
                string hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(saved.Submission.EventJson)));
                if (request.EventId != saved.Submission.EventId || request.EventHash != hash ||
                    request.Receipt != saved.Receipt || request.Receipt.EventHash != hash ||
                    request.Receipt.EventId != request.EventId)
                    return Results.UnprocessableEntity();
                return Results.NoContent();
            });
            app.Urls.Add("http://127.0.0.1:0");
            await app.StartAsync();
            server.BaseAddress = app.Services.GetRequiredService<IServer>().Features
                .Get<IServerAddressesFeature>()!.Addresses.Single() + "/";
            return server;
        }

        public async Task<EvidenceSubmission[]> AwaitEvents(Guid requestId)
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            while (true)
            {
                var events = Submissions.Where(item => item.RequestId == requestId).ToArray();
                if (events.Any(item => EventType(item) == "outcome")) return events;
                await Task.Delay(20, timeout.Token);
            }
        }

        public async Task<bool> VerifyRejectsMismatch(EvidenceSubmission item)
            {
                if (!stored.TryGetValue(item.EventId, out var saved))
                    throw new InvalidOperationException("No stored evidence receipt to test.");
                using var client = new HttpClient { BaseAddress = new Uri(BaseAddress) };
                using var response = await client.PostAsJsonAsync("receipts/verify", new
                {
                    EventId = item.EventId,
                    EventHash = new string('0', 64),
                    Receipt = saved.Receipt
                });
                return response.StatusCode == HttpStatusCode.UnprocessableEntity;
            }

        public async ValueTask DisposeAsync()
        {
            await app.StopAsync();
            await app.DisposeAsync();
        }
    }

    private sealed class NotFoundPatientServer : IAsyncDisposable
    {
        private readonly WebApplication app;
        public HttpStatusCode StatusCode { get; set; } = HttpStatusCode.NotFound;
        public string BaseAddress { get; private set; } = "";

        private NotFoundPatientServer(WebApplication app) => this.app = app;

        public static async Task<NotFoundPatientServer> Start()
        {
            var builder = WebApplication.CreateBuilder();
            builder.Logging.ClearProviders();
            builder.WebHost.ConfigureKestrel(options => options.Listen(IPAddress.Loopback, 0));
            var app = builder.Build();
            var server = new NotFoundPatientServer(app);
            app.MapPost("/api/patient/auth/login", () => Results.StatusCode((int)server.StatusCode));
            app.Urls.Add("http://127.0.0.1:0");
            await app.StartAsync();
            server.BaseAddress = app.Services.GetRequiredService<IServer>().Features
                .Get<IServerAddressesFeature>()!.Addresses.Single();
            return server;
        }

        public async ValueTask DisposeAsync()
        {
            await app.StopAsync();
            await app.DisposeAsync();
        }
    }

    private sealed class Harness : IAsyncDisposable
    {
        private readonly string workDirectory;
        public readonly WebApplication App;
        public readonly FakeLlm Llm;
        public readonly MemoryJournal Journal;
        public readonly FakeReceipt Receipt;
        public readonly MutableClock Clock;
        public HttpClient Http { get; }
        public string BaseAddress => Http.BaseAddress!.ToString();
        public string? PatientToken { get; set; }

        private Harness(WebApplication app, HttpClient http, FakeLlm llm, MemoryJournal journal,
            FakeReceipt receipt, MutableClock clock, string workDirectory)
        {
            App = app;
            Http = http;
            Llm = llm;
            Journal = journal;
            Receipt = receipt;
            Clock = clock;
            this.workDirectory = workDirectory;
        }

        public static async Task<Harness> Start(bool? enabled = true, bool audit = false, bool clinical = false,
            bool receiptFault = false, bool useFakeLlm = true, string? mistralEndpoint = null,
            string? mistralKey = null, MutableClock? clock = null, bool realReceipt = false,
            string? receiptEndpoint = null, bool scoped = false,
            IPatientAssistantAuditSqlExecutor? auditSql = null,
            IPatientAssistantAuditSink? auditSink = null)
        {
            var users = new MemoryRepository();
            users.Users[100] = users.Users[99] with
            {
                UserId = 100,
                StaffId = "BV-A100",
                FullName = "Synthetic Staff",
                Email = "staff@hospital-demo.vn",
                IsAdmin = false
            };
            var credentials = new MemoryAuthenticators(users);
            credentials.Records[99] = new("smoke-fixture", Guid.NewGuid(), 0, null);
            credentials.Records[100] = new("synthetic-staff-fixture", Guid.NewGuid(), 0, null);
            var llm = new FakeLlm();
            var journal = new MemoryJournal();
            var receipt = new FakeReceipt(receiptFault);
            clock ??= new MutableClock();
            string work = Directory.CreateTempSubdirectory("patient-assistant-smoke-").FullName;
            var settings = new List<string>
            {
                "--HOSPITAL_JWT_KEY=" + Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)),
                "--HOSPITAL_ADMIN_TAILSCALE_IP=100.84.120.104",
                "--Logging:LogLevel:Default=Warning",
                "--Logging:EventLog:LogLevel:Default=None",
                "--PatientAssistant:Enabled=" + (enabled?.ToString().ToLowerInvariant() ?? ""),
                "--Audit:Enabled=" + audit.ToString().ToLowerInvariant(),
                "--Clinical:Enabled=" + clinical.ToString().ToLowerInvariant(),
                "--Workflow:LocalPath=" + Path.Combine(work, "workflow.json"),
                "--Workflow:ProtectionKeys=" + work,
                "--Audit:RateLimit:SpoolPath=" + Path.Combine(work, "rate-limit.json"),
                "--Clinical:LocalStore=" + Path.Combine(work, "clinical"),
            };
            if (mistralKey is not null)
                settings.Add("--PatientAssistant:MistralKey=" + mistralKey);
            if (mistralEndpoint is not null)
            {
                settings.Add("--PatientAssistant:MistralEndpoint=" + mistralEndpoint);
                settings.Add("--PatientAssistant:AllowLoopback=true");
            }
            if (enabled is null)
                settings.RemoveAll(value => value.StartsWith("--PatientAssistant:Enabled=", StringComparison.Ordinal));
            if (scoped)
            {
                Guid ownerAppointment = new("aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee");
                settings.Add("--ScopedAuthority:Enabled=true");
                settings.Add($"--ScopedAuthority:Roots:{ownerAppointment:N}:AccountId=99");
                settings.Add("--ScopedAuthority:Roots:" + ownerAppointment.ToString("N") + ":StaffId=BV-A999");
                settings.Add("--ScopedAuthority:Roots:" + ownerAppointment.ToString("N") + ":Role=Owner");
                settings.Add("--ScopedAuthority:Roots:" + ownerAppointment.ToString("N") + ":Scope=*");
                settings.Add("--ScopedAuthority:Roots:" + ownerAppointment.ToString("N") + ":ValidFrom=" +
                    clock.GetUtcNow().AddHours(-1).ToString("O"));
                settings.Add("--ScopedAuthority:Roots:" + ownerAppointment.ToString("N") + ":ValidUntil=" +
                    clock.GetUtcNow().AddYears(1).ToString("O"));
                settings.Add("--ScopedAuthority:People:BV-A999:AccountId=99");
                settings.Add("--ScopedAuthority:People:BV-A999:Scopes:0=*");
                settings.Add("--ScopedAuthority:People:BV-A100:AccountId=100");
                settings.Add("--ScopedAuthority:People:BV-A100:Scopes:0=*");
            }
            var app = BuildHost(settings, users, credentials, llm, journal, receipt, clock, useFakeLlm,
                realReceipt, receiptEndpoint, auditSql, auditSink);
            app.Urls.Add("http://127.0.0.1:0");
            await app.StartAsync();
            var address = new Uri(app.Services.GetRequiredService<IServer>()
                .Features.Get<IServerAddressesFeature>()!.Addresses.Single());
            var http = new HttpClient(new HttpClientHandler { UseProxy = false, AllowAutoRedirect = false })
            {
                BaseAddress = address,
                Timeout = TimeSpan.FromSeconds(15)
            };
            return new Harness(app, http, llm, journal, receipt, clock, work);
        }

        private static WebApplication BuildHost(List<string> settings, MemoryRepository users,
            MemoryAuthenticators credentials, FakeLlm llm, MemoryJournal journal, FakeReceipt receipt,
            MutableClock clock, bool useFakeLlm, bool realReceipt, string? receiptEndpoint,
            IPatientAssistantAuditSqlExecutor? auditSql, IPatientAssistantAuditSink? auditSink) =>
            ApiHost.Build([.. settings], users, clock, credentials,
                testProtector: new MfaSecretProtector(RandomNumberGenerator.GetBytes(32)),
                configureTestServices: services =>
                {
                    if (useFakeLlm)
                        services.AddSingleton<IPatientAssistantLlmClient>(llm);
                    services.AddSingleton<IAuditJournal>(journal);
                    services.AddSingleton<IStartupFilter, PrivateSocketTestFilter>();
                    if (auditSql is not null)
                        services.AddSingleton(auditSql);
                    if (auditSink is not null)
                        services.AddSingleton<IPatientAssistantAuditSink>(auditSink);
                    if (realReceipt)
                    {
                        services.AddSingleton<IHttpClientFactory>(_ => new FixedHttpClientFactory(new Uri(receiptEndpoint!)));
                        services.AddSingleton<IReceiptService, ReceiptService>();
                    }
                    else
                        services.AddSingleton<IReceiptService>(receipt);
                });

        public async Task<(HttpResponseMessage Response, PatientLoginResponse Login)> Login(string identifier, string password)
        {
            var response = await Send(HttpMethod.Post, "/api/patient/auth/login", JsonSerializer.Serialize(new { identifier, password }));
            var login = (await response.Content.ReadFromJsonAsync<PatientLoginResponse>())
                ?? throw new InvalidOperationException("Patient login returned an empty body.");
            return (response, login);
        }

        public async Task<PatientProfile> Profile(string token) =>
            (await (await Send(HttpMethod.Get, "/api/patient/me", token: token))
                .Content.ReadFromJsonAsync<PatientProfileResponse>())?.Patient
            ?? throw new InvalidOperationException("Patient profile was not returned.");

        public async Task<HttpResponseMessage> Send(HttpMethod method, string path, string? json = null, string? token = null)
        {
            using var request = new HttpRequestMessage(method, path);
            if (json is not null)
                request.Content = new StringContent(json, Encoding.UTF8, "application/json");
            if (token is not null)
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            if (path.StartsWith("/api/admin/", StringComparison.OrdinalIgnoreCase))
                request.Headers.Add(PrivateSocketTestFilter.Header, "private");
            return await Http.SendAsync(request);
        }

        public string CreateStaffToken(int accountId = 99)
        {
            var users = App.Services.GetRequiredService<IUserRepository>();
            var user = users.FindAsync(accountId == 100 ? "BV-A100" : "BV-A999").GetAwaiter().GetResult()!;
            var credentials = App.Services.GetRequiredService<IAuthenticatorRepository>();
            var authenticator = credentials.Get(user.UserId).GetAwaiter().GetResult()!;
            return App.Services.GetRequiredService<SessionStore>().Create(user.StaffId,
                AuthenticatorService.SessionVersion(user, authenticator))!.Value.Token;
        }

        public Task<Guid> CreateOwnerAppointment() =>
            Task.FromResult(new Guid("aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee"));

        public async Task<Guid> IssueAccessAuditor(string ownerToken, Guid ownerAppointment)
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, "/api/admin/authority/appointments");
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ownerToken);
            request.Headers.Add("X-Authority-Appointment", ownerAppointment.ToString("N"));
            request.Headers.Add(PrivateSocketTestFilter.Header, "private");
            request.Content = JsonContent.Create(new
            {
                targetStaffId = "BV-A100",
                role = "AccessAuditor",
                capabilities = "AuditAccess",
                delegable = "None",
                scope = "*",
                kind = "Appointment",
                validUntil = Clock.GetUtcNow().AddYears(1)
            });
            using var response = await Http.SendAsync(request);
            Check(response.StatusCode is HttpStatusCode.Created,
                "Scoped owner can issue an AccessAuditor appointment");
            var body = await response.Content.ReadFromJsonAsync<JsonElement>();
            return body.GetProperty("id").GetGuid();
        }

        public async Task<EvidenceSubmission[]> AwaitAuditEvents(Guid requestId)
        {
            await Receipt.Outcome(requestId).Task.WaitAsync(TimeSpan.FromSeconds(5));
            return Receipt.Confirmed.Where(item => item.RequestId == requestId).ToArray();
        }

        public async ValueTask DisposeAsync()
        {
            Http.Dispose();
            await App.StopAsync();
            await App.DisposeAsync();
            if (Directory.Exists(workDirectory)) Directory.Delete(workDirectory, recursive: true);
        }
    }

    private sealed class FakeLlm : IPatientAssistantLlmClient
    {
        private int answerSequence;
        public string GuardContent { get; set; } = """{"topicClass":"symptoms","allowed":true}""";
        public string AnswerContent { get; set; } = "Synthetic patient assistant response.";
        public bool ThrowAnswer { get; set; }
        public bool UseAnswerResponseIdOverride { get; set; }
        public string? AnswerResponseIdOverride { get; set; }
        public bool Unavailable { get; set; }
        public int ClassificationCalls => GuardInputs.Count;
        public int AnswerCalls => Answers.Count;

        public sealed class GuardPause
        {
            public TaskCompletionSource Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
            public TaskCompletionSource Resume { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        }

        private GuardPause? nextPause;
        public GuardPause PauseNextGuard() => nextPause = new();
        public ConcurrentQueue<(string SystemPrompt, IReadOnlyList<PatientAssistantChatTurn> PriorTurns)> Answers { get; } = new();
        public ConcurrentQueue<string> GuardInputs { get; } = new();

        public async Task<MistralChatResult?> ClassifyAsync(string wrappedUserMessage, CancellationToken cancellationToken)
        {
            GuardInputs.Enqueue(wrappedUserMessage);
            if (Interlocked.Exchange(ref nextPause, null) is { } pause)
            {
                pause.Entered.TrySetResult();
                await pause.Resume.Task.WaitAsync(TimeSpan.FromSeconds(12), cancellationToken);
            }
            return Unavailable ? null : new("chatcmpl-Guard01", GuardContent);
        }

        public Task<MistralChatResult?> AnswerAsync(string systemPrompt,
            IReadOnlyList<PatientAssistantChatTurn> priorTurns, string wrappedUserMessage, CancellationToken cancellationToken)
        {
            Answers.Enqueue((systemPrompt, priorTurns.ToArray()));
            if (ThrowAnswer) throw new OperationCanceledException("Synthetic answer cancellation.");
            string? responseId = UseAnswerResponseIdOverride
                ? AnswerResponseIdOverride
                : $"chatcmpl-Answer{Interlocked.Increment(ref answerSequence)}";
            return Task.FromResult<MistralChatResult?>(new(responseId, AnswerContent));
        }
    }

    private sealed class FakeReceipt(bool fail) : IReceiptService
    {
        private readonly ConcurrentDictionary<Guid, TaskCompletionSource> outcomes = new();
        public TaskCompletionSource Outcome(Guid id) =>
            outcomes.GetOrAdd(id, _ => new(TaskCreationOptions.RunContinuationsAsynchronously));
        public ConcurrentQueue<EvidenceSubmission> Confirmed { get; } = new();

        public Task SubmitAndVerifyAsync(EvidenceSubmission item, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            if (fail) throw new InvalidDataException("Synthetic receipt rejection.");
            Confirmed.Enqueue(item);
            if (EventType(item) == "outcome") Outcome(item.RequestId).TrySetResult();
            return Task.CompletedTask;
        }
    }

    private sealed class MemoryJournal : IAuditJournal
    {
        private readonly ConcurrentDictionary<Guid, EvidenceSubmission> items = new();
        public Task AppendAsync(EvidenceSubmission item, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            items.TryAdd(item.EventId, item);
            return Task.CompletedTask;
        }
        public Task AcknowledgeAsync(Guid eventId, CancellationToken token) => Task.CompletedTask;
        public Task<PendingBatch> PendingAsync(Guid? after, CancellationToken token) =>
            Task.FromResult(new PendingBatch(items.Values.ToList(), null));
    }
}
