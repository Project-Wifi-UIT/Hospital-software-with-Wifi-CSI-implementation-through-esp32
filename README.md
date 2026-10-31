# Hospital software with future WiFi CSI integration

This organization repository combines the hospital software from
`25520840-code/Networking-Lab` with the policy, collaboration, and future
ESP32 WiFi Channel State Information (CSI) integration work for
`Project-Wifi-UIT/Hospital-software-with-Wifi-CSI-implementation-through-esp32`.
The CSI integration is a future workstream; the current hospital application
does not require an ESP32 device to build or run.

The repository preserves the source project's application code, database
scripts, reports, documentation, and source Git history. Do not commit
passwords, SMTP credentials, tunnel URLs, or other machine-specific
configuration.

## Source project information

The sections below preserve the original Networking-Lab README information.

### Bài tập 2.2 — Quản lý người dùng bệnh viện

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

#### Chạy ứng dụng WinForms

Cài .NET 10 SDK và workload **.NET desktop development** trên Windows. Từ thư
mục gốc repository, build và chạy Internet mode bằng các lệnh sau:

```powershell
Set-Location -LiteralPath 'D:\path\to\Hospital-software-with-Wifi-CSI-implementation-through-esp32'
dotnet build .\HospitalUsers\HospitalUsers.csproj -c Release
.\Start-InternetApp.ps1
```

`Start-InternetApp.ps1` dùng endpoint ổn định
`https://api.uitenglishclub.link` nếu không có cấu hình khác. Thứ tự ưu tiên
là `-ApiUrl`, biến môi trường `HOSPITAL_API_URL`, tệp cục bộ
`api-url.local.txt`, rồi mới đến endpoint ổn định. Ví dụ chạy với máy chủ
local/test:

```powershell
.\Start-InternetApp.ps1 -ApiUrl 'https://localhost:5001'
$env:HOSPITAL_API_URL = 'https://localhost:5001'
.\Start-InternetApp.ps1
```

Không commit `api-url.local.txt`, credentials, SMTP settings, database
connection strings, hoặc dữ liệu bệnh nhân. Bản phát hành Windows đọc
`hospital-client.json` cạnh `HospitalUsers.exe`; giá trị `ApiUrl` trong tệp
này là cấu hình local/test cho bản phát hành và không chứa secrets.

`Start-App.ps1` dành cho chế độ SQL trực tiếp của bài tập. Nếu có
`HOSPITAL_API_URL` hoặc `api-url.local.txt`, script này tự chuyển sang
Internet mode; dùng `.\Start-App.ps1 -UseLegacyDatabase` để chọn rõ chế độ
SQL cũ. Chế độ SQL cần SSH, SQL Server và cấu hình riêng trên máy Ubuntu.

API cần database, cấu hình SMTP và các migration tương ứng trên Ubuntu. Xem
[hướng dẫn server](HospitalApi/README.md). Các địa chỉ tunnel cũ trong tài liệu
lịch sử không bảo đảm còn hoạt động.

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

`main` tập hợp ứng dụng/API và UI preview, giữ lịch sử của cả hai nhánh. Việc đặt chúng cùng repository không tự tích hợp thiết kế preview vào các form nghiệp vụ.

## Organization collaboration and policy

Use `docs/` and `reports/` for reviewed project documentation, requirements,
policy decisions, and test evidence. Keep implementation changes in the
appropriate application or API project and document cross-cutting changes
there. The ESP32 CSI work should be added as a separate, clearly documented
integration surface so that existing hospital workflows remain reproducible.

See [CONTRIBUTING.md](CONTRIBUTING.md) for repository contribution and branch
guidance.
