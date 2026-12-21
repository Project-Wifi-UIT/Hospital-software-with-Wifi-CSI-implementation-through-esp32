using HospitalUsers.Models;
using HospitalUsers.Services;
using HospitalUsers.UI;

namespace HospitalUsers.Forms;

internal sealed class ClinicalPermissionsForm : Form
{
    private static readonly string[] PermissionCodes = ["Read", "Write", "ReadImaging", "LinkImaging", "Update", "ReadHistory"];
    private static readonly string[] PermissionLabels = ["Xem quan sát", "Tạo quan sát", "Xem ảnh", "Liên kết ảnh", "Sửa hồ sơ", "Xem lịch sử"];
    private readonly HospitalApiClient api;
    private readonly TextBox staff = new() { PlaceholderText = "Mã nhân viên", Width = 145 };
    private readonly TextBox patient = new() { PlaceholderText = "Mã bệnh nhân FHIR", Width = 190 };
    private readonly Dictionary<string, CheckBox> rights = new(StringComparer.Ordinal);
    private readonly DateTimePicker expires = new() { Format = DateTimePickerFormat.Custom, CustomFormat = "dd/MM/yyyy HH:mm", Width = 160 };
    private readonly ComboBox revokeType = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 152 };
    private readonly Label status = new() { AutoSize = true, MaximumSize = new Size(610, 0) };
    private readonly TextBox attributes = new() { ReadOnly = true, Multiline = true, Height = 95, Width = 608, ScrollBars = ScrollBars.Vertical };
    private readonly FlowLayoutPanel actions = new() { AutoSize = true, Width = 610 };
    private (string Patient, string Staff)? loaded;
    private int revision;

    public ClinicalPermissionsForm(HospitalApiClient api)
    {
        this.api = api;
        Text = "Quản lý quyền hồ sơ và phòng bệnh";
        ClientSize = new Size(650, 410);
        MinimumSize = new Size(650, 435);
        StartPosition = FormStartPosition.CenterParent;
        Font = UiTheme.Body;
        BackColor = UiTheme.CanvasBg;
        var content = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, WrapContents = false, Dock = DockStyle.Fill, AutoScroll = true, Padding = new Padding(16), BackColor = UiTheme.CanvasBg };
        var subject = new FlowLayoutPanel { AutoSize = true };
        subject.Controls.AddRange([staff, patient]);
        content.Controls.Add(subject);
        var permissions = new FlowLayoutPanel { AutoSize = true, Width = 610 };
        for (int index = 0; index < PermissionCodes.Length; index++)
        {
            var checkbox = new CheckBox { Text = PermissionLabels[index], AutoSize = true };
            rights[PermissionCodes[index]] = checkbox;
            permissions.Controls.Add(checkbox);
        }
        content.Controls.Add(permissions);
        var when = new FlowLayoutPanel { AutoSize = true };
        when.Controls.AddRange([new Label { AutoSize = true, Text = "Hết hạn" }, expires,
            new Label { AutoSize = true, Text = "Quyền cần thu hồi" }, revokeType]);
        revokeType.Items.AddRange(PermissionLabels);
        revokeType.SelectedIndex = 0;
        expires.Value = DateTime.Now.AddDays(30);
        content.Controls.Add(when);
        content.Controls.Add(actions);
        content.Controls.Add(status);
        content.Controls.Add(new Label { Text = "Thuộc tính để AA cấp khóa", AutoSize = true });
        content.Controls.Add(attributes);
        Controls.Add(content);

        AddButton("Tải quyền", async () =>
        {
            var pair = Subject;
            if (ShowGrant(await api.GetClinicalGrantAsync(pair.Patient, pair.Staff))) loaded = pair;
        });
        AddButton("Lưu quyền", async () =>
        {
            var pair = Subject;
            if (loaded != pair) { status.Text = "Hãy tải quyền của đúng bác sĩ và bệnh nhân trước khi lưu."; return; }
            var grant = new ClinicalGrant(new DateTimeOffset(expires.Value), IsChecked("Write"), IsChecked("Read"),
                IsChecked("LinkImaging"), IsChecked("ReadImaging"), IsChecked("Update"), IsChecked("ReadHistory"));
            ShowGrant(await api.SaveClinicalGrantAsync(pair.Patient, pair.Staff, new(grant, revision)));
        });
        AddButton("Chỉ thu hồi quyền", () => RevokeAsync(false));
        AddButton("Thu hồi kèm đổi khóa", () => RevokeAsync(true));
        AddButton("Bỏ phân phòng điều dưỡng", async () =>
        {
            var result = await api.UnassignNurseRoomAsync(Subject.Staff);
            status.Text = result.Error ?? result.Value?.Message;
        });
        AddButton("Lấy thuộc tính cấp khóa", async () =>
        {
            attributes.Clear();
            var result = await api.GetClinicalKeyPlanAsync(Subject.Staff);
            if (result.Value is null) { status.Text = result.Error; return; }
            attributes.Text = string.Join(" ", result.Value.Attributes);
            status.Text = result.Value.Attributes.Length == 0 ? "Bác sĩ hiện chưa có thuộc tính đọc hồ sơ." : "Đã lấy thuộc tính đang có hiệu lực.";
        });
    }

    private (string Patient, string Staff) Subject => (patient.Text.Trim(), staff.Text.Trim());
    private bool IsChecked(string permission) => rights[permission].Checked;

    private async Task RevokeAsync(bool rotate)
    {
        string permission = PermissionCodes[revokeType.SelectedIndex];
        if (rotate && permission is not ("Read" or "ReadImaging"))
        { status.Text = "Đổi khóa áp dụng khi thu quyền xem quan sát hoặc xem ảnh."; return; }
        var pair = Subject;
        if (rotate && MessageBox.Show(this, $"Thu hồi quyền và đổi khóa cho {pair.Patient}? Các bản cũ có thể tạm thời chưa mở được.",
                "Thu hồi kèm đổi khóa", MessageBoxButtons.YesNo) != DialogResult.Yes) return;
        if (ShowGrant(await api.RevokeClinicalGrantAsync(pair.Patient, pair.Staff, new(permission, rotate))))
            loaded = pair;
    }

    private bool ShowGrant((ClinicalGrantView? Value, string? Error) result)
    {
        if (result.Value is not { } view) { status.Text = result.Error; return false; }
        revision = view.Revision;
        foreach (var (permission, checkbox) in rights) checkbox.Checked = view.Grant.Allows(permission);
        var end = view.Grant.ExpiresAt?.LocalDateTime ?? DateTime.Now.AddDays(30);
        expires.Value = end < expires.MinDate ? expires.MinDate : end > expires.MaxDate ? expires.MaxDate : end;
        status.Text = $"Quan sát v{view.Observation.Version} · Ảnh v{view.Imaging.Version}";
        if (view.Observation.Pending || view.Imaging.Pending)
            status.Text += " · Đang chờ đổi khóa. " + (view.Observation.Error ?? view.Imaging.Error ?? "");
        return true;
    }

    private void AddButton(string text, Func<Task> action)
    {
        var button = new Button { Text = text, AutoSize = true, Padding = new Padding(8, 3, 8, 3), Margin = new Padding(0, 0, 8, 6) };
        UiTheme.StyleFlatButton(button, text.Contains("Thu hồi") ? HospitalButtonVariant.Danger : text == "Lưu quyền" ? HospitalButtonVariant.Primary : HospitalButtonVariant.Secondary);
        button.Click += async (_, _) =>
        {
            actions.Enabled = false;
            staff.Enabled = patient.Enabled = false;
            try { await action(); }
            finally { actions.Enabled = true; staff.Enabled = patient.Enabled = true; }
        };
        actions.Controls.Add(button);
    }
}
