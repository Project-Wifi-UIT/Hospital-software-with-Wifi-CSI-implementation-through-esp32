# Bài tập 2.2 - Quản lý người dùng bệnh viện

Ứng dụng C# Windows Forms, .NET 10, Microsoft.Data.SqlClient 7.1.1 và SQL Server 2022 trên Ubuntu.

## Chạy lần đầu

1. Trên Ubuntu, cập nhật các trường theo thiết kế Nhóm 1:

   ```bash
   sudo bash ~/hospital-server/apply-profile.sh
   ```

   Script sao lưu trước, sau đó thêm KhoaPhong, VaiTroDeNghi, SoDienThoai,
   DongYBaoMat và chỉ mục duy nhất cho email. Dữ liệu hiện có được giữ nguyên.
   Nếu có email trùng, giao dịch bị hủy; cần xử lý dữ liệu trùng trước khi chạy lại.

2. Trên Windows, chạy trong PowerShell:

   ```powershell
   & 'D:\Doc\[Network Programming]\BaiTap2.2\Start-App.ps1'
   ```

   Nếu chính sách PowerShell chặn script đã kiểm tra, có thể chạy riêng tiến trình:

   ```powershell
   powershell -NoProfile -ExecutionPolicy Bypass -File "D:\Doc\[Network Programming]\BaiTap2.2\Start-App.ps1"
   ```

Script biên dịch ứng dụng, lấy mật khẩu tài khoản ứng dụng qua SSH, tạo đường
hầm nếu cần và mở giao diện. Mật khẩu không được in ra hay lưu trong mã nguồn.
PC Ubuntu cần bật, SSH key của laptop phải hoạt động. IP hiện tại: 192.168.1.42.
Nên đặt DHCP reservation trên router để IP không đổi.

Trong Visual Studio, mở `HospitalUsers/HospitalUsers.csproj` bằng phiên bản
hỗ trợ .NET 10. Chạy trực tiếp mà không có biến môi trường HOSPITAL_DB_CONNECTION
sẽ hiện hướng dẫn cấu hình khi đăng nhập. Dùng Start-App.ps1 để kết nối có sẵn.

## Các màn hình

- Đăng nhập bằng mã nhân viên hoặc email nội bộ.
- Đăng ký với họ tên, mã BV-, email, điện thoại, khoa, vai trò đề nghị, mật khẩu,
  xác nhận mật khẩu và cam kết bảo mật.
- Hồ sơ cá nhân lấy từ cơ sở dữ liệu; Đăng xuất quay lại màn hình đăng nhập.

Email mẫu dùng tên miền `hospitalX.vn` trong tài liệu Nhóm 1. Không gửi email
thật, không có OTP giả. Danh sách khoa hiện là danh sách minh họa.

## Kiến trúc

`Forms -> AuthService -> UserRepository -> SQL Server`

- Forms: giao diện tiếng Việt; nhãn lỗi dành sẵn chỗ, thứ tự Tab và phím Enter.
- Validation: các quy tắc nhập liệu trước khi truy cập cơ sở dữ liệu.
- PasswordHasher: PBKDF2-HMAC-SHA256, 600.000 vòng, salt 16 byte ngẫu nhiên,
  hash 32 byte, mã hóa Base64, so sánh FixedTimeEquals.
- UserRepository: toàn bộ SQL có tham số và thao tác bất đồng bộ.
- AuthService: đăng ký/đăng nhập, lỗi chung khi thông tin xác thực không đúng.

Không lưu mật khẩu nguyên văn trong Users. Tài khoản hospital_app không có quyền
quản trị, xóa người dùng hoặc sửa schema. Quyền cập nhật chỉ dành cho lần đăng nhập.
Đây là kiến trúc trực tiếp của bài 2.2, không phải kiến trúc triển khai bệnh viện.
Tài khoản SQL chung có thể đọc bảng Users nên ứng dụng thật cần chuyển truy vấn
và xác thực sang server, như tài liệu yêu cầu cho đồ án.

Kết nối SQL dùng TLS trong SSH tunnel. TrustServerCertificate=True chỉ dành cho
SQL Server cục bộ qua tunnel đã xác minh SSH host key, không phải mẫu TLS cho
máy chủ bệnh viện công khai.

## Kiểm tra

```powershell
dotnet build 'D:\Doc\[Network Programming]\BaiTap2.2\HospitalUsers\HospitalUsers.csproj'
dotnet 'D:\Doc\[Network Programming]\BaiTap2.2\HospitalUsers\bin\Debug\net10.0-windows\HospitalUsers.dll' --self-test 'D:\Doc\[Network Programming]\BaiTap2.2\test-output'
```

Self-test dùng kho dữ liệu trong bộ nhớ cho các luồng tài khoản và một kết nối
SQL bị từ chối thật để kiểm tra khôi phục giao diện. Không coi đó là bằng chứng
đã chạy đủ tám ca tích hợp trên SQL Server. Kết quả và ảnh giao diện nằm trong
test-output; ảnh dùng dữ liệu giả. Xem REPORT.md để biết những phần chưa xác minh.

## Sao lưu và nộp bài

Trên Ubuntu: `sudo bash ~/hospital-server/backup-sql.sh`.
Backup còn ở cùng PC, nên sao chép ra ổ ngoài. Không đưa .bak hoặc thông tin
đăng nhập vào Git. Source đã có .gitignore. Chưa tạo repository hoặc đẩy mã nguồn
lên Git vì chưa có repository đích; báo cáo cần bổ sung link trước khi nộp.
