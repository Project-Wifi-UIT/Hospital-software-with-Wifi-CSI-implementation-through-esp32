# Hospital software with WiFi CSI, FHIR R4, DICOM & ABAC/CP-ABE integration

## Release 1.0.1

Hospital App 1.0.1 adds password recovery to the Patient and Worker apps. Staff see the rooms and tools allowed by their active appointments.

### What changed

- **Patients** can request a one-time code at a verified email address linked to their profile. Demo profiles have no verified mailbox by default.
- **Staff** can reset a password with a fresh Authenticator code or an unused recovery code. Eligible staff who verify their email instead need approval from the private admin dashboard. See [password recovery](docs/AUTHENTICATOR.md#mail-assisted-password-recovery).

### CSI and patient services

- **Nurses and attending doctors** can open **Bảng CSI** to review assigned rooms, recent readings and data freshness. Room access follows the current clinical scope and shift.
- **ESP32 engineers** can monitor two receivers on the fleet dashboard. Each card shows live LAN packet totals, packets per second and signal strength separately from server uploads. A silent receiver loses its live reading after two seconds.
- **Research Studio** opens from the engineer dashboard in Synthetic mode. On a configured acquisition PC, use **Diagnostics → Live → Monitor** to plot both signal directions. The dashboard hands the UDP port to Studio automatically. Camera preview is opt-in.
- **Patient Assistant** keeps the existing Vietnamese department guidance. Chatbot development continues separately.

### Install Hospital App on Windows x64

Download **one** Launcher for your account. Each file includes the app and .NET runtime.

| Account | Download | Opens |
| --- | --- | --- |
| Patient | [HospitalPatientLauncher.exe](https://github.com/Project-Wifi-UIT/Hospital-software-with-Wifi-CSI-implementation-through-esp32/releases/latest/download/HospitalPatientLauncher.exe) | Patient portal sign-in |
| Approved doctor or nurse | [HospitalWorkerLauncher.exe](https://github.com/Project-Wifi-UIT/Hospital-software-with-Wifi-CSI-implementation-through-esp32/releases/latest/download/HospitalWorkerLauncher.exe) | Clinical staff sign-in |

1. Double-click the downloaded file. It checks GitHub for updates, installs the app for your Windows account and opens sign-in.
2. Sign in with the matching account. Complete MFA when prompted. Clinical staff with eligible appointments can open **Bảng CSI**.
3. Reopen **Hospital Patient** or **Hospital Worker** from the desktop to check for updates each time. If GitHub is unavailable, the Launcher uses its bundled or installed version. Sign-in still needs the Hospital API.

If you previously used **Hospital App**, download the appropriate new Launcher once. The old shortcut remains separate. The executables are unsigned. Verify the SHA-256 against the [release](https://github.com/Project-Wifi-UIT/Hospital-software-with-Wifi-CSI-implementation-through-esp32/releases/latest) before running.

### Engineers, administrators and other specialist roles

Use the separately provisioned private client on an authorized workstation. Neither public Launcher accepts private sign-in arguments. For Tailscale access, open PowerShell in the folder containing the **private** `HospitalUsers.exe` and run the following commands.

```powershell
$serverIp = Read-Host 'Hospital server Tailscale IPv4'
.\HospitalUsers.exe --admin "http://${serverIp}:18082"
```

Only authorized appointments can access private tools. ESP32 engineers can open **Thiết bị ESP32** and choose **Xem CSI trực tiếp** or **Research Studio**. Live mode requires both receivers assigned to `WardA-101` and the [acquisition PC setup](src/CSI/ResearchStudio/README.md).

See the [packaging guide](src/Launcher/HospitalLauncher/README.md) for building both Launchers and the private client.

## Tổng quan dự án

Nhánh hiện tại chứa ứng dụng desktop Windows Forms (`src/UI/`), máy chủ ASP.NET Core API (`src/API/`), thư viện dùng chung (`src/Shared/`), dịch vụ chứng thực độc lập (`src/Audit_Evidence/`), các module chuyên biệt `src/FHIR_R4/`, `src/DICOM/`, `src/ABAC_CP_ABE/`, trình khởi chạy (`src/Launcher/`), bộ kiểm thử cô lập & LocalDB (`tests/SmokeTest/`), migration & seed SQL (`Database/`), cấu hình server/tunnel/orthanc (`infra/`), script đóng gói/chạy (`scripts/`), bảng thuật ngữ (`GLOSSARY.md`) và tài liệu kỹ thuật (`docs/`).

> Giữ bí mật chuỗi kết nối database, mật khẩu SMTP, JWT signing key, device API key, tunnel token và tệp cấu hình cục bộ bên ngoài Git.

## Quản lý người dùng bệnh viện

NT106.R14 — ThS Lê Minh Khánh Hội.<br>
Nhóm: Nguyễn Đăng Khiêm (25520840),<br>
      Bùi Mạnh Khôi (25520887),<br>
      Nguyễn Lương Anh Khoa (25520871),<br>
      Lê Đăng Khoa (25520858).

#### Cấu trúc repository

| Thư mục | Nội dung |
| --- | --- |
| `src/API/` | ASP.NET Core API (`HospitalApi.csproj`), tổ chức theo các nhóm chức năng: `Authentication`, `Authorization`, `Clinical`, `Admin`, `Auditing`, `Devices`, `Infrastructure`, `CSI` và `PatientAssistant` (xác thực TOTP, JWT `SessionStore`, `AdminNetworkBoundary`, CSI theo phòng, FHIR R4 `Observation`, phân cấp 22 vai trò, kiểm toán Observation & `RateLimitRejectionAudit`, trợ lý bệnh nhân & định tuyến khoa) |
| `src/Shared/` | Dự án thư viện dùng chung (`Shared.csproj`): hợp đồng API/lâm sàng/bệnh nhân/CSI/danh mục khoa (`Contracts/`, `CSI/`), `UserRepository` (`Data/`), `PasswordHasher`/`CompactJwe` (`Security/`), `Cryptography/`, `FHIR/`, `Services/` và dữ liệu tham chiếu `patient-assistant-reference.json` |
| `src/Audit_Evidence/` | Dịch vụ chứng thực độc lập (`HospitalEvidence.csproj`): xác thực mTLS tách biệt chứng chỉ `Submitter` và `Auditor`, ký/kiểm tra biên nhận HMAC-SHA256 xoay vòng được, lưu trữ độc lập `001-evidence.sql` và CLI đối chiếu `AuditVerifier` |
| `src/UI/` | Ứng dụng Windows Forms (`HospitalUsers.csproj`) hỗ trợ High-DPI `PerMonitorV2`, tổ chức theo vai trò: `Shared/`, `Worker/`, `Admin/`, `Patient/` (`PatientAuthSplitForm`, `PatientLoginForm`, `PatientRegisterForm`, `PatientResetPasswordForm`, `PatientPortalForm`), `CSI/`, `UI/` (`UiTheme`, `HospitalButton`, `HospitalTextBox`, `HospitalCardPanel`, `HospitalIcons`, `StatusBadge`), `Policies/` và `Diagnostics/` |
| `src/FHIR_R4/` | Hợp đồng, bộ chuyển đổi và client FHIR R4 dùng chung (`FhirObservationContracts.cs`, `FhirPatientContracts.cs`, `FhirObservationService.cs`, `FhirClient.cs`) cho `Observation`, `Patient` và `ImagingStudy` |
| `src/DICOM/` | Thư viện DICOM (`Hospital.Imaging/`), công cụ nhập ảnh (`HospitalImagingImporter/`) và cấu hình plugin Orthanc |
| `src/ABAC_CP_ABE/` | Công cụ Go CP-ABE (`HospitalAbe/`) và lớp mã hóa phong bì AES-GCM/CP-ABE dùng chung (`ClinicalCryptography.cs`) |
| `src/CSI/` | Research Studio, thư viện xử lý tín hiệu và cầu nối Python cho ESP32 |
| `src/Launcher/` | Trình khởi chạy & tự cập nhật Windows x64 (`HospitalLauncher/`) |
| `Database/` | Script cập nhật schema SQL Server (`002`–`011`, gồm `008-scoped-account-audit.sql`, `009-authority-audit.sql`, `010-clinical-record-access-events.sql` và `011-rate-limit-rejection-audit.sql`), công cụ Docker audit cục bộ (`Initialize-AuditDevSql.ps1`, `Copy-AuditDevBaseline.ps1`, `Restore-AuditDevBaseline.ps1`), seed tài khoản thử nghiệm 22 vai trò (`seed-role-accounts.sql`) và công cụ quản trị |
| `infra/` | Cấu hình và script triển khai: `infra/server/` (Ubuntu API, systemd, SMTP, role seed), `infra/tunnel/` (Cloudflare bootstrap tunnel) và `infra/orthanc/` (Orthanc lưu trữ mã hóa & gateway mTLS) |
| `scripts/` | Script đóng gói và chạy ứng dụng Windows (`Publish-Client.ps1`, `Publish-Launcher.ps1`, `Start-InternetApp.ps1`) |
| `tests/SmokeTest/` | Bộ kiểm thử cô lập & LocalDB (`HospitalApi.SmokeTests.csproj` — mặc định, `--all-hierarchy`, `--clinical-assignment`, `--audit-only`, `--rate-limit-sql Database`, `--verify-role-seed`, plus `CSI/` và `PatientAssistant/`), kiểm thử chứng thực độc lập (`EvidenceSmokeTests/`), kiểm thử WinForms (`ImagingSmokeTests/`) và script tích hợp SQL/UI (`Run-AuditMilestone.ps1`) |
| `docs/` | Tài liệu kiến trúc, CSI ([CSI.md](docs/CSI.md)), phân cấp thẩm quyền ([AUTHORITY-HIERARCHY.md](docs/AUTHORITY-HIERARCHY.md)), kiểm toán Observation & `HospitalEvidence` ([OBSERVATION-AUDIT-LOCAL.md](docs/OBSERVATION-AUDIT-LOCAL.md)), quyết định kiến trúc ([adr/](docs/adr)), danh bạ 23 tài khoản thử nghiệm 22 vai trò ([ROLE-ACCOUNTS.md](docs/ROLE-ACCOUNTS.md)) và hướng dẫn bổ nhiệm ([SCOPED-APPOINTMENTS.md](docs/SCOPED-APPOINTMENTS.md)) |

Ứng dụng sử dụng **SQL Server** chạy trên Ubuntu làm kho lưu trữ tài khoản, xác thực và bản ghi CSI. Chức năng chuyển đổi **FHIR R4 `Observation`** xử lý chuẩn hóa JSON trực tiếp trên tầng dịch vụ/API nên **không cần thêm database FHIR riêng**. Tệp PostgreSQL trong `reports/` chỉ là tài liệu tham khảo chuyển đổi, không phải database đang vận hành.

#### Chạy ứng dụng từ mã nguồn

Cài .NET 10 SDK trên Windows. Nếu dùng Visual Studio, cài thêm workload **.NET desktop development**. Mở PowerShell tại thư mục gốc của nhánh hiện tại và chạy:

```powershell
curl.exe --fail --show-error https://api.uitenglishclub.link/health
.\scripts\Start-InternetApp.ps1 -ApiUrl 'https://api.uitenglishclub.link'
```

Kết quả health cần có `"status":"ok"`. Script tự build và mở ứng dụng Windows Forms. Nếu không chỉ định URL, script dùng biến môi trường hoặc tệp `api-url.local.txt` nếu có, rồi mới dùng tên miền Cloudflare của nhóm. Đăng nhập bằng mã từ ứng dụng xác thực (Google/Microsoft Authenticator); xem [hợp đồng authenticator hiện tại](docs/AUTHENTICATOR.md). Các endpoint gửi/gửi lại email OTP cũ hiện trả về `410` và đã được thay bằng TOTP/recovery code.

- **Bản ZIP Windows x64** — Giải nén toàn bộ và chạy `HospitalUsers.exe`. Xem [hướng dẫn cho người dùng bản ZIP](docs/CLIENT-QUICKSTART.txt).
- **Chế độ quản trị qua mạng riêng Tailscale** — `HospitalUsers.exe --admin http://<SERVER_TAILSCALE_IP>:18082`.
- **Triển khai hoặc cập nhật server Ubuntu** — Xem [hướng dẫn SQL Server, SMTP, API và Cloudflare Tunnel](src/API/README.md#deploy-or-update-the-api-on-ubuntu).

Trong Visual Studio, mở `HospitalApp.slnx` (hoặc `src/UI/HospitalUsers.csproj`); chọn form và **View Designer** để chỉnh giao diện.

#### Kiểm thử

```powershell
dotnet build HospitalApp.slnx -c Release
dotnet build src/UI/HospitalUsers.csproj -c Release -p:ClientDistribution=true
dotnet run --project src/UI/HospitalUsers.csproj -c Release --no-build -- --admin-dashboard-test
dotnet run --project tests/SmokeTest/HospitalApi.SmokeTests.csproj -c Release --no-build
dotnet run --project tests/SmokeTest/HospitalApi.SmokeTests.csproj -c Release --no-build -- --all-hierarchy
dotnet run --project tests/SmokeTest/HospitalApi.SmokeTests.csproj -c Release --no-build -- --clinical-assignment
dotnet run --project tests/SmokeTest/HospitalApi.SmokeTests.csproj -c Release --no-build -- --audit-only
dotnet run --project tests/SmokeTest/HospitalApi.SmokeTests.csproj -c Release --no-build -- --rate-limit-sql Database
dotnet run --project tests/SmokeTest/EvidenceSmokeTests/HospitalEvidence.SmokeTests.csproj -c Release --no-build
dotnet run --project tests/SmokeTest/ImagingSmokeTests/HospitalUsers.ImagingSmokeTests.csproj -c Release --no-build -- --audit-support
dotnet run --project tests/SmokeTest/HospitalApi.SmokeTests.csproj -c Release --no-build -- --verify-role-seed .
git diff --check
```

Bộ kiểm thử hiện tại xác minh:
- **Build toàn solution (`HospitalApp.slnx`):** 10 project biên dịch Release với 0 lỗi, 0 cảnh báo.
- **Bản phát hành client (`-p:ClientDistribution=true`):** `src/UI/HospitalUsers.csproj` biên dịch 0 lỗi, 0 cảnh báo và loại bỏ các luồng mock Register / Forgot Password / `DemoOtpCode` / gợi ý tài khoản mẫu khỏi `PatientLoginForm`, `PatientResetPasswordForm` và `PatientPortalApiService`.
- **`tests/SmokeTest/HospitalApi.SmokeTests.csproj` (mặc định) & `--all-hierarchy` (8 suite):** JWT/TOTP, CSI, ranh giới mạng quản trị Tailscale, phân cấp 22 vai trò (`Acting`, kế nhiệm/khôi phục Owner, bàn giao, ca trực CSI, đọc khẩn cấp fail-closed, điều tra vụ việc & báo cáo che nhóm nhỏ, bảo trì Host/DB & ESP32, diễn tập rollback 2 nguồn grant).
- **`--clinical-assignment` & `--audit-only`:** vòng đời phân công đọc ảnh, biên nhận phiên bản Observation (`/records/{id}`, `/head`, `/versions/{number}`, danh sách metadata không cần biên nhận, phân loại `grant_expired`/`permission_missing`, từ chối đồng nhất `ImagingStudy`), hàng đợi giới hạn tốc độ & tổng hợp tràn (`429`/`503`, khôi phục sau khởi động lại) và cảnh báo vận hành giới hạn thời gian (`250 ms`).
- **`--rate-limit-sql Database` & `EvidenceSmokeTests`:** quyền `UPDATE` theo cột cho `hospital_app`, chạy thực thi với quyền `hospital_app`, khóa/lease chủ sở hữu, đối chiếu commit-slot kích thước cố định, biên nhận HMAC-SHA256 và đối chiếu chéo hai kho `rate_limit_summary`.
- **`ImagingSmokeTests -- --audit-support`, `--admin-dashboard-test` & `--verify-role-seed .`:** sao chép mã hỗ trợ công khai không lộ lý do nội bộ trong WinForms, nhật ký màn hình quản trị và 23 tài khoản thử nghiệm 22 vai trò.

Các kiểm thử bộ nhớ/LocalDB này không thay thế kiểm thử Docker/SQL Server staging thật với chứng chỉ mTLS trực tiếp (`SmokeTest/Run-AuditMilestone.ps1`), SMTP/Tailscale/Cloudflare hoặc phần cứng ESP32 thật.

## Phân cấp thẩm quyền toàn viện (22 vai trò & tài khoản thử nghiệm)

Khi bật `ScopedAuthority:Enabled=true` (mặc định `false`, yêu cầu bật kèm `Clinical:Phase2:Enabled=true` nếu dùng API lâm sàng), `HospitalApi` thực thi mô hình phân cấp **22 vai trò (`AuthorityRole`)** và **30 quyền (`AuthorityPower`)** với kiểm tra tách biệt nhiệm vụ (SoD), giới hạn phạm vi đơn vị và nhật ký append-only (`dbo.AuthorityAudit`). Xem kiến trúc đầy đủ tại [docs/AUTHORITY-HIERARCHY.md](docs/AUTHORITY-HIERARCHY.md).

### 5 nhóm vai trò và năng lực hệ thống

| Nhóm | Vai trò (`AuthorityRole`) | Năng lực chính |
| --- | --- | --- |
| **Quản trị & kế nhiệm** | `Owner`, `TransferVerifier`, `RecoveryAuthority`, `Administrator`, `Officer` | Bổ nhiệm/thu hồi theo phạm vi, bootstrap/chuyển giao có xác minh độc lập & khôi phục Owner 2 người kèm thu hồi phiên đặc quyền, kích hoạt độc lập (`Officer`), quản lý hàng chờ chuyển đổi & diễn tập rollback 2 nguồn grant (`/api/admin/authority/*`, `/api/admin/transition/*`). |
| **Lâm sàng bác sĩ** | `ClinicalLeader`, `ClinicalApprover`, `AttendingDoctor`, `ResidentDoctor` | Phê duyệt nhân sự lâm sàng, phân công độc lập từng quyền (`ReadImaging`, `Write`, `Read`, `Update`, `ReadHistory`), bàn giao chính xác/chồng lấn có giới hạn, chuyển giường không tự mở hồ sơ, ghi Observation theo phân công (`/api/clinical/*`, `/api/fhir/observations`). |
| **Điều dưỡng & CSI** | `DirectorOfNursing`, `WardNurseManager`, `ChargeNurse`, `StaffNurse` | Phân công ca trực theo phòng/khoa, bàn giao ca, ủy quyền `ChargeNurse` duyệt ca thay thường lệ, lọc CSI & ghi chú bàn giao phòng đúng cửa sổ ca (`/api/csi/rooms/{room}`, `/api/handoff/rooms/{room}`), đọc khẩn cấp <=30 phút fail-closed (`/api/clinical/emergency-access`). |
| **Giám sát & báo cáo** | `PrivacyOfficer`, `PrivacyAlternate`, `AccessAuditor`, `QualityAnalyst`, `ExecutiveViewer` | Điều tra theo vụ việc có thay thế xung đột lợi ích (`PrivacyAlternate`), phê duyệt đọc hồ sơ lâm sàng tách riêng, đọc audit định danh trong phạm vi vụ việc, báo cáo chất lượng & ban điều hành áp dụng che nhóm nhỏ + che bù trừ đồng nhất giữa hiển thị và xuất file (`/api/admin/oversight/*`, `/api/admin/reports/*`). |
| **Kỹ thuật & ESP32** | `ItManager`, `ServerAdministrator`, `DatabaseAdministrator`, `DeviceTechnician` | Cửa sổ bảo trì tách biệt tài khoản định danh Host vs Database, chẩn đoán che dữ liệu, phê duyệt độc lập từ `PrivacyOfficer` khi cần tiếp cận dữ liệu định danh, đăng ký/xoay khóa SHA-256/ngừng hoạt động và đổi phòng ESP32 có xác nhận độc lập từ phòng đích (`/api/admin/maintenance/*`, `/api/admin/devices/*`). |

### Tài khoản thử nghiệm Dev / Staging (23 tài khoản cho đủ 22 vai trò)

> **Cảnh báo:** Chỉ dùng cho môi trường dev/staging cục bộ — **tuyệt đối không dùng các mật khẩu hoặc root GUID này trên production**. Chi tiết từng quyền/hạn chế SoD và hướng dẫn ghép TOTP (`issue-authenticator.py`) xem tại [docs/ROLE-ACCOUNTS.md](docs/ROLE-ACCOUNTS.md).

- **SQL Seed (idempotent, PBKDF2-SHA256 600.000 vòng):** [Database/seed-role-accounts.sql](Database/seed-role-accounts.sql)
- **Script sinh SQL & JSON cấu hình:** [infra/server/seed-role-accounts.py](infra/server/seed-role-accounts.py)
- **Mẫu cấu hình `ScopedAuthority` (People + 6 Roots + Rooms):** [infra/server/scoped-authority.roles.example.json](infra/server/scoped-authority.roles.example.json)

| Mã tài khoản (`StaffId`) | Mật khẩu Dev/Staging | `AuthorityRole` | Phạm vi |
| --- | --- | --- | --- |
| `BV-OWN01` | `Hsp!2026#K01mQ` | `Owner` *(Root)* | `*` |
| `BV-TVR01` | `Hsp!2026#K02mQ` | `TransferVerifier` *(Root)* | `*` |
| `BV-REC01`, `BV-REC02` | `Hsp!2026#K03mQ`, `Hsp!2026#K04mQ` | `RecoveryAuthority` *(2 Roots)* | `*` |
| `BV-ADM01`, `BV-OFC01` | `Hsp!2026#K05mQ`, `Hsp!2026#K06mQ` | `Administrator`, `Officer` | `Imaging`, `WardA` |
| `BV-CLD01`, `BV-CAP01`, `BV-DOC01`, `BV-RES01` | `Hsp!2026#K07mQ` – `Hsp!2026#K10mQ` | `ClinicalLeader` *(Root)*, `ClinicalApprover`, `AttendingDoctor`, `ResidentDoctor` | `Imaging` |
| `BV-DON01`, `BV-WNM01`, `BV-CNU01`, `BV-SNU01` | `Hsp!2026#K11mQ` – `Hsp!2026#K14mQ` | `DirectorOfNursing` *(Root)*, `WardNurseManager`, `ChargeNurse`, `StaffNurse` | `WardA` |
| `BV-PRV01`, `BV-PAL01`, `BV-AUD01`, `BV-QAN01`, `BV-EXV01` | `Hsp!2026#K15mQ` – `Hsp!2026#K19mQ` | `PrivacyOfficer`, `PrivacyAlternate`, `AccessAuditor`, `QualityAnalyst`, `ExecutiveViewer` | `*` |
| `BV-ITM01`, `BV-SRV01`, `BV-DBA01`, `BV-DEV01` | `Hsp!2026#K20mQ` – `Hsp!2026#K23mQ` | `ItManager`, `ServerAdministrator`, `DatabaseAdministrator`, `DeviceTechnician` (`WardA`) | `*` / `WardA` |

## Trạng thái hiện tại (`main`)

- **Xác thực & phiên:** TOTP RFC 6238 và recovery code là luồng xác thực hiện tại; hồ sơ trên `MainForm` hỗ trợ **Tải lại trạng thái** giúp người dùng `PENDING` thấy ngay khi được duyệt thành `APPROVED` mà không cần đăng xuất lại.
- **Quản trị & ranh giới mạng:** Tuyến `/admin` và `/api/admin` chỉ truy cập qua mạng riêng Tailscale (`AdminNetworkBoundary`); màn hình `AdminForm` có nút **Quay lại** (khi mở từ `MainForm`) hoặc **Đăng xuất** (khi chạy `--admin`).
<!-- v0.9.0 - Loai bo duong dan JWT/SQL truc tiep tren desktop; client chi giao tiep voi HospitalApi -->
- **Client chỉ kết nối API (v0.9.0):** `HospitalUsers` không còn đường dẫn đăng nhập/quản trị SQL trực tiếp hay JWT cục bộ; mọi phiên đều qua `HospitalApi` (JWT + TOTP). `AdminForm` mở bằng API và tài khoản admin chỉ có quyền quản trị (phê duyệt / tạm khóa tài khoản), không truy cập toàn bộ dữ liệu. Lệnh `--self-test` đã bị xóa; `HospitalApi.SmokeTests` đảm nhận kiểm tra session/JWT.
- **Tương thích độ phân giải & High-DPI:** Toàn bộ `HospitalUsers` bật `PerMonitorV2`, cửa sổ cho phép phóng to/co giãn trong vùng làm việc của từng màn hình (`AppForm`), khắc phục tình trạng giao diện bị thu nhỏ/dồn chữ trên các độ phân giải và tỷ lệ scale Windows khác nhau.
- **CSI & FHIR R4:** Đã có endpoint tiếp nhận CSI thiết bị (`/api/csi/records`, `/api/FhirObservation/receive-csi`), đọc CSI theo phòng (`/api/csi/rooms/{room}`) và luồng Bác sĩ gửi quan sát bệnh nhân chuẩn FHIR R4 (`/api/fhir/observations`, `PatientObservationForm`). Kết nối phần cứng ESP32 thực tế vẫn được tách thành lớp thiết bị độc lập qua API key.

## Lịch sử phiên bản (Changelog)

Lịch sử các thay đổi từ khi khởi tạo dự án đến hiện tại, đánh số phiên bản bắt đầu từ **`v0.0.0`** dựa trên lịch sử commit của repository:

| Phiên bản | Ngày | Commit tham chiếu | Nội dung thay đổi |
| --- | --- | --- | --- |
| **v0.0.0** | 2026-10-09 | `42947cf`, `3436778` | Khởi tạo repository và ứng dụng Windows Forms `HospitalUsers`: mô hình `User`, kết nối SQL `UserRepository`, kiểm thử nội bộ `SelfTest`, cùng bộ form nền tảng (`AppForm`, `LoginForm`, `RegisterForm`, `MainForm`, `AdminForm`). |
| **v0.1.0** | 2026-10-10 – 2026-10-11 | `b6e2044`, `a679658` | Bổ sung project giao diện thử nghiệm `UI-Preview` (`HospitalManagement`, `ThemeControls`) và tài liệu giải thích kiến trúc WinForms ban đầu. |
| **v0.2.0** | 2026-10-12 | `3249a39` | Khởi tạo dự án backend `HospitalApi` (ASP.NET Core HTTPS API, `SessionStore`), bộ kiểm thử `HospitalApi.SmokeTests`, script chạy dịch vụ/tunnel trên Ubuntu và chế độ kết nối Internet trên `HospitalUsers`. |
| **v0.3.0** | 2026-10-13 | `c99f2b5`, `d65428b` | Thêm luồng khôi phục mật khẩu bằng OTP (`OtpStore`, `OtpAuthService`), workflow CI (`.github/workflows/ci.yml`), quy trình đóng gói bản client, kiểm thử UI-SQL và báo cáo/bằng chứng kiểm thử tiếng Việt. |
| **v0.4.0** | 2026-10-23 – 2026-10-31 | `7cc1dd2`, `c05508d`, `783abbf`, `4239886`, `88b5c46` | Hoàn thiện bố cục `UI-Preview`, bổ sung tài liệu rà soát (`docs/PROJECT-REVIEW.md`) và hướng dẫn phát triển dự án (`reports/`), chỉnh định dạng thông tin nhóm và hợp nhất vào repository tổ chức. |
| **v0.5.0** | 2026-11-07 | `ba7727c` (#1) | Bổ sung trang HTML hiển thị trạng thái API công khai tại route `/`. |
| **v0.5.1** | 2026-11-10 | `7bb184d` (#2) | Cập nhật cấu hình mặc định ứng dụng client trỏ về tên miền Cloudflare API ổn định (`https://api.uitenglishclub.link`). |
| **v0.5.2** | 2026-11-10 | `a071704` (#3) | Cập nhật đồng bộ tài liệu hướng dẫn triển khai máy chủ với Cloudflare Tunnel. |
| **v0.6.0** | 2026-11-14 | `e61b2c2`, `959f6f9` | Bổ sung đóng gói client độc lập (`Publish-Client.ps1`), nâng cấp 2FA sang ứng dụng Authenticator TOTP RFC 6238 và recovery code (`AuthenticatorForm`, `AuthenticatorService`; thay email OTP cũ trả về `410`), khóa bề mặt quản trị `/admin` & `/api/admin` trong mạng riêng Tailscale (`AdminNetworkBoundary`), bổ sung smoke tests và tài liệu `docs/ADMIN-ACCESS-*`. |
| **v0.6.1** | 2026-11-14 – 2026-11-15 | `dcfc7b9`, `6f3be1d`, `721a6fa`, `796c763`, `12ed5da`, `2ecc2e3` (#4) | Tích hợp hoàn chỉnh vòng đời phiên JWT (`TokenVersion`, tạm khóa/mở khóa/thu hồi phiên), phân phòng quản lý cho Điều dưỡng (`ManagedRoom`), hợp đồng & API thu nhận/đọc CSI (`POST /api/csi/records`, `GET /api/csi/rooms/{room}`), migration SQL (`004-authenticator.sql`, `005-account-csi.sql`), `AuthenticatorUiTest` và mở rộng smoke/SQL tests. |
| **v0.7.0** | 2026-11-15 | `0118649` | Triển khai chuyển đổi dữ liệu Wi-Fi CSI sang chuẩn **FHIR R4 `Observation`** (`FhirObservationService`, `FhirObservationContracts`, route `POST /api/FhirObservation/receive-csi` xác thực bằng khóa thiết bị, không dùng DB riêng cho FHIR) và bổ sung `SmokeTestImageWriter` tạo ảnh PNG báo cáo kết quả smoke test. |
| **v0.8.0** | 2026-11-15 | `aee6444`, `6fa4c7d`, `ef28f95` (#5) | - Bật DPI `PerMonitorV2` và thiết kế lại khả năng co giãn theo độ phân giải/vùng làm việc (`AppForm`, `AuthenticatorForm`, `AdminForm`, `MainForm`, `LoginForm`, `RegisterForm`, `ConfidentialityForm`) khắc phục lỗi giao diện bị thu nhỏ/cắt chữ.<br>- Thêm nút **Tải lại trạng thái** trên `MainForm` và nâng cấp phiên một lần (`PENDING -> APPROVED`) khi admin phê duyệt mà không cần đăng xuất lại.<br>- Thêm chức năng **Gửi quan sát bệnh nhân (FHIR)** (`PatientObservationForm`, `POST /api/fhir/observations`) dành riêng cho **Bác sĩ (`Doctor`)** đã được duyệt (kèm tải CSI phòng, xem trước và sao chép JSON FHIR R4).<br>- Thêm nút **Quay lại** / **Đăng xuất** trên màn hình quản trị `AdminForm`.<br>- Bổ sung chú thích tiếng Việt không dấu, mở rộng smoke/self-test lên 141 + 97 checks và hợp nhất vào `main` qua PR #5. |
| **v0.8.1** | 2026-11-15 | `eb63712` | Xóa thư mục `postman/globals` dư thừa trên `main` và cập nhật bảng lịch sử phiên bản (`v0.0.0`–`v0.8.1`) trong `README.md`. |
| **v0.8.2** | 2026-11-15 | PR phát hành | Khóa đăng nhập 5 phút sau 5 lần sai mật khẩu hoặc TOTP, mã hóa JWT bằng JWE AES-256-GCM và cập nhật giao diện quản trị, giám sát CSI và cổng bệnh nhân minh họa. |
| **v0.8.3** | 2026-11-16 | `release/0.8.3-launcher-and-auto-update` | Launcher Windows x64 chua san client, ho tro cap nhat tu GitHub Releases va kiem tra SHA-256, tao shortcut Desktop, hien thi trang thai ket noi API. |
| **v0.9.0** | 2026-11-21 | `release/0.9.0-legacy-desktop-jwt-cleanup` (#13) | Loại bỏ đường dẫn xác thực desktop cũ (JWT cục bộ + SQL trực tiếp): xóa `SelfTest.cs`, `DiagnosticAuthService.cs` và lệnh `--self-test`; thêm `Diagnostics/TestAuthService.cs` (test-only `IAuthService`, token mờ) và rewire `SqlIntegrationTest`/`UiWorkflowTest`; `MainForm.OpenAdmin` chỉ gọi API, xóa constructor SQL trực tiếp của `AdminForm`, admin chỉ quyền quản trị tài khoản; `LoginForm` bỏ nhánh `AuthService` cục bộ; untrack `reports/`; re-seal `AuthService`, `Repository`/`Failure` thành private; đồng bộ README và `docs/ADMIN-ACCESS-*`; `.gitignore` track lại `docs/` để commit báo cáo phiên bản. Kiểm thử: build 0 lỗi, smoke 161 checks pass, `git diff --check` clean. Chi tiết: `docs/REPORT-v0.9.0-legacy-desktop-jwt-cleanup.md`. |
| **v0.9.1** | 2026-12-02 | `release/0.9.1-authority-hierarchy-and-layout` | Hoàn thiện toàn bộ 13 ticket phân cấp thẩm quyền 22 vai trò / 30 quyền (`ScopedAuthority:Enabled`, mặc định `false`): bổ nhiệm/ủy quyền/`Acting`, kế nhiệm & khôi phục Owner 2 người, bàn giao bệnh nhân & ghi Observation theo phân công, ca trực CSI điều dưỡng, đọc khẩn cấp fail-closed <=30 phút, điều tra vụ việc & báo cáo che nhóm nhỏ, bảo trì Host/DB & vòng đời/đổi phòng ESP32, chuyển đổi & diễn tập rollback 2 nguồn grant; thêm migration `008`/`009` (`dbo.AuthorityAudit`), bộ seed 23 tài khoản dev/staging cho đủ 22 vai trò (`Database/seed-role-accounts.sql`, `Server/seed-role-accounts.py`, `docs/ROLE-ACCOUNTS.md`); chuẩn hóa cấu trúc thư mục (`API/`, `UI/`, `FHIR_R4/`, `DICOM/`, `ABAC_CP_ABE/`, `Database/`, `Server/`, `Tunnel/`, `Launcher/`, `SmokeTest/`, `docs/`) kèm `README.md` cho mọi thư mục và `HospitalApp.slnx`. Kiểm thử: 7/7 project build Release 0 cảnh báo/0 lỗi, `--all-hierarchy` (482 checks), `--clinical-assignment` (105), `--clinical-tool` (259), `--dicom-release-sql` (31 LocalDB), `--verify-role-seed` (23 tài khoản / 22 vai trò) và `ImagingSmokeTests` (16 WinForms) đều đạt. |
| **v0.9.2** | 2026-12-11 | [PR #18](https://github.com/Project-Wifi-UIT/Hospital-software-with-Wifi-CSI-implementation-through-esp32/pull/18) | Tích hợp bảng quản trị tài khoản theo phạm vi. Thu hồi quyền đọc khẩn cấp theo đơn vị và ghi nhật ký cùng giao dịch. Yêu cầu phạm vi toàn viện tường minh khi bổ nhiệm và đánh dấu môi trường trước khi nạp tài khoản thử. |
| **v0.9.3** | 2026-12-11 | `343ef0d` ([#19](https://github.com/Project-Wifi-UIT/Hospital-software-with-Wifi-CSI-implementation-through-esp32/pull/19)) | Bổ sung cổng bệnh nhân HL7 FHIR R4 (`PatientPortalForm`, cập nhật `PatientLoginForm`, hợp đồng dùng chung `FHIR_R4/FhirPatientContracts.cs`) và cải thiện co giãn High-DPI với `SidebarCollapseWidth96`. |
| **v0.9.4** | 2026-12-12 | `release/0.9.4-observation-audit-evidence` | Triển khai kiểm toán truy cập Observation trên bản hiện tại, bản mới nhất và từng phiên bản đánh số ([ADR 0003](docs/adr/0003-require-a-receipt-for-every-observation-version.md)), hàng đợi từ chối rate-limit bền vững & tóm tắt tràn theo khoảng UTC ([ADR 0004](docs/adr/0004-summarize-overflow-rate-limit-rejections.md)), dịch vụ chứng thực độc lập `HospitalEvidence` (mTLS, HMAC-SHA256, CLI `verify`), cảnh báo vận hành giới hạn thời gian, migration `010`–`011`, nút sao chép mã hỗ trợ công khai WinForms, xóa `UI-Preview/` và dọn `.gitignore`/tài liệu cũ. |
| **v0.9.5** | 2026-12-22 | `release/0.9.5` ([#22](https://github.com/Project-Wifi-UIT/Hospital-software-with-Wifi-CSI-implementation-through-esp32/pull/22)) | Tái cấu trúc repository (`src/`, `tests/`, `infra/`, `scripts/`, trích xuất `src/Shared/Shared.csproj`), bổ sung module CSI (`docs/CSI.md`) và Patient Assistant kèm định tuyến khoa tiếng Việt; thiết kế lại giao diện `HospitalUsers` (`UiTheme`, `Hospital*` controls) và bộ xác thực cổng bệnh nhân (`PatientAuthSplitForm`, đăng nhập API-first + `IsSessionModified`, sửa điều kiện `$(ClientDistribution)` trong `src/UI/HospitalUsers.csproj`, chặn luồng mock/OTP trong bản `CLIENT_DISTRIBUTION`, thay màu xanh cứng trong `LoginForm` bằng `UiTheme.SuccessText`); cập nhật script đóng gói/chạy, `.gitignore` (`.scratch/`), đồng bộ README các thư mục và nâng version 5 package lên `0.9.5`. |
| **v1.0.0** | 2026-12-23 | `defa37c` ([#25](https://github.com/Project-Wifi-UIT/Hospital-software-with-Wifi-CSI-implementation-through-esp32/pull/25)) | Tích hợp Research Studio và bảng theo dõi CSI trực tiếp từ hai thiết bị ESP32 cho kỹ sư. Bổ sung giao diện CSI cho điều dưỡng và bác sĩ điều trị theo phạm vi phòng được phân công. Tách hai trình khởi chạy tự cài đặt và cập nhật cho bệnh nhân và nhân viên y tế. Kỹ sư và quản trị viên sử dụng ứng dụng riêng qua Tailscale. |
| **v1.0.1** | 2026-12-24 | `feature/portal-staff-recovery` | Bổ sung khôi phục mật khẩu cho bệnh nhân và nhân viên, duyệt yêu cầu qua dashboard quản trị và cập nhật hai Launcher Windows. |

#### Báo cáo và học tập

- [Rà soát dự án](docs/PROJECT-REVIEW.md).
- [Thuật ngữ miền hệ thống](GLOSSARY.md).

> Lưu ý: Thư mục `reports/`, tài liệu sinh bởi công cụ AI và các tệp báo cáo cục bộ được liệt kê trong `.gitignore` và không nằm trong Git.
<!-- v0.9.0 - Untrack reports/ khoi repository, file van con tren disk -->
- [Quy tắc mỗi commit push trên một nhánh mới](CONTRIBUTING.md).

Trên nhánh này, `src/UI/` (`HospitalUsers.csproj`) là ứng dụng desktop nghiệp vụ chính.

## Organization collaboration and policy

Use `docs/` and `reports/` for reviewed project documentation, requirements,
policy decisions, and test evidence. Keep implementation changes in the
appropriate application or API project and document cross-cutting changes
there. The ESP32 CSI work should be added as a separate, clearly documented
integration surface so that existing hospital workflows remain reproducible.

See [CONTRIBUTING.md](CONTRIBUTING.md) for repository contribution and branch
guidance.
