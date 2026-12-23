using HospitalUsers.Models;

namespace HospitalApi;

internal static class DepartmentRoutingEngine
{
    private const string Demo = "Dữ liệu mô phỏng";
    private const string Question = "Bạn muốn tìm khoa nào hoặc cần hỗ trợ về vấn đề gì?";
    private static readonly AssistantQuickAction[] Choices =
    [
        new("Tìm Khoa Da liễu", "Khoa Da liễu ở đâu?"),
        new("Tìm Khoa Tai Mũi Họng", "Khoa Tai Mũi Họng ở đâu?"),
        new("Quầy Tiếp nhận", "Quầy Tiếp nhận ở đâu?")
    ];

    // Match the whole destination. Extra qualifiers may name a different, unsupported service.
    private static readonly string[] NavigationPhrases =
    [
        "toi muon", "toi can", "toi dang", "xin hoi", "cho toi hoi", "cho minh hoi", "vui long",
        "cho toi", "giup toi", "giup minh", "huong dan", "chi duong", "duong di", "lam sao de", "cach di",
        "tu cong chinh", "di den", "di toi", "tim", "den", "toi", "nam o dau", "o dau", "o cho nao",
        "nhu the nao", "the nao", "vi tri", "dia chi", "nam", "o tang may", "o tang nao", "tang may", "tang nao",
        "phong nao", "khu nao", "gio lam viec", "gio mo cua", "mo cua luc may gio", "may gio",
        "gio kham", "gio tham benh", "gio tham", "tham benh", "kham", "dich vu", "co", "khong",
        "where is", "how to get to", "please", "a", "voi", "duoc", "o", "cho biet", "minh muon",
        "xin", "hoi", "di", "nao", "mo cua", "dong cua", "luc", "tu", "la", "bao nhieu", "cho minh", "giup",
        "toa nha", "co the", "ban", "xin cho biet", "minh can", "duong den"
    ];

    private static string Tokens(string input) => PatientAssistantGuard.NormalizeToAsciiTokens(input);

    private static bool Names(string text, string name)
    {
        string target = Tokens(name);
        if (!text.Contains(target, StringComparison.Ordinal)) return false;
        string rest = text.Replace(target, " ", StringComparison.Ordinal);
        foreach (var phrase in NavigationPhrases)
            rest = rest.Replace($" {phrase} ", " ", StringComparison.Ordinal);
        return string.IsNullOrWhiteSpace(rest);
    }

    private static bool NamesDestination(string part)
    {
        string text = Tokens(part);
        return NamedDepartment(text) != null ||
            DepartmentCatalog.Landmarks.Any(place => Names(text, place.Name)) ||
            text.Contains(" where is ", StringComparison.Ordinal);
    }

    private static bool AsksWhere(string message)
    {
        // Folding accents here would turn anatomical phrases such as "ở đầu gối" into "ở đâu".
        string words = PatientAssistantGuard.NormalizeDiacriticTokens(message);
        return words.Contains(" ở đâu ", StringComparison.Ordinal) ||
            words.Contains(" o dau ", StringComparison.Ordinal);
    }

    private static bool HasOrder(string text) =>
        (text.Contains(" da co phieu chi dinh ") || text.Contains(" bac si da chi dinh ")) &&
        !text.Contains(" chua ") && !text.Contains(" khong ");

    private static bool Permitted(string code, string text, bool symptoms) => code switch
    {
        "HOI_SUC" => !symptoms && (text.Contains(" gio tham ") || text.Contains(" tham benh ")),
        "CHAN_DOAN_HINH_ANH" => HasOrder(text),
        _ => true
    };

    private static DepartmentDefinition? NamedDepartment(string text)
    {
        bool ordered = HasOrder(text);
        if (ordered)
            text = text.Replace(" da co phieu chi dinh ", " ").Replace(" bac si da chi dinh ", " ");
        var destination = DepartmentCatalog.All.FirstOrDefault(d => d.Card != null &&
            (Names(text, d.Summary.DisplayName) || Names(text, d.Summary.Name) ||
             d.Card.Services.Any(service => Names(text, service))));
        if (destination == null && ordered && new[] { "chup mri", "chup ct", "chup x quang", "sieu am" }.Any(s => Names(text, s)))
            return DepartmentCatalog.Find("CHAN_DOAN_HINH_ANH");
        return destination;
    }

    // The caller consumes the pending question for this patient and conversation.
    internal static PatientAssistantOutcome Resolve(PatientAssistantOutcome outcome, GuardClassification guard,
        string message, bool clarificationConsumed = false)
    {
        string text = Tokens(message);
        bool Has(params string[] phrases) => phrases.Any(p => text.Contains($" {p} ", StringComparison.Ordinal));
        bool symptoms = guard.PromptTopicClass == PatientAssistantPromptTopics.Symptoms;
        outcome = outcome with { Disclaimer = symptoms ? PatientAssistantCopy.ClinicianDisclaimerVi : null };

        PatientAssistantOutcome At(DepartmentCatalog.Landmark place) => outcome with
        {
            RouteKind = place == DepartmentCatalog.Reception ? "reception" : "landmark",
            Message = $"{Demo} — {place.Name}\n{place.Location}\n{place.Hours}\n{place.Directions}"
        };
        PatientAssistantOutcome Fallback() => At(DepartmentCatalog.Reception);
        PatientAssistantOutcome Clarify(IReadOnlyList<AssistantQuickAction>? options = null)
        {
            if (clarificationConsumed) return Fallback();
            var actions = options ?? Choices;
            return outcome with
            {
                Message = $"{Demo} — {Question}\n{string.Join(" • ", actions.Select(c => c.Label))}",
                RouteKind = "clarification",
                Clarification = new(Question),
                QuickActions = actions
            };
        }

        if (Has("cntt", "cong nghe thong tin")) return Fallback();
        foreach (var place in DepartmentCatalog.Landmarks)
            if (Names(text, place.Name)) return At(place);

        if (guard.NeedsClarification)
        {
            // A conjunction alone does not turn a symptom list into a choice of destinations.
            // Unnamed concerns still pass through the restricted-service checks below.
            var alternatives = text.Split([" hay ", " hoac ", " va ", " or "], StringSplitOptions.None);
            if (alternatives.Length > 1 && (!symptoms || AsksWhere(message) || alternatives.Any(NamesDestination)))
            {
                var codes = new HashSet<string>();
                foreach (var alternative in alternatives)
                {
                    string part = Tokens(alternative);
                    var code = NamedDepartment(part)?.Summary.Code;
                    if (code == null || !Permitted(code, part, symptoms))
                        return Fallback();
                    codes.Add(code);
                }
                if (codes.Count < 2 || (guard.DepartmentCode != null && !codes.Contains(guard.DepartmentCode)))
                    return Fallback();

                // A bare department name cannot carry a visiting-hours or imaging-order qualifier.
                if (codes.Any(code => !Permitted(code, string.Empty, symptoms))) return Clarify();
                return Clarify(codes.Select(code => DepartmentCatalog.Find(code)!.Summary.DisplayName)
                    .Select(name => new AssistantQuickAction(name, $"{name} ở đâu?")).ToArray());
            }
        }

        var destination = NamedDepartment(text);
        if (guard.DepartmentCode != null && guard.DepartmentCode != destination?.Summary.Code)
            return Fallback();

        if (destination == null)
        {
            if (guard.IntentCode == "IMAGING_ORDERED" ||
                Has("dich vu", "phong kham", "trung tam", "chup", "sieu am", "mri", "ct", "x quang",
                "hoi suc", "icu", "chan doan hinh anh", "xet nghiem", "laser", "tham my", "triet long",
                "service", "department", "clinic") ||
                (Has("khoa") && !Has("khoa nao", "khoa gi", "khoa phu hop")))
                return Fallback();

            if (!symptoms)
            {
                bool vague = Has("where should i go", "di dau", "di den dau", "khoa nao", "khoa gi") ||
                    text.Trim() is "chi duong" or "toi can chi duong" or "toi can ho tro";
                return guard.NeedsClarification || vague ? Clarify() : Fallback();
            }

            if (guard.NeedsClarification) return Clarify();
            // Keep the past marker "đã" distinct from skin ("da") only for symptom matching.
            string symptomText = Tokens(PatientAssistantGuard.NormalizeDiacriticTokens(message)
                .Replace(" đã ", " từng ", StringComparison.Ordinal));
            bool SkinPhrase(params string[] phrases) => phrases.Any(p => symptomText.Contains($" {p} ", StringComparison.Ordinal));
            bool eyeItch = (Has("ngua") && Has("mat")) || Has("itchy eye", "itchy eyes");
            bool skin = (!eyeItch && (symptomText.StartsWith(" da bi ngua ", StringComparison.Ordinal) ||
                symptomText.StartsWith(" da ngua ", StringComparison.Ordinal) ||
                SkinPhrase("vung da bi ngua", "vung da ngua", "lan da bi ngua", "lan da ngua"))) ||
                SkinPhrase("ngua da", "noi man", "man do", "phat ban", "noi ban",
                "noi mun", "mun trung ca", "kich ung da", "da kho", "man ngua",
                "da hoi kho chiu", "da kho chiu", "itchy skin", "mild rash", "skin rash", "mild skin concern");
            if ((skin && (eyeItch || guard.IntentCode is not (null or "SKIN_CONCERN"))) ||
                (guard.IntentCode == "SKIN_CONCERN" && !skin))
                return Clarify();
            string? intent = skin ? "SKIN_CONCERN" : guard.IntentCode;
            if (intent == null || intent == "GENERAL_VISIT" && !Has("kham tong quat", "kham noi", "sot nhe",
                "ho nhe", "ho khan", "met moi", "general checkup", "mild cough", "mild fever"))
                return Clarify();
            destination = DepartmentCatalog.All.SingleOrDefault(d => d.IntentCodes.Contains(intent));
        }

        if (destination?.Card is not { } card || !destination.Summary.PatientCare) return Fallback();
        if (!Permitted(card.DepartmentCode, text, symptoms)) return Fallback();

        return outcome with
        {
            RouteKind = "department",
            GuidanceCard = card,
            Message = $"{Demo} — {card.DepartmentName}\n{card.Location}\n{card.Hours}\n" +
                $"{string.Join(" • ", card.Services)}\n{card.Directions}\n{card.Note}"
        };
    }
}
