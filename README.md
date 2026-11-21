# Hospital software with WiFi CSI & FHIR R4 integration

## 0.8.3: launcher, automatic updates, and server connection status

The new `HospitalLauncher.exe` bundles the Windows x64 client, installs per user under `%LOCALAPPDATA%\HospitalApp`, and creates a Desktop shortcut. Each launch checks the configured GitHub repository for a newer release and verifies the downloaded client against GitHub's SHA-256 digest. If the check fails, it uses an installed or bundled client when available.

**This release is source-only.** The configured repository is private, so anonymous GitHub update checks cannot retrieve releases. No public downloads are published. For live updates, build with an explicitly configured public release repository and upload an asset named `HospitalUsers.exe`; do not embed GitHub credentials in the launcher.

The login screen checks API `/health` and refreshes the connection indicator every 15 seconds. This indicates API reachability, not SQL or ESP32 hardware health.

Build with `./Publish-Launcher.ps1`. See [launcher packaging and behavior](HospitalLauncher/README.md).


Nhánh chính ([`main`](https://github.com/Project-Wifi-UIT/Hospital-software-with-Wifi-CSI-implementation-through-esp32/tree/main)) chứa ứng dụng desktop Windows Forms (`HospitalUsers`), máy chủ ASP.NET Core API (`HospitalApi`), bộ kiểm thử cô lập (`HospitalApi.SmokeTests`), giao diện xem trước (`UI-Preview`), luồng xác thực TOTP, quản lý phiên JWT, thu thập CSI theo phòng, chuyển đổi dữ liệu sang chuẩn **FHIR R4 `Observation`** và tính năng gửi quan sát bệnh nhân dành cho Bác sĩ.

> Giữ bí mật chuỗi kết nối database, mật khẩu SMTP, JWT signing key, device API key, tunnel token và tệp cấu hình cục bộ bên ngoài Git.

## Bài tập 2.2 — Quản lý người dùng bệnh viện

NT106.R14 — ThS Lê Minh Khánh Hội.<br>
Nhóm: Nguyễn Đăng Khiêm (25520840),<br>
      Bùi Mạnh Khôi (25520887),<br>
      Nguyễn Lương Anh Khoa (25520871),<br>
      Lê Đăng Khoa (25520858).

#### Cấu trúc repository

| Thư mục | Nội dung |
| --- | --- |
| `HospitalUsers/` | Ứng dụng Windows Forms hỗ trợ High-DPI `PerMonitorV2` (`.cs`, `.Designer.cs`, `.resx`): đăng ký, đăng nhập, xác thực TOTP (`AuthenticatorForm`), hồ sơ nhân viên có tải lại trạng thái (`MainForm`), gửi quan sát bệnh nhân chuẩn FHIR R4 cho Bác sĩ (`PatientObservationForm`), quên mật khẩu và quản trị phê duyệt (`AdminForm`, mở bằng API từ `MainForm` hoặc `--admin`) <!-- v0.9.0 - client chỉ kết nối qua HospitalApi --> |
| `HospitalApi/` | ASP.NET Core API: xác thực TOTP, quản lý phiên JWT (`SessionStore`), ranh giới mạng quản trị Tailscale (`AdminNetworkBoundary`), thu thập/đọc CSI theo phòng (`/api/csi/...`), chuyển đổi CSI sang FHIR R4 (`/api/FhirObservation/receive-csi`) và tiếp nhận quan sát bệnh nhân của Bác sĩ (`/api/fhir/observations`) |
| `HospitalApi.SmokeTests/` | Kiểm thử API cô lập trong bộ nhớ (JWT, quyền admin/nurse/doctor, Tailscale boundary, authenticator TOTP, CSI ingest, FHIR R4 `Observation` & tải lại trạng thái `PENDING -> APPROVED`); xuất ảnh PNG báo cáo tổng hợp |
| `database/` | Script cập nhật schema SQL Server (`002`–`005`) và công cụ hỗ trợ quản trị trên Ubuntu |
| `UI-Preview/` | Project giao diện xem trước độc lập dùng dữ liệu mô phỏng để thiết kế bố cục; chưa kết nối API/database thật |
| `docs/` | Tài liệu kiến trúc, quy chuẩn admin access và bằng chứng kiểm thử. `reports/` không còn được track trong repository (xem ghi chú bên dưới) <!-- v0.9.0 --> |

Ứng dụng sử dụng **SQL Server** chạy trên Ubuntu làm kho lưu trữ tài khoản, xác thực và bản ghi CSI. Chức năng chuyển đổi **FHIR R4 `Observation`** xử lý chuẩn hóa JSON trực tiếp trên tầng dịch vụ/API nên **không cần thêm database FHIR riêng**. Tệp PostgreSQL trong `reports/` chỉ là tài liệu tham khảo chuyển đổi, không phải database đang vận hành.

#### Chạy ứng dụng

Cài .NET 10 SDK trên Windows. Nếu dùng Visual Studio, cài thêm workload **.NET desktop development**. Mở PowerShell tại thư mục gốc của nhánh hiện tại và chạy:

```powershell
curl.exe --fail --show-error https://api.uitenglishclub.link/health
.\Start-InternetApp.ps1 -ApiUrl 'https://api.uitenglishclub.link'
```

Kết quả health cần có `"status":"ok"`. Script tự build và mở ứng dụng Windows Forms. Nếu không chỉ định URL, launcher dùng biến môi trường hoặc tệp `api-url.local.txt` nếu có, rồi mới dùng tên miền Cloudflare của nhóm. Đăng nhập bằng mã từ ứng dụng xác thực (Google/Microsoft Authenticator); xem [hợp đồng authenticator hiện tại](docs/AUTHENTICATOR.md). Các endpoint gửi/gửi lại email OTP cũ hiện trả về `410` và đã được thay bằng TOTP/recovery code.

- **Bản ZIP Windows x64** — Giải nén toàn bộ và chạy `HospitalUsers.exe`. Xem [hướng dẫn cho người dùng bản ZIP](docs/CLIENT-QUICKSTART.txt).
- **Chế độ quản trị qua mạng riêng Tailscale** — `HospitalUsers.exe --admin http://<SERVER_TAILSCALE_IP>:18082`.
- **Triển khai hoặc cập nhật server Ubuntu** — Xem [hướng dẫn SQL Server, SMTP, API và Cloudflare Tunnel](HospitalApi/README.md#deploy-or-update-the-api-on-ubuntu).

Trong Visual Studio, mở `HospitalUsers/HospitalUsers.csproj`; chọn form và **View Designer** để chỉnh giao diện.

#### Xem giao diện thử nghiệm

```powershell
dotnet run --project UI-Preview/HospitalManagement.csproj
```

Xem [hướng dẫn UI preview](UI-Preview/README.md). Preview là ứng dụng độc lập dùng dữ liệu mô phỏng.

#### Kiểm thử

```powershell
dotnet build HospitalApi/HospitalApi.csproj -c Release
dotnet build HospitalUsers/HospitalUsers.csproj -c Release
dotnet run --project HospitalApi.SmokeTests/HospitalApi.SmokeTests.csproj -c Release
<!-- v0.9.0 - Da xoa lenh --self-test; server smoke suite (HospitalApi.SmokeTests) chiu trach nhiem kiem tra session/JWT -->
dotnet run --project HospitalUsers/HospitalUsers.csproj -- --authenticator-ui-test test-output/authenticator-ui
git diff --check
```

Bộ kiểm thử hiện tại xác minh:
<!-- v0.9.0 - Cap nhat so luong check sau khi bo self-test: 63+17+2+79 = 161 -->
- **`HospitalApi.SmokeTests` (161 checks trong bộ nhớ):** 63 checks JWT/tài khoản/CSI + 17 checks ranh giới mạng quản trị Tailscale + 2 checks header spoofing + 79 checks Authenticator/API, đồng thời xuất ảnh `test-output/smoke-tests/smoke-test-results.png`. Xem phạm vi tại [README smoke test](HospitalApi.SmokeTests/README.md).
- **`HospitalUsers --authenticator-ui-test`:** Kết xuất 4 trạng thái màn hình Authenticator trong `test-output/authenticator-ui/`.

Các kiểm thử bộ nhớ này không thay thế kiểm thử SQL Server thật (`--sql-test`), SMTP/Tailscale/Cloudflare production hoặc phần cứng ESP32 thật.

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

#### Báo cáo và học tập

- [Báo cáo Bài tập 2.2 (Word)](reports/BaoCao_NT106_R14_Nhom1.docx).
- [Hướng dẫn hiểu và phát triển dự án](reports/HuongDan_HieuVaPhatTrienDuAn_VI.md).
- [Rà soát dự án](docs/PROJECT-REVIEW.md).

> Lưu ý: Thư mục `reports/` đã được untrack từ repository. Các file báo cáo là owner-local và không phải phần của project.
<!-- v0.9.0 - Untrack reports/ khoi repository, file van con tren disk -->
- [Quy tắc mỗi commit push trên một nhánh mới](CONTRIBUTING.md).

Trên nhánh này, `HospitalUsers/` là ứng dụng nghiệp vụ chính và `UI-Preview/` là project xem trước độc lập.

## Organization collaboration and policy

Use `docs/` and `reports/` for reviewed project documentation, requirements,
policy decisions, and test evidence. Keep implementation changes in the
appropriate application or API project and document cross-cutting changes
there. The ESP32 CSI work should be added as a separate, clearly documented
integration surface so that existing hospital workflows remain reproducible.

See [CONTRIBUTING.md](CONTRIBUTING.md) for repository contribution and branch
guidance.
