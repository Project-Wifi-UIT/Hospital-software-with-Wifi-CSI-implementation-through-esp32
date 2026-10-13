# Bằng chứng kiểm thử ngày 13/10/2026

Nhánh nộp do nhóm xác nhận: `feature/hospital-internet-api`.
Mã nguồn: [c99f2b5](https://github.com/25520840-code/Networking-Lab/commit/c99f2b51434db26f1a47fc616720731ae2daf6a6).

| Bộ kiểm thử | Kết quả | Phạm vi |
| --- | --- | --- |
| report-self/self-test.txt | 28 PASS | Kho dữ liệu trong bộ nhớ, UI và kết nối bị từ chối |
| api-test.txt | 51 PASS | HTTP API, OTP, reset, session; repository và hộp thư giả |
| sql-report/sql-test.txt | 10 PASS | SQL Server trên Ubuntu: đăng ký, UNIQUE, hash/salt, đăng nhập, LastLogin, lỗi UI |
| ui-report/ui-test.txt | 26 PASS | SQL cô lập; Tab/Enter/Escape, chuyển ba form, dừng và phục hồi container |

Log API chỉ giữ các dòng kết quả PASS và tổng số; không kèm log HTTP kỹ thuật.
Các log khác giữ nguyên kết quả của từng bộ. Dòng `pending` trong self-test mô tả
phạm vi của riêng bộ đó; bằng chứng SQL nằm ở hai bộ tích hợp riêng.
Không cộng các số PASS thành số yêu cầu độc lập.

Ảnh chỉ dùng dữ liệu tổng hợp. Không có mật khẩu, OTP, chuỗi kết nối hoặc SMTP secret
trong bằng chứng nộp. Chuỗi kết nối giả `offline_test` trong mã SelfTest chỉ dùng cổng
loopback đóng để kiểm tra lỗi, không phải tài khoản thật.

SQL thử dừng lúc 15:31:51 UTC và đăng nhập phục hồi lúc 15:31:57 UTC.
Container `hospital-course-sql-test` và credential tạm đã được xóa sau kiểm thử;
container `hospital-sql` không bị dừng. Hai tài khoản SQL tổng hợp của bộ SQL riêng
vẫn PENDING, không có quyền admin; không có mật khẩu được lưu vào bằng chứng.

## Chạy lại

1. Windows: `dotnet build HospitalUsers/HospitalUsers.csproj -c Release`.
2. Chạy EXE trong `HospitalUsers/bin/Release/net10.0-windows` với
   `--self-test test-output/report-self`.
3. `dotnet run --project HospitalApi.SmokeTests/HospitalApi.SmokeTests.csproj -c Release`.
4. Để chạy SQL tích hợp, kiểm tra cấu hình SSH riêng trong các runner trước khi chạy.
   `Run-SqlIntegrationTests.ps1` tạo hai tài khoản tổng hợp trong DB đã cấu hình.
5. Ca UI/outage: trên Ubuntu chạy `sudo bash run-isolated-sql-test.sh` từ tài khoản
   thường; khi thấy READY, chạy `Run-UiIntegrationTests.ps1` trên Windows.
   Cần image của container SQL hiện có và SSH đã xác minh host key. Runner chỉ
   điều khiển fixture, không có quyền dừng SQL chính. Fixture tự dọn sau 15 phút.
   Script từ chối nếu thư mục hoặc container thử cũ còn tồn tại; kiểm tra lần chạy
   trước đã kết thúc và lưu log cần thiết trước khi đổi tên thư mục thử cũ.

Phím được kiểm tra bằng `ProcessDialogKey` của form, cùng controls, event handler,
vòng lặp thông điệp WinForms và SQL thật. Không tuyên bố đã bấm bàn phím vật lý,
kiểm tra mọi mức DPI, mọi tổ hợp lỗi, migration admin/reset hoặc Gmail gửi thật.

## Tạo lại báo cáo PDF

Trên Windows có Arial, cài Python cùng `reportlab` và `pypdfium2`, sau đó chạy
`python reports/build_assignment_report.py` từ repository.
PDF được ghi vào `output/pdf`, ảnh QA vào `tmp/pdfs/report-qa`.
Builder dùng ảnh đã kiểm tra trong thư mục bằng chứng này.
