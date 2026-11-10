# Hospital software with future WiFi CSI integration

Use the organization repository’s [main branch](https://github.com/Project-Wifi-UIT/Hospital-software-with-Wifi-CSI-implementation-through-esp32/tree/main) to build and run the Windows Forms client, ASP.NET Core API, and standalone UI preview. The current application runs independently of the planned ESP32 WiFi Channel State Information (CSI) integration.

Keep database passwords, SMTP credentials, tunnel tokens and local configuration outside Git.

## Bài tập 2.2 — Quản lý người dùng bệnh viện

NT106.R14 — ThS Lê Minh Khánh Hội. 
Nhóm: Nguyễn Đăng Khiêm (25520840), 
      Bùi Mạnh Khôi (25520887), 
      Nguyễn Lương Anh Khoa (25520871), 
      Lê Đăng Khoa (25520858).

#### Cấu trúc repository

| Thư mục | Nội dung |
| --- | --- |
| `HospitalUsers/` | Ứng dụng Windows Forms với các form `.cs`, `.Designer.cs`, `.resx`; đăng ký, đăng nhập, hồ sơ, quên mật khẩu và quản trị |
| `HospitalApi/` | ASP.NET Core API: xác thực OTP, phiên đăng nhập và kiểm tra quyền trên server |
| `HospitalApi.SmokeTests/` | Kiểm thử API cô lập với kho dữ liệu và hộp thư thử nghiệm |
| `database/` | Script cập nhật SQL Server và hỗ trợ quản trị Ubuntu |
| `UI-Preview/` | Project giao diện độc lập, dữ liệu mô phỏng, bố cục thích ứng; chưa kết nối nghiệp vụ/API |
| `reports/`, `docs/` | Báo cáo, tài liệu học tập và bằng chứng kiểm thử |

Ứng dụng hiện sử dụng **SQL Server**, chạy trên Ubuntu. Tệp PostgreSQL trong `reports/` là tài liệu tham khảo chuyển đổi, không phải database đang chạy của ứng dụng.

#### Chạy ứng dụng

Cài .NET 10 SDK trên Windows. Nếu dùng Visual Studio, cài thêm workload **.NET desktop development**. Mở PowerShell tại thư mục gốc của nhánh `main` và chạy:

```powershell
curl.exe --fail --show-error https://api.uitenglishclub.link/health
.\Start-InternetApp.ps1 -ApiUrl 'https://api.uitenglishclub.link'
```

Kết quả health cần có `"status":"ok"`. Script tự build và mở ứng dụng Windows Forms. Nếu không chỉ định URL, launcher dùng cấu hình môi trường hoặc tệp `api-url.local.txt` nếu có, rồi mới dùng tên miền Cloudflare của nhóm. Lệnh trên chỉ định rõ tên miền để ghi đè cấu hình cục bộ. Đăng nhập bằng tài khoản thử được cấp, chọn gửi OTP và nhập mã từ email. Trang chủ trên trình duyệt hiển thị trạng thái API. Các thao tác đăng ký, đăng nhập và duyệt tài khoản thực hiện trong ứng dụng Windows.

- **Bản ZIP Windows x64** — Giải nén toàn bộ và chạy `HospitalUsers.exe`. Xem [hướng dẫn cho người dùng bản ZIP](docs/CLIENT-QUICKSTART.txt).
- **Triển khai hoặc cập nhật server Ubuntu** — Xem [hướng dẫn SQL Server, SMTP, API và Cloudflare Tunnel](HospitalApi/README.md#deploy-or-update-the-api-on-ubuntu).
- **Chế độ SQL trực tiếp của bài tập** — `.\Start-App.ps1 -UseLegacyDatabase` dành cho môi trường có SSH và database riêng đã cấu hình. Chạy `.\Start-App.ps1` không có cờ này sẽ mở chế độ Internet qua API.

Trong Visual Studio, mở `HospitalUsers/HospitalUsers.csproj`; chọn form và **View Designer** để sửa giao diện nghiệp vụ.

#### Xem giao diện thử nghiệm

```powershell
dotnet run --project UI-Preview/HospitalManagement.csproj
```

[Hướng dẫn UI preview](UI-Preview/README.md). Preview là ứng dụng riêng; hành vi OTP và đăng nhập ở đây được mô phỏng.

#### Kiểm thử

```powershell
dotnet build HospitalUsers/HospitalUsers.csproj -c Release
dotnet run --project HospitalApi.SmokeTests/HospitalApi.SmokeTests.csproj -c Release
dotnet build UI-Preview/HospitalManagement.csproj -c Release
dotnet run --project UI-Preview/HospitalManagement.csproj -c Release --no-build -- --capture-ui test-output/ui-main
```

Các kiểm thử trên không thay thế kiểm thử database Ubuntu hoặc gửi email SMTP thật. [Bằng chứng SQL/UI ngày 13/10](reports/evidence/2026-10-13/README.md) ghi rõ phạm vi lịch sử.

#### Báo cáo và học tập

- [Báo cáo Bài tập 2.2 (Word)](reports/BaoCao_NT106_R14_Nhom1.docx).
- [Hướng dẫn hiểu và phát triển dự án](reports/HuongDan_HieuVaPhatTrienDuAn_VI.md).
- [Rà soát dự án](docs/PROJECT-REVIEW.md).
- [Quy tắc mỗi commit push trên một nhánh mới](CONTRIBUTING.md).

Trên `main`, `HospitalUsers/` là ứng dụng nghiệp vụ và `UI-Preview/` là project xem trước độc lập.

## Organization collaboration and policy

Use `docs/` and `reports/` for reviewed project documentation, requirements,
policy decisions, and test evidence. Keep implementation changes in the
appropriate application or API project and document cross-cutting changes
there. The ESP32 CSI work should be added as a separate, clearly documented
integration surface so that existing hospital workflows remain reproducible.

See [CONTRIBUTING.md](CONTRIBUTING.md) for repository contribution and branch
guidance.
