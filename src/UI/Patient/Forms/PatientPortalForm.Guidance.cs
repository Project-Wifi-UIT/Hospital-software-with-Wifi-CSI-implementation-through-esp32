using System.Text.RegularExpressions;
using HospitalUsers.Models;

namespace HospitalUsers.Forms;

public partial class PatientPortalForm
{
    private Panel? activeAssistantActions;

    // Labels display plain text. Keep user drafts and outbound action messages untouched.
    private static string AssistantPlainText(string? value)
    {
        const RegexOptions options = RegexOptions.Multiline | RegexOptions.NonBacktracking;
        string text = Regex.Replace(value ?? "", @"!?\[([^\]\r\n]+)\]\([^\r\n)]*\)", "$1", options);
        text = Regex.Replace(text, @"^[ \t]*(?:#{1,6}|>)[ \t]+", "", options);
        text = Regex.Replace(text, @"^[ \t]*[-*+][ \t]+", "• ", options);
        text = text.Replace("**", "").Replace("__", "");
        text = Regex.Replace(text, @"\*([^*\r\n]+)\*", "$1", options);
        text = Regex.Replace(text, @"\b_([^_\r\n]+)_\b", "$1", options);
        return text.Replace("~~", "").Replace("`", "").Trim();
    }

    private static string WithoutDisclaimer(string? value, string disclaimer)
    {
        string text = AssistantPlainText(value);
        return disclaimer.Length == 0 ? text : text.Replace(disclaimer, "", StringComparison.OrdinalIgnoreCase).Trim();
    }

    private void AddAssistantContent(List<Control> lines, PatientAssistantResponse result)
    {
        void Field(string name, string text, bool heading = false)
        {
            var label = AssistantLabel(text, heading ? Blue : Navy, heading);
            label.Name = name;
            label.AccessibleName = text;
            lines.Add(label);
        }

        // The legacy message can repeat the entire structured answer.
        string disclaimer = AssistantPlainText(result.Disclaimer);
        string question = WithoutDisclaimer(result.Clarification?.Question, disclaimer);
        if (question.Length > 0)
        {
            Field("lblAssistantClarification", question, true);
            Field("lblAssistantReplyHint", "Bạn có thể nhập câu trả lời vào ô câu hỏi.");
        }
        else if (result.GuidanceCard is { } card && DepartmentCatalog.Find(card.DepartmentCode)?.Card is { } reference)
        {
            Field("lblGuidanceDepartment", AssistantPlainText(card.DepartmentName), true);
            Field("lblGuidanceSimulation", "Dữ liệu mô phỏng • Chỉ dùng để tham khảo");
            Field("lblGuidanceLocation", $"Vị trí: {AssistantPlainText(card.Location)}");
            Field("lblGuidanceHours", $"Giờ làm việc: {AssistantPlainText(card.Hours)}");
            var services = reference.Services.Intersect(card.Services ?? [], StringComparer.OrdinalIgnoreCase).ToArray();
            if (services.Length > 0)
                Field("lblGuidanceServices", "Dịch vụ đã xác minh:\n• " + string.Join("\n• ", services));
            Field("lblGuidanceDirections", $"Đường đi: {AssistantPlainText(card.Directions)}");
            string note = WithoutDisclaimer(card.Note, disclaimer);
            if (note.Length > 0) Field("lblGuidanceNote", $"Lưu ý: {note}");
        }
        else if (WithoutDisclaimer(result.Message, disclaimer) is { Length: > 0 } message)
            Field("lblAssistantMessage", message);

        if (disclaimer.Length > 0) lines.Add(DisclaimerStrip(disclaimer));
        if (result.QuickActions is not { Count: > 0 } actions) return;

        var panel = new Panel
        {
            Name = "pnlAssistantActions", AccessibleName = question.Length > 0 ? "Câu trả lời gợi ý" : "Bước tiếp theo",
            Dock = DockStyle.Top, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink
        };
        foreach (var action in actions)
        {
            if (action is null || string.IsNullOrWhiteSpace(action.Message)) continue;
            string caption = AssistantPlainText(action.Label);
            if (caption.Length == 0) continue;
            int index = panel.Controls.Count;
            var button = new Button
            {
                Name = $"btnAssistantQuickAction{index}", Text = caption, AccessibleName = caption,
                AccessibleDescription = "Gửi câu hỏi: " + action.Message, TabIndex = index,
                Dock = DockStyle.Top, UseMnemonic = false, ForeColor = Navy, BackColor = Color.White,
                FlatStyle = FlatStyle.Flat, TextAlign = ContentAlignment.MiddleLeft
            };
            button.FlatAppearance.BorderColor = Blue;
            button.Click += async (_, _) =>
            {
                if (activeAssistantActions != panel || panel.IsDisposed || !button.Enabled) return;
                await SendAssistantMessageAsync(action.Message, fromInput: false);
            };
            panel.Controls.Add(button);
            button.BringToFront();
        }
        if (panel.Controls.Count == 0)
        {
            panel.Dispose();
            return;
        }
        activeAssistantActions = panel;
        var heading = AssistantLabel(panel.AccessibleName, Blue, true);
        heading.Name = "lblAssistantActions";
        panel.Controls.Add(heading);
        heading.SendToBack();
        lines.Add(panel);
    }

    private void SizeAssistantActions(int width)
    {
        if (activeAssistantActions is null) return;
        foreach (var button in activeAssistantActions.Controls.OfType<Button>())
        {
            button.Padding = ScalePadding(8, 3, 8, 3);
            int available = Math.Max(ScalePx(80), width - button.Padding.Horizontal - ScalePx(16));
            int height = TextRenderer.MeasureText(button.Text, button.Font, new Size(available, int.MaxValue),
                TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix).Height;
            button.Height = Math.Max(ScalePx(38), height + ScalePx(18));
        }
    }

    private void RetireAssistantActions()
    {
        var panel = activeAssistantActions;
        activeAssistantActions = null;
        panel?.Dispose();
    }
}
