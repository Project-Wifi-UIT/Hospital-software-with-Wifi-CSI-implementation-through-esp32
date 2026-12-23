# Bảng CSI cho hai phòng trình diễn

Mã nguồn được liên kết từ ba dự án hiện có. Dùng HospitalUsers ở chế độ API cho phòng trực. Dùng chế độ `--admin` trên mạng quản trị riêng để quản lý thiết bị. Kỹ thuật viên ESP32 có bổ nhiệm DeviceTechnician còn hiệu lực, quyền ManageDevices và phòng thuộc phạm vi được cấp có thể vào thẳng bảng thiết bị sau khi xác thực nếu không có bổ nhiệm quản lý tài khoản. Khi chỉ có lựa chọn quản lý thiết bị, nút mở bảng có tên **Thiết bị ESP32**. Người có quyền quản lý tài khoản có thể mở **Bảng CSI** từ màn hình quản trị. Nút chỉ xuất hiện khi máy chủ trả về ít nhất một bổ nhiệm phù hợp.

## Cấu hình

| Cấu hình máy chủ | Ý nghĩa |
| --- | --- |
| `ScopedAuthority__Enabled=true` | Bật hệ thống bổ nhiệm hiện có. Cần danh bạ People, Roots, sổ bổ nhiệm và kho workflow hợp lệ. |
| `ScopedAuthority__Rooms__WardA-101=WardA` | Đơn vị quản lý phòng của esp32s3-01 và esp32s3-02. |
| `ScopedAuthority__Rooms__WardA-102=WardA` | Đơn vị quản lý phòng của esp32-03 và esp32-04. |
| `CsiLan__Enabled=true` | Mở hai tuyến nhận dữ liệu. Mặc định tắt. |
| `CsiLan__TokenSha256` | Chuỗi hex 64 ký tự của SHA-256 trên các byte ASCII của token riêng cho bộ chuyển tiếp. Thiếu hoặc sai cấu hình sẽ từ chối giao dịch LAN. |

Giữ các thiết lập mạng quản trị, HTTPS, JWT, MFA và kho SQL hiện có. Dùng quy trình phân ca đã có với Clinical và Phase2 để cấp ca điều dưỡng. Không có thay đổi lược đồ. Kho file cục bộ chỉ dùng cho kiểm thử. Không đưa token hay khóa vào mã nguồn, tham số dòng lệnh hoặc nhật ký.

Trên máy chuyển tiếp, cấp riêng `CSI_HOSPITAL_TOKEN` ngẫu nhiên với 32–512 ký tự ASCII in được, không có khoảng trắng. Đặt `--endpoint` thành URL HTTPS đầy đủ kết thúc bằng `/api/csi/lan`. Giữ nguyên hàng đợi và quy tắc thử lại của Ticket 05.

## Giao dịch LAN

`POST /api/csi/lan` yêu cầu Bearer của bộ chuyển tiếp, `Content-Type: application/fhir+json`, Content-Length từ 1 đến 4096 byte và `Idempotency-Key` bằng SHA-256 hex chữ thường của chính xác nội dung gửi. Xem [mẫu tổng hợp](../tests/SmokeTest/CSI/room-a.json).

Chỉ chấp nhận biểu diễn JSON chuẩn của Ticket 05 (khóa được sắp xếp, không khoảng trắng), gồm một Location, đúng hai Device theo thứ tự triển khai và một Observation cuối với cùng Location ở subject và focus. Kiểm tra toàn bộ các PUT, mã, tham chiếu, model, ID 32 ký tự hex thường, thời gian UTC kết thúc bằng Z (tối đa 5 giây trong tương lai, phần lẻ nếu có gồm 6 chữ số) và trạng thái quiet, motion, ambiguous hoặc offline. Trường thừa, trường trùng, nội dung lâm sàng và tín hiệu thô đều bị loại.

Máy chủ chỉ ghi biên nhận theo ID và bản tóm tắt phòng vào IWorkflowStore. Trả 204 sau khi cả hai đã được ghi. Nếu gián đoạn giữa hai lần ghi, lần thử lại hoàn thiện lịch sử mà không tạo bản trùng. Cùng ID khác nội dung trả 409. Biên nhận chưa có cơ chế tự dọn. Lưu tối đa 100 mẫu mới nhất mỗi phòng theo thời điểm đánh giá. Không nhập tài nguyên vào hồ sơ bệnh nhân hay thay đổi đăng ký thiết bị qua Bundle. Cấu hình cặp thiết bị của bộ chuyển tiếp là cố định. Chuyển phòng trong hệ thống quản lý thiết bị không cập nhật cấu hình cảm biến tại hiện trường.

## Quyền truy cập

Dùng Bearer phiên người dùng. `GET /api/csi/access` và `GET /api/admin/devices/access` trả các lựa chọn gồm appointment, role, scope, rooms, fleet, manage. Mỗi lần đọc dữ liệu hay gửi lệnh cần đúng một `X-Authority-Appointment` của tài khoản hiện hành. Máy chủ kiểm tra lại chuỗi cấp quyền và phạm vi. Phiên không hợp lệ trả 401, thiếu quyền trả 403, ngoài mạng quản trị không thấy các tuyến admin (404). Không dựa vào vai trò do máy khách khai báo.

| Bổ nhiệm | Phạm vi |
| --- | --- |
| StaffNurse | Đúng ca ReadCsi đã kích hoạt cho phòng và bổ nhiệm, tính cả thời điểm bàn giao. Nếu trùng ca, lấy ca đang hoạt động bắt đầu muộn nhất. |
| DirectorOfNursing, WardNurseManager, ChargeNurse, AttendingDoctor | Chỉ đọc trong đơn vị của bổ nhiệm. Dùng hai ca trình diễn 07–19 giờ và 19–07 giờ Việt Nam, giới hạn thêm theo hiệu lực bổ nhiệm. Ủy quyền phê duyệt ca không cấp quyền đọc phòng. |
| DeviceTechnician có ManageDevices | Đọc chẩn đoán, gán thiết bị mới, đổi khóa API và đề xuất chuyển phòng trong phạm vi. |
| ItManager, ServerAdministrator, DatabaseAdministrator | Không được xem bảng thiết bị CSI hoặc gọi hai tuyến access và fleet của bảng này bằng các vai trò trên. Quyền lâm sàng và xác nhận chuyển phòng theo bổ nhiệm riêng vẫn giữ nguyên. |
| Các vai trò còn lại | Không có bảng CSI. Quy trình xác nhận chuyển phòng độc lập vẫn dùng quyền hiện có. |

* `GET /api/csi/rooms/{room}?summary=true&limit=20` trả room, fromUtc, untilUtc, serverUtc và history gồm effectiveUtc và state, mới nhất trước. Giới hạn 1–100, khoảng thời gian bao gồm đầu ca và loại trừ cuối ca. Bỏ tham số summary sẽ đi theo tuyến CSI cũ, kể cả truy cập khẩn cấp. Bảng mới luôn yêu cầu summary.
* `GET /api/admin/devices/fleet` trả danh sách thiết bị theo phạm vi, model theo cấu hình, phòng, trạng thái ngừng, lượt gửi và lỗi từ DeviceRegistry, trạng thái chuyển phòng, thời điểm đo và tốc độ nếu có. Không trả khóa, lý do tự do, lịch sử lâm sàng hay nội dung tín hiệu.
* `POST /api/admin/devices/{deviceId}/console/assign` nhận room và sha256. `/console/rotate` chỉ cần sha256. Dùng hex SHA-256 của **32 byte khóa API sau khi giải mã Base64** được cấp riêng cho thiết bị. Thành công trả 204. Cập nhật sổ thiết bị và nhật ký trong cùng giao dịch. Khóa truyền WSSEC1 tại mạng cảm biến có quy trình cấp riêng.
* `POST /api/admin/devices/{deviceId}/console/remap` nhận room đích, trả id và effectiveAt sau 15 phút. Chuyển mã đề xuất cho người độc lập có ConfirmRoomRemap ở đơn vị đích để xác nhận bằng `POST /api/admin/devices/{deviceId}/remaps/{id}/confirm` hiện có. Bảng thiết bị không tự xác nhận.
* `POST /api/csi/health` dùng X-Device-Id và X-Device-Api-Key (Base64), JSON tối đa 512 byte, Content-Length bắt buộc. Gửi room, atUtc theo UTC trong 30 giây gần nhất và rateHz tùy chọn trong khoảng 0–10000. Chỉ thiết bị đang đăng ký đúng phòng mới ghi được. Thời điểm phải tăng, nếu không trả 409. Nên gửi mỗi 10 giây và tuân thủ giới hạn chung của máy chủ (60 yêu cầu device-csi mỗi phút theo IP, dùng chung với các tuyến thiết bị khác). Ticket 05 không gửi kênh này.

## Giới hạn và kiểm thử

Bảng làm mới khoảng 10 giây một lần. Dữ liệu từ 30 giây trở lên được đánh dấu cũ, kể cả khi mới đồng bộ từ hàng đợi. Nếu không tải được, bảng xóa dữ liệu và báo lỗi. Device trong Bundle và LastSeenUtc của chẩn đoán cũ không chứng minh có nhịp thiết bị thành công. Không có nhịp riêng thì không có thời điểm đo hay tốc độ. Trạng thái phòng chỉ dùng trình diễn, không xác định người, sự hiện diện hay tình trạng sức khỏe.

Chạy tại thư mục gốc với .NET 10 trên Windows.

```powershell
dotnet build HospitalApp.slnx -c Release
dotnet test HospitalApp.slnx -c Release
dotnet run --project tests/SmokeTest/HospitalApi.SmokeTests.csproj -c Release
dotnet run --project tests/SmokeTest/HospitalApi.SmokeTests.csproj -c Release -- --all-hierarchy
```

Bộ kiểm thử console chạy trong lệnh smoke mặc định với máy chủ loopback, tài khoản tổng hợp, đồng hồ giả và kho workflow tạm. Các phép thử không chứng minh kết nối SQL, chất lượng cảm biến, giao diện trên màn hình thật hay khả năng chuyển tiếp qua mạng thực.
