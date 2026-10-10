# HospitalManagement — Windows Forms UI preview

Project chính: `D:\HospitalManagement\HospitalManagement.csproj`.

## Mở và chạy

- Mở file `HospitalManagement.csproj` bằng Visual Studio có hỗ trợ .NET 10 và workload .NET desktop development, sau đó nhấn F5.
- Hoặc mở `bin\Debug\net10.0-windows\HospitalManagement.exe`.
- Trong terminal tại `D:\HospitalManagement`, có thể dùng `dotnet run`.

## Xem luồng giao diện

- Đăng nhập: nhập thông tin bất kỳ hoặc bấm **Xem thử với tài khoản mẫu**.
- Đăng ký: bấm **Điền dữ liệu mẫu** hoặc điền đầy đủ các trường và đồng ý điều khoản.
- OTP: nhập 6 chữ số bất kỳ. Có thể dán cả mã bằng Ctrl+V; ô nhập tự chuyển tiếp và hỗ trợ Backspace, mũi tên trái/phải.
- Enter thực hiện hành động chính. Escape quay lại. Tab di chuyển giữa các controls.
- Các nút **Hiện/Ẩn** đổi cách hiển thị mật khẩu. Thông tin được giữ khi quay lại hoặc thay đổi kích thước cửa sổ.
- Bộ đếm OTP và gửi lại chỉ mô phỏng trạng thái giao diện. Không gửi email. Khi hết hạn, bấm Gửi lại mã để đặt lại bộ đếm.
- Giao diện có kiểm tra cục bộ trường trống, mật khẩu khớp và định dạng độ mạnh mật khẩu; không xác thực tài khoản thật.

## Bố cục

Khối nội dung tự căn giữa, có giới hạn chiều rộng và điều chỉnh theo DPI. Ở cửa sổ nhỏ, hình bên trái được ẩn để dành chỗ cho form; các trường đăng ký chuyển thành một cột khi đủ hẹp. Khi chiều cao không đủ, trang cuộn theo chiều dọc; không cắt nội dung hoặc kéo giãn controls theo fullscreen.

UI dựng bằng C# trong `MainForm.cs`; controls vẽ bo góc và biểu tượng trong `ThemeControls.cs`. Các biểu tượng được vẽ bằng hình học, không cần font icon hoặc thư viện bên ngoài. Dải hình bệnh viện bên trái lấy từ ảnh tham chiếu do người dùng cung cấp, được vẽ liên tục, không lặp nền.

Đây là bản xem trước gồm 5 màn hình. Chưa triển khai TCP, database, OTP/email hoặc xác thực thật. Dữ liệu nhập chỉ giữ trong bộ nhớ trong thời gian ứng dụng đang chạy.

## Kết xuất kiểm tra dành cho phát triển

`dotnet run -- --capture-ui <thư-mục-ảnh>` kết xuất cả 5 màn hình ở bốn kích thước và ghi kết quả kiểm tra điều hướng, giữ dữ liệu, OTP, mật khẩu, bố cục. Chế độ này dùng form ẩn khỏi màn hình và tự thoát khi xong.
