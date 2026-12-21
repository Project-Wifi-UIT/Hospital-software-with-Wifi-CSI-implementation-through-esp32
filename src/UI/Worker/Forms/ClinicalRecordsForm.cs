using System.Security.Cryptography;
using System.Text.Json;
using HospitalUsers.DTOs.FhirObservation;
using HospitalUsers.Models;
using HospitalUsers.Security;
using HospitalUsers.Services;
using HospitalUsers.UI;

namespace HospitalUsers.Forms;

internal sealed class ClinicalRecordsForm : Form
{
    private readonly HospitalApiClient api;
    private readonly ClinicalCryptography crypto = new(Environment.GetEnvironmentVariable("HOSPITAL_ABE_TOOL") ?? ClinicalCryptography.DefaultTool);
    private readonly TextBox patient = new() { Dock = DockStyle.Fill };
    private readonly TextBox study = new() { Dock = DockStyle.Fill };
    private readonly TextBox record = new() { Dock = DockStyle.Fill };
    private readonly TextBox instance = new() { Dock = DockStyle.Fill };
    private readonly TextBox output = new() { Dock = DockStyle.Fill, ReadOnly = true, Multiline = true, ScrollBars = ScrollBars.Vertical };
    private readonly Label status = new() { AutoSize = true, MaximumSize = new Size(560, 0) };
    private readonly FlowLayoutPanel buttons = new() { AutoSize = true, Dock = DockStyle.Fill };
    private readonly Button copySupport = new() { Text = "Sao chép thông tin hỗ trợ", AutoSize = true, Visible = false };
    private ClinicalSupportDetails? supportDetails;
    private bool busy;

    public ClinicalRecordsForm(HospitalApiClient api, Func<DoctorObservationInputDto> observation)
    {
        this.api = api;
        Text = "Hồ sơ bảo mật";
        StartPosition = FormStartPosition.CenterParent;
        ClientSize = new Size(680, 530);
        MinimumSize = new Size(580, 430);
        Font = UiTheme.Body;
        BackColor = UiTheme.CanvasBg;
        patient.Text = observation().PatientId ?? "";
        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(16), ColumnCount = 2, BackColor = UiTheme.CanvasBg };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        AddField(layout, 0, "Mã bệnh nhân FHIR", patient);
        AddField(layout, 1, "Study Instance UID", study);
        AddField(layout, 2, "Mã hồ sơ bảo mật", record);
        AddField(layout, 3, "SOP Instance UID", instance);
        AddButton("Lưu quan sát đang nhập", async () => SetSaved(await api.SaveClinicalObservationAsync(observation() with { PatientId = patient.Text.Trim() })));
        AddButton("Liên kết ảnh Orthanc", async () => SetSaved(await api.LinkImagingStudyAsync(new(patient.Text.Trim(), study.Text.Trim()))));
        AddButton("Mở hồ sơ FHIR", async () => await OpenAsync(dicom: false));
        AddButton("Lưu ảnh DICOM", async () => await OpenAsync(dicom: true));
        AddButton("Sửa hồ sơ", EditAsync);
        AddButton("Xem lịch sử", HistoryAsync);
        copySupport.Click += (_, _) =>
        {
            if (supportDetails is null) return;
            try { Clipboard.SetText(supportDetails.ClipboardText); }
            catch (System.Runtime.InteropServices.ExternalException)
            {
                MessageBox.Show(this, supportDetails.ClipboardText, "Thông tin hỗ trợ");
            }
        };
        buttons.Controls.Add(copySupport);
        layout.Controls.Add(buttons, 0, 4);
        layout.SetColumnSpan(buttons, 2);
        layout.Controls.Add(status, 0, 5);
        layout.SetColumnSpan(status, 2);
        layout.Controls.Add(output, 0, 6);
        layout.SetColumnSpan(output, 2);
        for (int row = 0; row < 6; row++) layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        Controls.Add(layout);
        FormClosing += (_, args) => args.Cancel = busy;
    }

    private static void AddField(TableLayoutPanel layout, int row, string text, TextBox field)
    {
        layout.Controls.Add(new Label { Text = text, AutoSize = true, Anchor = AnchorStyles.Left }, 0, row);
        layout.Controls.Add(field, 1, row);
    }

    private void AddButton(string text, Func<Task> action)
    {
        var button = new Button { Text = text, AutoSize = true, Padding = new Padding(8, 3, 8, 3), Margin = new Padding(0, 0, 8, 6) };
        UiTheme.StyleFlatButton(button, text.StartsWith("Lưu quan sát") ? HospitalButtonVariant.Primary : HospitalButtonVariant.Secondary);
        button.Click += async (_, _) =>
        {
            busy = true;
            buttons.Enabled = false;
            supportDetails = null;
            copySupport.Visible = false;
            status.Text = "Đang xử lý…";
            try { await action(); }
            catch (System.ComponentModel.Win32Exception) { status.Text = "Chưa tìm thấy công cụ CP-ABE trên máy này."; }
            catch (Exception ex) when (ex is CryptographicException or IOException or UnauthorizedAccessException or JsonException or OperationCanceledException)
            { status.Text = "Không thể mở hồ sơ. Hãy kiểm tra khóa CP-ABE và thử lại."; }
            finally
            {
                busy = false;
                buttons.Enabled = true;
            }
        };
        buttons.Controls.Add(button);
    }

    private void SetSaved((ClinicalSaved? Value, string? Error) result)
    {
        if (result.Value is { } saved) record.Text = saved.Id.ToString("N");
        status.Text = result.Error ?? "Đã lưu. Giữ lại mã hồ sơ để mở sau.";
    }

    private async Task OpenAsync(bool dicom)
    {
        output.Clear();
        if (!Guid.TryParse(record.Text.Trim(), out var id) || dicom && string.IsNullOrWhiteSpace(instance.Text))
        {
            status.Text = "Nhập mã hồ sơ và SOP Instance UID nếu tải DICOM.";
            return;
        }

        var result = dicom ? await api.GetDicomAsync(id, instance.Text.Trim()) : await api.GetClinicalRecordAsync(id, ShowSupport);
        if (result.Value is not { } envelope)
        {
            status.Text = result.Error;
            return;
        }

        var data = await OpenWithKeyAsync(envelope);
        if (data is null) return;
        try
        {
            if (!dicom)
            {
                ShowFhir(data);
                return;
            }

            using var save = new SaveFileDialog { Filter = "DICOM (*.dcm)|*.dcm", FileName = "anh.dcm", AddExtension = true };
            if (save.ShowDialog(this) != DialogResult.OK) { status.Text = "Đã hủy lưu ảnh."; return; }
            await File.WriteAllBytesAsync(save.FileName, data);
            status.Text = "Đã lưu ảnh DICOM đã giải mã.";
        }
        finally { CryptographicOperations.ZeroMemory(data); }
    }

    private async Task<byte[]?> OpenWithKeyAsync(ClinicalEnvelope envelope)
    {
        string? path = ClinicalKeyFile.Choose(this);
        if (path is null) { status.Text = "Đã hủy mở hồ sơ."; return null; }
        return await ClinicalKeyFile.OpenAsync(crypto, envelope, path, CancellationToken.None);
    }

    private void ShowFhir(byte[] data)
    {
        using var content = JsonDocument.Parse(data);
        output.Text = JsonSerializer.Serialize(content.RootElement, new JsonSerializerOptions { WriteIndented = true });
        status.Text = "Đã mở hồ sơ FHIR.";
    }

    private async Task EditAsync()
    {
        if (!Guid.TryParse(record.Text.Trim(), out var id)) { status.Text = "Nhập mã hồ sơ bảo mật."; return; }
        var result = await api.GetClinicalHeadAsync(id, ShowSupport);
        if (result.Value is not { CanUpdate: true } head) { status.Text = result.Error ?? "Cần có quyền đọc và sửa hồ sơ."; return; }
        var bytes = await OpenWithKeyAsync(head.Envelope);
        if (bytes is null) return;
        try
        {
            using var doc = JsonDocument.Parse(bytes);
            var observation = doc.RootElement;
            var text = observation.GetProperty("valueString").GetString() ?? "";
            var reference = observation.GetProperty("subject").GetProperty("reference").GetString() ?? "";
            var category = observation.GetProperty("code").GetProperty("text").GetString();
            var room = observation.TryGetProperty("note", out var note) && note.GetArrayLength() > 0
                ? note[0].GetProperty("text").GetString() : null;
            if (room?.StartsWith("Room: ", StringComparison.Ordinal) == true) room = room[6..];
            using var edit = VersionDialog($"Đính chính quan sát • Bản {head.Version}",
                new TextBox { Name = "amendment", Text = text, Multiline = true, Dock = DockStyle.Fill, ScrollBars = ScrollBars.Vertical }, "Lưu bản mới");
            if (edit.ShowDialog(this) != DialogResult.OK) { status.Text = "Đã hủy sửa hồ sơ."; return; }
            var draft = edit.Controls.Find("amendment", true).Single().Text;
            var saved = await api.CorrectClinicalRecordAsync(id, new(head.Version, new(reference.Split('/').Last(), draft, null, room, category)));
            output.Clear();
            status.Text = saved.Error ?? $"Đã lưu bản {saved.Value?.Number}.";
        }
        finally { CryptographicOperations.ZeroMemory(bytes); }
    }

    private void ShowSupport(ClinicalSupportDetails details)
    {
        supportDetails = details;
        copySupport.Visible = true;
    }

    private async Task HistoryAsync()
    {
        if (!Guid.TryParse(record.Text.Trim(), out var id)) { status.Text = "Nhập mã hồ sơ bảo mật."; return; }
        var result = await api.GetClinicalHistoryAsync(id);
        if (result.Value is not { Length: > 0 } versions) { status.Text = result.Error ?? "Hồ sơ chưa có lịch sử."; return; }
        using var list = new ListBox { Dock = DockStyle.Fill };
        foreach (var version in versions)
            list.Items.Add($"Bản {version.Number} · {version.Author ?? "Không rõ người lập"} · {version.SavedAt?.ToLocalTime():dd/MM/yyyy HH:mm}");
        list.SelectedIndex = versions.Length - 1;
        using var dialog = VersionDialog("Lịch sử hồ sơ", list, "Mở bản đã chọn");
        if (dialog.ShowDialog(this) != DialogResult.OK) { status.Text = "Đã đóng lịch sử."; return; }
        var chosen = await api.GetClinicalVersionAsync(id, versions[list.SelectedIndex].Number, ShowSupport);
        if (chosen.Value is not { } envelope) { status.Text = chosen.Error; return; }
        var data = await OpenWithKeyAsync(envelope);
        if (data is null) return;
        try { ShowFhir(data); }
        finally { CryptographicOperations.ZeroMemory(data); }
    }

    private static Form VersionDialog(string title, Control editor, string action)
    {
        var dialog = new Form { Text = title, ClientSize = new Size(580, 310), StartPosition = FormStartPosition.CenterParent };
        var submit = new Button { Text = action, DialogResult = DialogResult.OK, Dock = DockStyle.Bottom, Height = 35 };
        dialog.Controls.Add(editor);
        dialog.Controls.Add(submit);
        return dialog;
    }
}
