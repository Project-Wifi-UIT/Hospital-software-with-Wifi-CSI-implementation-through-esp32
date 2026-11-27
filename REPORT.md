# Báo cáo triển khai Bài tập 2.2 - Nhóm 1

> Để chạy phiên bản hiện tại trên `main`, xem [README](README.md) và [hướng dẫn API qua Cloudflare](HospitalApi/README.md).
>
> Ghi chú ngày 13/10/2026: nội dung bên dưới là bản nháp lịch sử ngày 09/10.
> Bản nộp cập nhật là [PDF tiếng Việt](output/pdf/BaoCao_BaiTap2_2_QuanLyNguoiDung_VI.pdf),
> cùng [bằng chứng kiểm thử](reports/evidence/2026-10-13/README.md).
> Các trạng thái triển khai bên dưới phản ánh thời điểm viết bản nháp.

Trạng thái: bản nháp kỹ thuật, chưa phải báo cáo đã hoàn tất tất cả kiểm thử tích hợp.
Ngày: 09/10/2026 (Asia/Saigon).
Link Git: chưa cung cấp. Không điền link giả.

## Phạm vi và tài liệu

Đối chiếu BaiTap2.2_QuanLyNguoiDung.pdf và [Network Programming] Nhóm 1.pdf.
Triển khai ba form Windows Forms và SQL Server theo yêu cầu bài 2.2.
Các hình trang 21–24 của thiết kế Nhóm 1 được dùng làm tham khảo bố cục,
màu xanh-trắng, khu vực giới thiệu bên trái và đăng ký hai cột.

## Các điểm điều chỉnh so với bài 2.1

| Thiết kế Nhóm 1 | Triển khai bài 2.2 | Lý do |
|---|---|---|
| TCP Socket, JSON, JWT/Session | Windows Forms gọi lớp dữ liệu SQL Server trực tiếp | Yêu cầu phạm vi bài 2.2; tách lớp để chuyển sang server sau này |
| Đăng nhập sau OTP và phê duyệt | Đăng ký xong được đăng nhập hồ sơ cá nhân | Tiêu chí bài 2.2 yêu cầu đăng nhập bằng tài khoản vừa tạo; không cấp quyền giám sát |
| Bác sĩ/điều dưỡng/kỹ sư được xét cấp quyền | Lưu VaiTroDeNghi để hiển thị hồ sơ | Người dùng không tự cấp quyền bệnh viện; màn hình không có dữ liệu bệnh nhân |
| Ghi nhớ phiên, quên mật khẩu, OTP email | Chưa triển khai các chức năng này | Ngoài phạm vi ba form; không hiển thị nút giả hoặc giả vờ gửi email |
| Pending/blocked và khóa sau 5 lần | Chưa triển khai workflow quyền và rate limiting | Dành cho server của đồ án; không coi bản bài tập là hệ thống bệnh viện hoàn chỉnh |
| Mã nhân viên staff_id | Dùng cột TenDangNhap sẵn có để lưu BV-xxxx | Giữ Users theo bài 2.2, tránh lưu trùng định danh |
| VARCHAR/boolean/enum | NVARCHAR, BIT và CHECK constraint trong SQL Server | Bảo toàn tiếng Việt và phù hợp T-SQL |
| Mật khẩu phần mô tả 12–64 nhưng regex 8–64 | Đăng ký thống nhất 12–64; đăng nhập kiểm tra 8–64, không ép lại độ mạnh | Theo chính sách chi tiết; ghi rõ chỗ mâu thuẫn |
| SHA-256 hoặc bcrypt | PBKDF2-HMAC-SHA256 có salt | Không dùng SHA-256 đơn thuần; theo ví dụ bài 2.2 |
| Regex điện thoại có ký tự \| trong nhóm | `0[35789][0-9]{8}` | Loại bỏ ký tự \| không phải số |
| Email VARCHAR(255), mẫu có hospital.vn / hospitalX.vn | Email NVARCHAR(100), tên miền hospitalX.vn | Giữ độ dài schema bài 2.2; chọn tên miền trong quy tắc và AC |
| Hình có Khoa và Phòng, phần mô tả có department_id và role | Một trường Khoa/Phòng và một trường Vai trò đề nghị | Theo danh mục trường, tránh suy đoán danh sách phòng |
| Cần Admin duyệt vai trò | Admin được bật ngoài biểu mẫu từ Ubuntu; duyệt/từ chối ở AdminForm và có audit log | Người đăng ký không thể chọn quyền Admin |
| Ảnh bệnh viện và màn hình web | Thanh bên đơn sắc và điều khiển WinForms | Bố cục gốc được giữ về cấu trúc; không dùng ảnh chụp làm giao diện |

Khoa không chọn được lưu NULL và hiển thị “Không thuộc khoa”. Họ tên được chuẩn hóa
khoảng trắng, dùng chữ Unicode. Quy tắc không chứa tên trong mật khẩu so sánh không
phân biệt dấu đối với từng thành phần tên từ hai ký tự, và phần tên email.

## Băm mật khẩu

Hàm: Rfc2898DeriveBytes.Pbkdf2, HMAC-SHA256, 600.000 vòng lặp.
Salt: RandomNumberGenerator.GetBytes(16), riêng mỗi tài khoản.
Hash: 32 byte. Salt và hash lưu Base64. Xác minh: CryptographicOperations.FixedTimeEquals.
Hai lần băm cùng mật khẩu tạo salt/hash khác nhau đã được kiểm tra tự động.

## Kết quả kiểm thử hiện có

Build .NET 10: thành công, 0 lỗi và 0 cảnh báo tại lần kiểm tra.
27 kiểm tra tự động: đạt; bao gồm quyền Admin, duyệt/từ chối, Unicode, email/phone sai, độ dài và nội dung
mật khẩu, không truy vấn khi dữ liệu sai, trùng đăng ký, hash, email login,
thông báo xác thực chung, và lỗi SQL thật trong giao diện.

| STT | Ca bắt buộc | Kết quả thực tế hiện tại |
|---|---|---|
| 1 | Đăng ký hợp lệ, thêm Users | Luồng dịch vụ đạt với kho trong bộ nhớ; SQL Server thật chờ migration |
| 2 | Đăng ký trùng tên | Kiểm tra trước và nhánh vi phạm UNIQUE được kiểm tra bằng kho kiểm thử; tích hợp DB chờ |
| 3 | Hai mật khẩu không khớp | Đạt tự động, không gọi lớp dữ liệu |
| 4 | Thiếu ô bắt buộc | Đạt tự động ở validation; đã xem ảnh nhãn lỗi; thao tác focus cần kiểm tra trực tiếp |
| 5 | Đăng nhập đúng, mở form chính | Xác thực/profile đạt bằng dữ liệu kiểm thử; form chính đã render; luồng thật chờ |
| 6 | Sai mật khẩu | Thông báo chung đạt tự động; cần xác nhận bằng tài khoản SQL thật |
| 7 | Tên không tồn tại | Thông báo giống ca 6 đạt tự động |
| 8 | Dừng SQL Server rồi đăng nhập | Đã thử kết nối SQL thật bị từ chối và xác nhận nút bật lại, mật khẩu xóa, lỗi thân thiện; chưa dừng container thật |
| 9 | Nhân viên cố tải hàng chờ Admin | Đạt tự động: bị từ chối |
| 10 | Admin duyệt hoặc từ chối yêu cầu | Đạt tự động trong kho kiểm thử; SQL thật chờ migration |
| 11 | Không cho đổi yêu cầu Nurse thành Doctor | Đạt tự động trong dịch vụ và có điều kiện kiểm tra trong câu lệnh cập nhật SQL |

Ảnh chạy giao diện với dữ liệu kiểm thử được tạo trong test-output/login.png,
register.png, register-errors.png, main.png và connection-error.png. Đây không phải
ảnh chứng minh đăng nhập bằng bản ghi thật trên Ubuntu.

AdminForm yêu cầu trường IsAdmin được bật ngoài biểu mẫu. Vì đây là bài thực hành
Windows Forms kết nối trực tiếp SQL Server bằng một tài khoản DB dùng chung, quyền
Admin chỉ bảo vệ luồng giao diện. Bản này chưa phải ranh giới bảo mật cho bệnh viện;
đồ án cần đưa quyền duyệt lên server, như phần hướng dẫn kiến trúc bài 2.2 yêu cầu.

## Việc còn lại trước khi nộp

1. Chạy migration bằng sudo trên Ubuntu, kiểm tra các cột hồ sơ/Admin và UNIQUE email.
2. Tạo tài khoản nhân viên, bật Admin đầu tiên bằng `promote-admin.sh`, đăng nhập lại,
   rồi xác minh AdminForm với SQL Server thật.
3. Chạy Run-SqlIntegrationTests.ps1 và hoàn tất các ca với SQL Server thật.
4. Dùng `sudo docker stop hospital-sql` cho ca 8 rồi khởi động lại bằng
   `sudo docker start hospital-sql`; ghi lại kết quả thực tế, không đổi cấu hình ứng dụng.
5. Thay ảnh kiểm thử bằng ảnh quy trình thật nếu cần và bổ sung link Git.
6. Kiểm tra Tab/Enter, chuyển form, Hủy, Thoát, Đăng xuất, không để lộ mật khẩu.
