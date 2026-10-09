using HospitalUsers.Models;

namespace HospitalUsers.Forms;

public sealed class MainForm : AppForm
{
    public MainForm(User user) : base("Hồ sơ cá nhân")
    {
        Content.Controls.Add(TextLabel("Xin chào, " + user.FullName, 40, 44, 690, 90, 23, bold: true));
        Content.Controls.Add(TextLabel("Hồ sơ nhân viên", 40, 146, 690, 36, 15, bold: true));
        string role = user.RequestedRole switch { "Doctor" => "Bác sĩ", "Nurse" => "Điều dưỡng", "Edge_Engineer" => "Kỹ sư hệ thống", _ => "Chưa chọn" };
        (string, string)[] rows = [
            ("Mã nhân viên", user.StaffId), ("Email nội bộ", user.Email),
            ("Số điện thoại", user.Phone ?? "Chưa cập nhật"), ("Khoa / Phòng", user.Department ?? "Không thuộc khoa"),
            ("Vai trò đề nghị", role), ("Ngày tạo (giờ máy chủ)", user.CreatedAt.ToString("dd/MM/yyyy HH:mm")),
            ("Đăng nhập gần nhất (giờ máy chủ)", user.LastLogin?.ToString("dd/MM/yyyy HH:mm") ?? "Chưa có")];
        int y = 202;
        foreach (var (label, value) in rows)
        {
            Content.Controls.Add(TextLabel(label, 40, y, 295, 35, 10, Muted));
            Content.Controls.Add(TextLabel(value, 340, y, 405, 42, 10, bold: true));
            y += 48;
        }
        Content.Controls.Add(TextLabel("Quyền truy cập dữ liệu giám sát: chưa được cấp.\nVai trò đề nghị chỉ là thông tin hồ sơ; ứng dụng này chưa kết nối luồng CSI.", 40, 550, 700, 60, 10, Muted));
        var logout = ActionButton("Đăng xuất", "btnDangXuat", 40, 624, 200);
        logout.Click += (_, _) => Close();
        Content.Controls.Add(logout);
        AcceptButton = logout;
        CancelButton = logout;
    }
}
