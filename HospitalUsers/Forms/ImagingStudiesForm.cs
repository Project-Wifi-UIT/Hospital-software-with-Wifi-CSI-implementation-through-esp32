using System.Globalization;
using System.Net;
using System.Runtime.InteropServices;
using HospitalUsers.Services;

namespace HospitalUsers.Forms;

internal sealed class ImagingStudiesForm : Form
{
    private const string Unavailable = "Không thể truy cập dữ liệu chẩn đoán hình ảnh.";
    private const string TryAgain = "Dịch vụ chẩn đoán hình ảnh tạm thời gián đoạn. Vui lòng thử lại.";
    private readonly HospitalApiClient api;
    private readonly Label patientLabel = new() { Text = "Bệnh nhân được phân công", AutoSize = true };
    private readonly ComboBox patients = new()
    {
        Name = "cboImagingPatients", DropDownStyle = ComboBoxStyle.DropDownList, Anchor = AnchorStyles.Left | AnchorStyles.Right,
        AccessibleName = "Bệnh nhân được phân công", FormattingEnabled = true, Enabled = false
    };
    private readonly Button reloadPatients = new() { Name = "btnReloadPatients", Text = "Tải lại danh sách", AutoSize = true };
    private readonly Label studyLabel = new() { Text = "Các lần chụp", AutoSize = true };
    private readonly ListBox studies = new()
    {
        Name = "lstImagingStudies", Dock = DockStyle.Fill, HorizontalScrollbar = true, IntegralHeight = false,
        AccessibleName = "Các lần chụp", FormattingEnabled = true, Enabled = false
    };
    private readonly Button openImage = new() { Name = "btnOpenImage", Text = "Mở ảnh", AutoSize = true, Enabled = false };
    private readonly PictureBox preview = new()
    {
        Name = "picImagingPreview", Dock = DockStyle.Fill, BackColor = Color.FromArgb(24, 34, 48),
        SizeMode = PictureBoxSizeMode.Zoom, AccessibleName = "Ảnh xem trước"
    };
    private readonly Label status = new()
    {
        Name = "lblImagingStatus", AutoSize = true, Anchor = AnchorStyles.Left, UseMnemonic = false
    };

    private CancellationTokenSource? request;
    private bool sessionExpired;

    /// <summary>Khởi tạo cửa sổ xem các lần chụp và gắn sự kiện cho từng lựa chọn.</summary>
    /// <param name="api">API client đang giữ phiên đăng nhập từ trang chủ.</param>
    internal ImagingStudiesForm(HospitalApiClient api)
    {
        this.api = api;
        InitializeLayout();

        // Giữ cả mã và tên trong danh sách để phân biệt các bệnh nhân trùng tên.
        patients.Format += (_, e) =>
        {
            if (e.ListItem is ImagingPatient patient) e.Value = $"{patient.DisplayName} ({patient.PatientId})";
        };
        studies.Format += (_, e) =>
        {
            if (e.ListItem is ImagingStudy study)
            {
                // Giữ ngày lịch của dữ liệu nguồn, kể cả khi múi giờ máy Windows khác múi giờ chụp.
                string date = study.Date?.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture) ?? "Chưa có ngày chụp";
                string modalities = study.Modalities is { Length: > 0 } ? string.Join(", ", study.Modalities) : "Chưa có phương thức chụp";
                e.Value = $"{date}  ·  {modalities}  ·  {study.StudyId}";
            }
        };

        Load += (_, _) => AppForm.FitToWorkingArea(this, 900, 690, 640, 490, enlargeOnHiRes: true);
        Shown += async (_, _) => await LoadPatientsAsync();
        reloadPatients.Click += async (_, _) => await LoadPatientsAsync();
        patients.SelectedIndexChanged += async (_, _) => await LoadSelectedPatientAsync();
        studies.SelectedIndexChanged += (_, _) => SelectStudy();
        openImage.Click += async (_, _) => await OpenImageAsync();
    }

    // Bố trí danh sách bệnh nhân, danh sách lần chụp và vùng xem trước trong cửa sổ co giãn.
    private void InitializeLayout()
    {
        AutoScaleDimensions = new SizeF(96F, 96F);
        AutoScaleMode = AutoScaleMode.Dpi;
        ClientSize = new Size(900, 690);
        Font = SystemFonts.MessageBoxFont;
        Name = nameof(ImagingStudiesForm);
        Text = "Imaging Studies | Chẩn đoán hình ảnh";
        StartPosition = FormStartPosition.CenterParent;
        ShowInTaskbar = false;

        var close = new Button { Text = "Đóng", AutoSize = true, DialogResult = DialogResult.Cancel };
        CancelButton = close;

        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(16), ColumnCount = 2, RowCount = 7 };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 110));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));

        layout.Controls.Add(patientLabel, 0, 0);
        layout.SetColumnSpan(patientLabel, 2);
        layout.Controls.Add(patients, 0, 1);
        layout.Controls.Add(reloadPatients, 1, 1);
        layout.Controls.Add(studyLabel, 0, 2);
        layout.SetColumnSpan(studyLabel, 2);
        layout.Controls.Add(studies, 0, 3);
        layout.SetColumnSpan(studies, 2);
        layout.Controls.Add(openImage, 0, 4);
        layout.Controls.Add(preview, 0, 5);
        layout.SetColumnSpan(preview, 2);
        layout.Controls.Add(status, 0, 6);
        layout.Controls.Add(close, 1, 6);
        close.Anchor = AnchorStyles.Right;
        Controls.Add(layout);
    }

    // Tải lại danh sách từ máy chủ và bỏ lựa chọn cùng dữ liệu của lần tải trước.
    private async Task LoadPatientsAsync()
    {
        ClearPatientData();
        await RunRequestAsync(api.GetImagingPatientsAsync, "Đang tải danh sách bệnh nhân…", result =>
        {
            patients.Items.AddRange(result.Patients);
            patients.Enabled = result.Patients.Length > 0;
            if (result.Truncated) patientLabel.Text += " (còn mục ngoài danh sách)";
            status.Text = patients.Enabled ? "Chọn một bệnh nhân." : "Không có bệnh nhân được phân công.";
        });
    }

    // Khi đổi bệnh nhân, xóa ngay lần chụp và ảnh cũ trước khi yêu cầu dữ liệu mới.
    private async Task LoadSelectedPatientAsync()
    {
        CancelRequest();
        ClearStudies();
        if (patients.SelectedItem is not ImagingPatient patient) return;

        await RunRequestAsync(ct => api.GetImagingStudiesAsync(patient.PatientId, ct), "Đang tải các lần chụp…", result =>
        {
            studies.Items.AddRange(result.Studies);
            studies.Enabled = result.Studies.Length > 0;
            if (result.Truncated) studyLabel.Text += " (còn mục ngoài danh sách)";
            status.Text = studies.Enabled ? "Chọn một lần chụp." : "Bệnh nhân chưa có lần chụp trong danh sách.";
        });
    }

    // Chỉ cho mở ảnh nếu lần chụp đã chọn có mã ảnh do API cung cấp.
    private void SelectStudy()
    {
        CancelRequest();
        ClearPreview();
        UpdateOpenImage();
        if (studies.SelectedItem is ImagingStudy)
            status.Text = openImage.Enabled ? "Chọn Mở ảnh để xem." : "Lần chụp này chưa có ảnh để mở.";
    }

    // Chỉ tải ảnh khi bác sĩ nhấn Mở ảnh và dùng đúng bộ mã của lựa chọn hiện tại.
    private async Task OpenImageAsync()
    {
        if (patients.SelectedItem is not ImagingPatient patient ||
            studies.SelectedItem is not ImagingStudy { ImageId: { Length: > 0 } imageId } study) return;

        ClearPreview();
        await RunRequestAsync(ct => api.GetImagingImageAsync(patient.PatientId, study.StudyId, imageId, ct),
            "Đang tải ảnh…", DisplayImage);
    }

    /// <summary>Chạy một yêu cầu và chỉ cập nhật cửa sổ nếu lựa chọn vẫn còn hiệu lực.</summary>
    /// <typeparam name="T">Kiểu dữ liệu được trả về khi yêu cầu thành công.</typeparam>
    /// <param name="read">Thao tác gọi API nhận tín hiệu hủy.</param>
    /// <param name="loading">Thông báo hiển thị trong lúc đợi phản hồi.</param>
    /// <param name="present">Thao tác hiển thị dữ liệu trên luồng giao diện.</param>
    private async Task RunRequestAsync<T>(Func<CancellationToken, Task<(HttpStatusCode Status, T? Data)>> read,
        string loading, Action<T> present) where T : class
    {
        CancelRequest();
        using var pending = new CancellationTokenSource();
        request = pending;
        UpdateOpenImage();
        status.Text = loading;
        try
        {
            var result = await read(pending.Token);
            // Hủy yêu cầu cũ vẫn có thể trùng lúc máy chủ trả xong phản hồi.
            if (pending.IsCancellationRequested) return;
            if (result.Data is { } data)
                present(data);
            else
                ShowFailure(result.Status);
        }
        catch (OperationCanceledException) when (pending.IsCancellationRequested) { }
        finally
        {
            if (ReferenceEquals(request, pending))
            {
                request = null;
                UpdateOpenImage();
            }
        }
    }

    /// <summary>Hiển thị trạng thái lỗi và bỏ dữ liệu tương ứng với quyền truy cập hiện tại.</summary>
    /// <param name="code">Mã HTTP đã được API client ánh xạ cho cửa sổ.</param>
    private void ShowFailure(HttpStatusCode code)
    {
        // Từ chối hoặc không tìm thấy dùng cùng thông báo và bỏ mọi chi tiết lần chụp.
        if (code == HttpStatusCode.NotFound)
        {
            ClearStudies();
            status.Text = Unavailable;
            return;
        }

        if (code == HttpStatusCode.Unauthorized)
        {
            sessionExpired = true;
            ClearPatientData();
            reloadPatients.Enabled = false;
            status.Text = "Phiên đăng nhập đã hết hạn. Vui lòng đăng xuất rồi đăng nhập lại.";
            return;
        }

        // Lỗi tạm thời bỏ ảnh cũ và vẫn cho thử lại từ dòng lần chụp đã được phép xem.
        ClearPreview();
        status.Text = TryAgain;
    }

    /// <summary>Giải mã ảnh vào bitmap độc lập để giải phóng luồng và dữ liệu tải xuống.</summary>
    /// <param name="png">Dữ liệu PNG trong bộ nhớ do API trả về.</param>
    private void DisplayImage(byte[] png)
    {
        try
        {
            using var buffer = new MemoryStream(png, writable: false);
            using var source = Image.FromStream(buffer, useEmbeddedColorManagement: false, validateImageData: true);
            preview.Image = new Bitmap(source);
            status.Text = "Đã mở ảnh.";
        }
        catch (Exception ex) when (ex is ArgumentException or ExternalException or OutOfMemoryException)
        {
            // GDI+ có thể báo lỗi hết bộ nhớ khi dữ liệu ảnh không hợp lệ.
            status.Text = "Không đọc được ảnh. Vui lòng thử mở lại.";
        }
    }

    // Chỉ bật nút khi có ảnh để mở và không còn yêu cầu đang chạy.
    private void UpdateOpenImage() =>
        openImage.Enabled = !sessionExpired && request is null &&
            studies.SelectedItem is ImagingStudy { ImageId.Length: > 0 };

    // Tách yêu cầu hiện tại khỏi cửa sổ trước khi báo hủy cho thao tác tải.
    private void CancelRequest()
    {
        var pending = request;
        request = null;
        pending?.Cancel();
    }

    // Bỏ liên kết ảnh khỏi PictureBox và giải phóng bitmap ngay trên luồng giao diện.
    private void ClearPreview()
    {
        var image = preview.Image;
        preview.Image = null;
        image?.Dispose();
    }

    // Xóa dữ liệu lần chụp, cảnh báo giới hạn danh sách và ảnh xem trước.
    private void ClearStudies()
    {
        studies.Items.Clear();
        studies.Enabled = false;
        studyLabel.Text = "Các lần chụp";
        ClearPreview();
        UpdateOpenImage();
    }

    // Bỏ toàn bộ dữ liệu bệnh nhân trong cửa sổ khi phiên không còn hợp lệ hoặc khi đóng.
    private void ClearPatientData()
    {
        CancelRequest();
        patients.Items.Clear();
        patients.Enabled = false;
        patientLabel.Text = "Bệnh nhân được phân công";
        ClearStudies();
    }

    /// <summary>Hủy thao tác đang chạy và giải phóng dữ liệu trước khi báo cửa sổ đã đóng.</summary>
    /// <param name="e">Thông tin sự kiện đóng cửa sổ.</param>
    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        ClearPatientData();
        base.OnFormClosed(e);
    }

    /// <summary>Dọn dữ liệu cả khi cửa sổ bị hủy trực tiếp.</summary>
    /// <param name="disposing">Cho biết có thể giải phóng các control và đối tượng quản lý hay không.</param>
    protected override void Dispose(bool disposing)
    {
        if (disposing && !IsDisposed)
            ClearPatientData();
        base.Dispose(disposing);
    }
}
