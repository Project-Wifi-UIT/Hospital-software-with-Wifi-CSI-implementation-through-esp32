# Bổ nhiệm theo phạm vi và ủy quyền có thời hạn

`ScopedAuthority:Enabled` mặc định là `false`. Khi bật cùng API lâm sàng, bật cả `Clinical:Phase2:Enabled`. Chế độ Phase 2 hiện có đọc `Clinical:Phase2:Appointments` khi cờ mới tắt. Khi bật cờ mới, luồng đọc ảnh lấy thẩm quyền từ sổ bổ nhiệm và cần tạo phân công mới theo phạm vi đơn vị. Xem tổng hợp toàn bộ 13 hạng mục, các tuyến mới, migration 009 và quy trình chuyển đổi tại [Kiến trúc phân cấp thẩm quyền](AUTHORITY-HIERARCHY.md).

## Cấu hình pilot

Áp dụng migration 008 và [009-authority-audit.sql](../database/009-authority-audit.sql) sau 006 và 007 để `SecurityAuditLogs` lưu bổ nhiệm cùng giao dịch với thay đổi trạng thái và `TokenVersion`, đồng thời `dbo.AuthorityAudit` ghi nhật ký append-only cho mọi quyết định thẩm quyền, khẩn cấp, điều tra, xuất báo cáo, bảo trì, thiết bị và chuyển đổi. Manifest của `deploy-authenticator.py` có đủ migration 002 đến 009. Một tiến trình API cục bộ có thể dùng `Workflow:LocalPath`. Với SQL, các tiến trình dùng chung một cơ sở dữ liệu chia sẻ khóa thẩm quyền.

`ScopedAuthority:People:<StaffId>` lưu `AccountId` và danh sách `Scopes` đã xác minh. API đối chiếu cả hai khóa danh tính với kho tài khoản hiện hành. Bổ nhiệm toàn viện yêu cầu danh bạ của người nhận có phạm vi `*`. Cấu hình Owner gốc và quy trình khôi phục Owner với hai người phê duyệt có thể cấp quyền cho tài khoản đã được duyệt khi chưa có phạm vi toàn viện trong danh bạ. Khởi tạo và chuyển giao Owner vẫn cần phạm vi `*`. Mã đơn vị phân biệt chữ hoa và chữ thường.

`Clinical:Patients:<index>:OrganizationScope` là đơn vị chịu trách nhiệm của bệnh nhân, do người vận hành gắn vào bản ghi cấu hình. `Clinical:Patients:<index>:Scope` là GUID riêng của bệnh nhân. Luồng đọc ảnh cần bổ nhiệm đúng đơn vị, phân công `ReadImaging` cho đúng bệnh nhân và bác sĩ, thời hạn còn hiệu lực và sự đồng ý điều trị. Sau khi đổi gắn kết đơn vị, tạo phân công mới phù hợp.

`ScopedAuthority:Roots:<guid dạng N>` chứa `AccountId`, `StaffId`, `Role`, `Scope`, `ValidFrom` và `ValidUntil`. Pilot dùng một `Owner` có phạm vi `*` và lãnh đạo `ClinicalLeader` trong từng đơn vị cần thử. Tài khoản gốc cần ở trạng thái `APPROVED`. Lãnh đạo lâm sàng cần danh tính bác sĩ đã duyệt, đúng đơn vị. API tải danh bạ và bổ nhiệm gốc khi khởi động. Ticket 04 tiếp quản bootstrap bền vững, chuyển giao và khôi phục Owner.

```json
{
  "ScopedAuthority": {
    "Enabled": true,
    "People": {
      "BV-A001": { "AccountId": 1, "Scopes": ["*"] },
      "BV-D004": { "AccountId": 4, "Scopes": ["Imaging"] },
      "BV-D005": { "AccountId": 5, "Scopes": ["Imaging"] }
    },
    "Roots": {
      "6d52cbd0b3d14d3aa739fddc80c69e58": {
        "AccountId": 1, "StaffId": "BV-A001", "Role": "Owner", "Scope": "*",
        "ValidFrom": "2026-12-01T00:00:00Z", "ValidUntil": "2026-12-02T00:00:00Z"
      },
      "b8cf43c970564bac935ed3ee0ec15b5c": {
        "AccountId": 4, "StaffId": "BV-D004", "Role": "ClinicalLeader", "Scope": "Imaging",
        "ValidFrom": "2026-12-01T00:00:00Z", "ValidUntil": "2026-12-02T00:00:00Z"
      }
    }
  }
}
```

Thay các khóa và thời điểm minh họa bằng giá trị cho lượt thử. Khai báo các tài khoản tham gia với `AccountId` thực tế từ kho xác thực cục bộ.

## Thao tác qua HTTP

Gửi yêu cầu trên cổng quản trị riêng Tailscale với bearer của tài khoản đã xác thực. Thêm đúng một tiêu đề `X-Authority-Appointment` chọn bổ nhiệm của người giữ phiên. Máy chủ lấy người thực hiện từ phiên và chỉ dùng GUID trong tiêu đề để tra cứu bổ nhiệm.

| Thao tác | Tuyến dưới `/api/admin` | Dữ liệu |
| --- | --- | --- |
| Cấp mới | `POST /authority/appointments` | `targetStaffId`, `role`, `scope`, `capabilities`, `delegable`, `validUntil`, `kind`, `reissues` tùy chọn. Trả 201 cùng ID mới và cờ `pending`. |
| Xem một hồ sơ | `GET /authority/appointments/{id}` | Kết quả gồm người cấp, bổ nhiệm cha, điều kiện gốc, quyết định và cờ `effective`. |
| Xem lịch sử | `GET /authority/appointments` | Bổ nhiệm đang dùng giới hạn những bản ghi có thể xem. |
| Duyệt, kích hoạt, thu hồi | `POST /authority/appointments/{id}/{operation}` | `operation` là `approve`, `activate` hoặc `revoke`. ID xác định điều kiện bất biến đã xem trước khi quyết định. |
| Quản trị tài khoản | `PUT /users/{staffId}/{action}` | `action` là `suspend`, `unsuspend` hoặc `revoke-sessions`. Một bổ nhiệm có `ManageAccounts` phải phủ toàn bộ phạm vi đích. API tăng `TokenVersion` và ghi `SecurityAuditLogs.AppointmentId`. |
| Thu hồi phân công đọc ảnh | `POST /clinical/patients/{patientId}/grants/{staffId}/revoke` | `{"permission":"ReadImaging","rotate":false}`. Bổ nhiệm có `ManageAccounts` phải phủ đơn vị đã xác minh của bệnh nhân và nhân viên. |

Ví dụ PowerShell cho bước Owner cấp quản trị viên. Dùng bearer từ phiên cục bộ riêng và địa chỉ cổng quản trị đã cấu hình.

```powershell
$ownerHeaders = @{
    Authorization = "Bearer $ownerBearer"
    'X-Authority-Appointment' = $ownerAppointmentId
}
$request = @{
    targetStaffId = 'BV-D002'
    role = 'Administrator'
    scope = 'Imaging'
    capabilities = 'AppointOfficer, ManageAccounts'
    delegable = 'None'
    validUntil = $expiryUtc
    kind = 'Appointment'
}
$parameters = @{
    Method = 'Post'
    Uri = "$adminOrigin/api/admin/authority/appointments"
    Headers = $ownerHeaders
    ContentType = 'application/json'
    Body = ($request | ConvertTo-Json)
}
$issued = Invoke-RestMethod @parameters
```

1. Dùng bearer người quản trị vừa được bổ nhiệm và `$issued.id` để cấp `Officer` với `Activate`. Dùng bổ nhiệm `ClinicalLeader` để cấp `ClinicalApprover` với `ApprovePersonnel, ApproveImaging`. Bổ nhiệm cấu trúc có hiệu lực khi cấp nếu chuỗi cha hợp lệ. Người cấp phải khác người nhận.
2. Lãnh đạo đề nghị `AttendingDoctor` hoặc `ResidentDoctor` với `kind=Appointment` và `capabilities=Sponsor` hoặc `None`. ClinicalApprover khác người cấp và người nhận đọc bản ghi rồi gọi `approve`. Officer khác người nhận và người duyệt gọi `activate`.
3. Người có bổ nhiệm với `delegable=Sponsor` có thể đề nghị `kind=Delegation` để cấp `Sponsor` cho người khác cùng vai trò và đơn vị, với hạn ngắn hơn hoặc bằng grant cha. Giữ `delegable=None` khi cần kết thúc chuỗi cấp tiếp. Ủy quyền cũng cần `approve` và `activate`. Người duyệt hành chính dùng `ManageAccounts`. Người duyệt lâm sàng dùng `ApprovePersonnel`. Người giữ quyền không thể tự duyệt hoặc duyệt quyền của người cấp trên trong chuỗi của mình.
4. Dùng các bước `sponsor`, `approve`, `activate` của `POST /api/clinical/patients/{patientId}/imaging-assignments/{assignmentId}/{operation}` như Phase 2. Body giữ `terms`, `expectedRevision`, `actorAppointment`, `recipientAppointment` và `careNeed` tại bước bảo trợ. Đặt `terms.patientScope` bằng GUID cấu hình cho bệnh nhân trên tuyến. Giữ nguyên điều kiện phân công qua ba bước. Bổ nhiệm của người bảo trợ, người duyệt và Officer cần thuộc ba người khác nhau.
5. Khi chuỗi cha bị thu hồi hoặc hết hạn, quyền phụ thuộc dừng cho phiên hiện tại. Cấp lại bằng `POST /authority/appointments` với `reissues` trỏ ID cũ, giữ người nhận, vai trò, đơn vị và quyền, chọn hạn mới và cha đang hợp lệ. Duyệt và kích hoạt lại khi vai trò yêu cầu. Phân công chứa ID cũ vẫn mất hiệu lực. Đình chỉ tài khoản chặn quyền trong thời gian đình chỉ. Khôi phục yêu cầu đăng nhập mới và chỉ phục hồi quyền có chuỗi còn hiệu lực.

Trong chế độ mới, các tuyến legacy duyệt tài khoản đang chờ và phân phòng trả 403. Pilot bắt đầu từ tài khoản đã xác minh. Chuyển đổi tài khoản và phân phòng theo mô hình mới thuộc các ticket tiếp theo.

## Kiểm chứng cục bộ

```powershell
dotnet run --project HospitalApi.SmokeTests/HospitalApi.SmokeTests.csproj -c Release -- --scoped-appointments
dotnet run --project HospitalApi.SmokeTests/HospitalApi.SmokeTests.csproj -c Release -- --all-hierarchy
dotnet run --project HospitalApi.SmokeTests/HospitalApi.SmokeTests.csproj -c Release -- --dicom-release-sql database
dotnet run --project HospitalApi.SmokeTests/HospitalApi.SmokeTests.csproj -c Release -- --clinical-assignment
```

Suite HTTP dùng kho workflow file tạm, tài khoản giả và upstream Orthanc mô phỏng. Suite SQL tạo và xóa cơ sở dữ liệu LocalDB dùng một lần. Suite SQL kiểm tra cạnh tranh giữa hai kết nối độc lập và giải phóng khóa khi callback lỗi. Migration 008 và thao tác thay đổi tài khoản được kiểm tra trên bảng tổng hợp.
