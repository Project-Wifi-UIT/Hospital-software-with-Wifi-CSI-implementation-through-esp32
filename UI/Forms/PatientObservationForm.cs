// Cua so danh cho Bac si gui thong tin, quan sat benh nhan va xem ket qua chuan FHIR R4
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using HospitalUsers.DTOs.FhirObservation;
using HospitalUsers.Models;
using HospitalUsers.Services;

namespace HospitalUsers.Forms;

public partial class PatientObservationForm : Form
{
    private const int MaxObservationBytes = 65536;
    private static readonly JsonSerializerOptions PrettyJsonOptions = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    private readonly User currentDoctor;
    private readonly IDoctorObservationService observationService;
    private readonly HospitalApiClient? apiClient;
    private string? lastFhirJson;

    // Khoi tao cua so voi ho so Bac si va dich vu gui quan sat FHIR
    public PatientObservationForm(User doctor, IDoctorObservationService service, HospitalApiClient? apiClient = null)
    {
        currentDoctor = doctor;
        observationService = service;
        this.apiClient = apiClient;

        InitializeComponent();

        string department = string.IsNullOrWhiteSpace(doctor.Department) ? "Chưa phân khoa" : doctor.Department;
        lblDoctorInfo.Text = $"Bác sĩ thực hiện: {doctor.FullName} (Mã: {doctor.StaffId} • {department})";
        btnXemCsiPhong.Visible = apiClient is not null;
        if (apiClient is not null)
        {
            var clinicalButton = new Button { Text = "Hồ sơ bảo mật", AutoSize = true, Anchor = AnchorStyles.Top | AnchorStyles.Right };
            pnlHeader.Controls.Add(clinicalButton);
            clinicalButton.Location = new Point(pnlHeader.ClientSize.Width - clinicalButton.PreferredSize.Width - 28, 14);
            clinicalButton.BringToFront();
            clinicalButton.Click += (_, _) =>
            {
                using var form = new ClinicalRecordsForm(apiClient, ReadObservation);
                form.ShowDialog(this);
            };
        }

        txtObservationData.TextChanged += (_, _) => UpdateByteCounter();
        btnGuiQuanSat.Click += async (_, _) => await SubmitAsync();
        btnXemCsiPhong.Click += async (_, _) => await LoadRoomCsiAsync();
        btnLamMoi.Click += (_, _) => ResetForm();
        btnSaoChepJson.Click += (_, _) => CopyJson();
        btnDong.Click += (_, _) => Close();
    }

    // Can chuan kich thuoc cua so theo man hinh va muc DPI khi hien thi
    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        AppForm.FitToWorkingArea(this, 880, 780, 680, 520, enlargeOnHiRes: true);
    }

    // Dien san du lieu mau phuc vu kiem thu tu dong va chup anh giao dien
    internal void FillInput(DoctorObservationInputDto input)
    {
        txtPatientId.Text = input.PatientId ?? "";
        txtPatientName.Text = input.PatientName ?? "";
        txtRoomNumber.Text = input.RoomNumber ?? "";
        if (!string.IsNullOrWhiteSpace(input.ObservationType))
            cboObservationType.Text = input.ObservationType;
        txtObservationData.Text = input.ObservationData ?? "";
        txtObservationData.SelectionLength = 0;
        btnGuiQuanSat.Select();
        UpdateByteCounter();
    }

    // Cap nhat bo dem dung luong UTF-8 cua noi dung quan sat theo thoi gian thuc
    private void UpdateByteCounter()
    {
        int bytes = Encoding.UTF8.GetByteCount(txtObservationData.Text);
        lblByteCount.Text = $"{bytes} / {MaxObservationBytes} bytes UTF-8";
        lblByteCount.ForeColor = bytes > MaxObservationBytes
            ? Color.FromArgb(180, 35, 24)
            : Color.FromArgb(88, 102, 122);
    }

    // Gui thong tin va quan sat benh nhan len dich vu de chuyen doi sang FHIR R4 Observation
    internal async Task SubmitAsync()
    {
        SetBusy(true, "Đang chuyển đổi và gửi quan sát FHIR R4...", Color.FromArgb(88, 102, 122));
        try
        {
            var result = await observationService.SendPatientObservationAsync(currentDoctor, ReadObservation());
            if (result.Success && !string.IsNullOrWhiteSpace(result.FhirJson))
            {
                lastFhirJson = result.FhirJson;
                txtFhirResult.Text = FormatJsonForTextBox(result.FhirJson);
                btnSaoChepJson.Enabled = true;
                SetStatus(result.Message, Color.FromArgb(24, 114, 76));
            }
            else
            {
                SetStatus(result.Message, Color.FromArgb(180, 35, 24));
            }
        }
        finally
        {
            SetBusy(false);
        }
    }

    private DoctorObservationInputDto ReadObservation() => new(
        txtPatientId.Text.Trim(), txtObservationData.Text,
        string.IsNullOrWhiteSpace(txtPatientName.Text) ? null : txtPatientName.Text.Trim(),
        string.IsNullOrWhiteSpace(txtRoomNumber.Text) ? null : txtRoomNumber.Text.Trim(),
        string.IsNullOrWhiteSpace(cboObservationType.Text) ? null : cboObservationType.Text.Trim());

    // Tai du lieu Wi-Fi CSI moi nhat cua phong benh tu API (neu dang ket noi qua HTTP API)
    private async Task LoadRoomCsiAsync()
    {
        if (apiClient is null) return;

        string room = txtRoomNumber.Text.Trim();
        if (string.IsNullOrWhiteSpace(room))
        {
            SetStatus("Vui lòng nhập số phòng trước khi tải dữ liệu CSI.", Color.FromArgb(169, 110, 22));
            txtRoomNumber.Focus();
            return;
        }

        SetBusy(true, $"Đang tải dữ liệu CSI gần nhất của phòng {room}...", Color.FromArgb(88, 102, 122));
        try
        {
            var response = await apiClient.GetRoomCsiAsync(room, limit: 5);
            if (response.Success && response.Records is { Count: > 0 })
            {
                var latest = response.Records[0];
                txtObservationData.Text = latest.Data;
                cboObservationType.Text = "Theo dõi tín hiệu Wi-Fi CSI";
                SetStatus($"Đã tải {response.Records.Count} bản ghi CSI của phòng {room} (mới nhất lúc {latest.CapturedAt.ToLocalTime():HH:mm:ss}).",
                    Color.FromArgb(24, 114, 76));
            }
            else
            {
                SetStatus(response.Success ? $"Phòng {room} chưa có bản ghi CSI nào." : response.Message,
                    Color.FromArgb(169, 110, 22));
            }
        }
        finally
        {
            SetBusy(false);
        }
    }

    // Xoa du lieu dang nhap de chuan bi cho benh nhan tiep theo
    private void ResetForm()
    {
        txtPatientId.Clear();
        txtPatientName.Clear();
        txtRoomNumber.Clear();
        cboObservationType.SelectedIndex = 0;
        txtObservationData.Clear();
        lastFhirJson = null;
        btnSaoChepJson.Enabled = false;
        txtFhirResult.Text = "// Kết quả FHIR R4 JSON sau khi gửi sẽ hiển thị tại đây.";
        SetStatus("Đã xóa biểu mẫu. Sẵn sàng nhập quan sát mới.", Color.FromArgb(74, 88, 108));
        txtPatientId.Focus();
    }

    // Sao chep chuoi JSON FHIR da format vao Clipboard
    private void CopyJson()
    {
        if (string.IsNullOrWhiteSpace(lastFhirJson)) return;
        try
        {
            Clipboard.SetText(txtFhirResult.Text);
            SetStatus("Đã sao chép FHIR R4 Observation JSON vào clipboard.", Color.FromArgb(24, 114, 76));
        }
        catch (Exception ex)
        {
            SetStatus("Không thể truy cập clipboard: " + ex.Message, Color.FromArgb(180, 35, 24));
        }
    }

    // Bat/tat trang thai cho xu ly tren cac nut bam
    private void SetBusy(bool busy, string? statusText = null, Color? statusColor = null)
    {
        btnGuiQuanSat.Enabled = !busy;
        btnXemCsiPhong.Enabled = !busy;
        btnLamMoi.Enabled = !busy;
        btnSaoChepJson.Enabled = !busy && !string.IsNullOrWhiteSpace(lastFhirJson);
        UseWaitCursor = busy;
        if (statusText is not null && statusColor.HasValue)
            SetStatus(statusText, statusColor.Value);
    }

    // Cap nhat thong bao trang thai va mau sac
    private void SetStatus(string message, Color color)
    {
        lblThongBao.ForeColor = color;
        lblThongBao.Text = message;
    }

    // Dinh dang chuoi JSON dep va chuan hoa dau xuong dong cho TextBox WinForms
    private static string FormatJsonForTextBox(string rawJson)
    {
        try
        {
            using var doc = JsonDocument.Parse(rawJson);
            string formatted = JsonSerializer.Serialize(doc.RootElement, PrettyJsonOptions);
            return formatted.Replace("\r\n", "\n").Replace("\n", Environment.NewLine);
        }
        catch
        {
            return rawJson.Replace("\r\n", "\n").Replace("\n", Environment.NewLine);
        }
    }
}
