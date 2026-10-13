# Bài tập 2.2 - Quản lý người dùng bệnh viện

Ứng dụng C# Windows Forms, .NET 10, Microsoft.Data.SqlClient 7.1.1 và SQL Server 2022 trên Ubuntu.

## Chạy qua Internet (API mới)

### Project hypothesis: manual approval and verified identity

User-proposed hypothesis:

> Unlike Google, to improve security and information getting leaked, unauthorized access from many unwanted person, we using a registration by hand type as the admin will be the one who can allowed those who in the software

In this project, “registration by hand” means that an administrator manually
reviews employee registrations and approves their requested roles. Email OTP
verification confirms mailbox access; it does not prove hospital employment or
grant a role. Pending employees can view their own account status, while admin
approval controls their role. This is a proposed design rationale, not evidence
of a security comparison with Google or a guarantee that data cannot leak.

Login, registration, and password recovery in the new API use email OTP. The
separate **Nơi nhận mã OTP** form asks for the account's registered hospital
email (Gmail is also allowed for this demo), followed by a six-digit code form.
Forgot password requires OTP and a new strong password, then revokes old sessions.
Email credentials stay in Ubuntu's private configuration. SMTP setup and the
password-reset migration must be completed before deploying this OTP update.

API ASP.NET Core đã triển khai trên Ubuntu và được công khai qua HTTPS với sự
chấp thuận của chủ dự án. WinForms gọi API cho đăng ký, đăng nhập, hồ sơ và duyệt
tài khoản; quyền Admin được kiểm tra trên server bằng dữ liệu SQL Server.

Trên laptop này, `Start-App.ps1` tự dùng API khi có `api-url.local.txt`. Hoặc chạy:

```powershell
& 'D:\Doc\[Network Programming]\BaiTap2.2\Start-InternetApp.ps1' -ApiUrl 'https://lodging-celebration-rough-for.trycloudflare.com'
```

Mật khẩu database nằm trên Ubuntu; client chỉ giữ token đăng nhập trong bộ nhớ.
Địa chỉ hiện tại là tunnel thử nghiệm, thay đổi khi tunnel khởi động lại. Hướng
dẫn vận hành, endpoints, giới hạn và kết quả kiểm tra: [HospitalApi/README.md](HospitalApi/README.md).
Các bước bên dưới mô tả cách kết nối database trực tiếp của bài tập cũ.

## Chế độ Internet qua API

Chạy `Start-InternetApp.ps1` để đăng ký, đăng nhập và duyệt tài khoản qua HTTPS.
Các truy vấn SQL và kiểm tra quyền Admin chạy trên Ubuntu; máy Windows không
lấy mật khẩu database. Xem `HospitalApi/README.md` để biết cách vận hành server,
chỉnh URL, kiểm thử và quản lý Ubuntu từ laptop bằng SSH/VS Code Remote SSH.
`Start-App.ps1` bên dưới là chế độ SQL trực tiếp cũ dùng cho bài tập.

## Chạy lần đầu

1. Trên Ubuntu, cập nhật các trường theo thiết kế Nhóm 1:

   ```bash
   sudo bash ~/hospital-server/apply-profile.sh
   ```

   Script sao lưu trước, sau đó thêm KhoaPhong, VaiTroDeNghi, SoDienThoai,
   DongYBaoMat và chỉ mục duy nhất cho email. Dữ liệu hiện có được giữ nguyên.
   Nếu có email trùng, giao dịch bị hủy; cần xử lý dữ liệu trùng trước khi chạy lại.

   Tạo tài khoản nhân viên trong ứng dụng. Sau đó bật Admin đầu tiên trên Ubuntu
   bằng đúng mã nhân viên vừa đăng ký:

   ```bash
   sudo bash ~/hospital-server/promote-admin.sh BV-1024
   ```

   Đây cần mật khẩu Ubuntu cục bộ. Biểu mẫu đăng ký không cho chọn Admin.
   Quyền Admin chỉ mở màn hình duyệt trong bài tập, không cấp quyền dữ liệu CSI.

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

### Chỉnh giao diện bằng Windows Forms Designer

Cả năm form (`AppForm`, `LoginForm`, `RegisterForm`, `MainForm`, `AdminForm`)
đã tách thành ba file: `.cs` chứa xử lý nghiệp vụ và sự kiện, `.Designer.cs`
chứa điều khiển và `InitializeComponent()`, `.resx` dành cho tài nguyên giao diện.
Các file được nhóm dưới form trong Solution Explorer bằng `DependentUpon`.

1. Mở `HospitalUsers/HospitalUsers.csproj` trong Visual Studio hỗ trợ .NET 10,
   có workload **.NET desktop development**.
2. Build project trước, chọn `LoginForm.cs` hoặc form cần sửa trong Solution Explorer,
   rồi chọn **View Designer** (Shift+F7). F7 chuyển lại mã xử lý.
3. Sửa thanh giới thiệu và khung nội dung chung trong `AppForm`; các form còn lại
   kế thừa khung này. Sửa vị trí, màu, font và TabIndex của từng màn hình trong Designer.
4. Thêm xử lý nghiệp vụ trong file `.cs`. Không chỉnh tay phần Designer trong lúc
   trình thiết kế đang mở để tránh ghi đè thay đổi.

Giao diện dùng nền xanh nhạt, khung nội dung trắng, tiêu đề xanh đậm và nút xanh
theo hướng bố cục trong tài liệu Nhóm 1. Đăng ký chia hai cột; hồ sơ tách thông tin
khỏi thông báo quyền truy cập để tránh chồng chữ. Không có chức năng OTP hay
quên mật khẩu vì ứng dụng chưa có dịch vụ gửi mã và khôi phục mật khẩu.

Đã kiểm tra build và bộ self-test của ứng dụng; chưa kiểm tra thao tác kéo thả
trong Visual Studio hay kết nối cơ sở dữ liệu Ubuntu ở lần cập nhật giao diện này.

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
- AdminService/AdminForm: liệt kê tài khoản đang chờ, chỉ duyệt đúng vai trò đã
  đăng ký hoặc từ chối yêu cầu, ghi nhật ký quyết định.

Không lưu mật khẩu nguyên văn trong Users. Tài khoản hospital_app không có quyền
SQL sysadmin, xóa người dùng hoặc sửa schema. Tài khoản này có quyền cập nhật
trạng thái duyệt để giao diện Admin hoạt động. Vì các client chia sẻ đăng nhập SQL
trong kiến trúc trực tiếp của bài tập, kiểm tra Admin trên giao diện chỉ là minh họa
trên lớp, không phải ranh giới bảo mật cho bệnh viện thật. Đồ án cần chuyển phê
duyệt và phân quyền lên tầng server.

Kết nối SQL dùng TLS trong SSH tunnel. TrustServerCertificate=True chỉ dành cho
SQL Server cục bộ qua tunnel đã xác minh SSH host key, không phải mẫu TLS cho
máy chủ bệnh viện công khai.

## Kiểm tra

```powershell
dotnet build 'D:\Doc\[Network Programming]\BaiTap2.2\HospitalUsers\HospitalUsers.csproj'
dotnet 'D:\Doc\[Network Programming]\BaiTap2.2\HospitalUsers\bin\Debug\net10.0-windows\HospitalUsers.dll' --self-test 'D:\Doc\[Network Programming]\BaiTap2.2\test-output'
```

Self-test dùng kho dữ liệu trong bộ nhớ cho các luồng tài khoản/admin và một kết nối
SQL bị từ chối thật để kiểm tra khôi phục giao diện. Không coi đó là bằng chứng
đã chạy đủ các ca tích hợp trên SQL Server. Kết quả và ảnh giao diện nằm trong
test-output; ảnh dùng dữ liệu giả. Xem REPORT.md để biết những phần chưa xác minh.

## Sao lưu và nộp bài

Trên Ubuntu: `sudo bash ~/hospital-server/backup-sql.sh`.
Backup còn ở cùng PC, nên sao chép ra ổ ngoài. Không đưa .bak hoặc thông tin
đăng nhập vào Git. Source đã có .gitignore.
# Windows test releases and team contributions

Publish a self-contained Windows x64 ZIP with `./Publish-Client.ps1 -ApiUrl https://your-api-address -Version 0.1.0`.
Friends extract the full ZIP and open `HospitalUsers.exe`; no SDK is required. The Ubuntu API must be available. Edit `hospital-client.json` beside the executable when the server address changes.

See [the Git/PR/release workflow](CONTRIBUTING.md) and [the tester instructions](docs/CLIENT-QUICKSTART.txt). Release artifacts are generated under ignored `artifacts/`. CI and a PR template are included; configure GitHub branch protection separately.

## Bản nộp Bài tập 2.2 - NT106.R14

Nhánh nộp do nhóm xác nhận: [feature/hospital-internet-api](https://github.com/25520840-code/Networking-Lab/tree/feature/hospital-internet-api).
Mã nguồn đã kiểm thử: [c99f2b5](https://github.com/25520840-code/Networking-Lab/commit/c99f2b51434db26f1a47fc616720731ae2daf6a6).

[Báo cáo tiếng Việt (PDF)](output/pdf/BaoCao_BaiTap2_2_QuanLyNguoiDung_VI.pdf)
và [log, ảnh, phạm vi và cách chạy lại](reports/evidence/2026-10-13/README.md).
Ngày 13/10/2026: 28 kiểm tra WinForms, 51 API/OTP, 10 SQL và 26 UI/SQL cô lập đạt.
Đã kiểm tra Tab/Enter/Escape, chuyển Login/Register/Main, dừng SQL thử và đăng nhập
sau khi khôi phục. Sửa focus về ô lỗi trong RegisterForm. Không dừng SQL chính.
Đây là các bộ có phạm vi chồng lặp, không phải 115 yêu cầu độc lập.
