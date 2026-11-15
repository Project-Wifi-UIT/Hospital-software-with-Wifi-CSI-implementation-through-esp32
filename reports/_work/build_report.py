# Tao bao cao Word giai thich ma nguon va hinh kien truc.
# Cac moc dong va noi dung bao cao la du lieu lich su, can soat lai khi tao ban moi.
from pathlib import Path
import json
import re
from datetime import date
from docx import Document
from docx.shared import Cm, Pt, RGBColor
from docx.enum.text import WD_ALIGN_PARAGRAPH
from docx.enum.table import WD_TABLE_ALIGNMENT, WD_CELL_VERTICAL_ALIGNMENT
from docx.oxml import OxmlElement
from docx.oxml.ns import qn
from PIL import Image, ImageDraw, ImageFont

ROOT = Path(__file__).resolve().parents[2]
OUT = ROOT / 'reports'
WORK = OUT / '_work'
OUT.mkdir(exist_ok=True)
WORK.mkdir(exist_ok=True)
doc = Document()
sec = doc.sections[0]
sec.page_width, sec.page_height = Cm(21), Cm(29.7)
sec.top_margin, sec.bottom_margin = Cm(1.8), Cm(1.8)
sec.left_margin, sec.right_margin = Cm(2), Cm(2)
sec.footer_distance = Cm(.8)
styles = doc.styles
# Remove the default Word template border beneath Title.
for border in list(styles.element.iter(qn('w:pBdr'))):
    border.getparent().remove(border)
for name in ['Normal', 'Title', 'Subtitle', 'Heading 1', 'Heading 2', 'Heading 3']:
    styles[name].font.name = 'Arial'
    styles[name].font.color.rgb = RGBColor(0, 0, 0)
styles['Normal'].font.size = Pt(10.5)
styles['Normal'].paragraph_format.space_after = Pt(6)
styles['Normal'].paragraph_format.line_spacing = 1.12
styles['Title'].font.size = Pt(25)
styles['Title'].font.bold = True
styles['Subtitle'].font.size = Pt(12)
for name, size in [('Heading 1', 17), ('Heading 2', 13), ('Heading 3', 11.5)]:
    styles[name].font.size = Pt(size)
    styles[name].font.bold = True
    styles[name].paragraph_format.space_before = Pt(12)
    styles[name].paragraph_format.space_after = Pt(6)
    styles[name].paragraph_format.keep_with_next = True
code_style = styles.add_style('Source code', 1)
code_style.font.name = 'Consolas'
code_style.font.size = Pt(8.5)
code_style.paragraph_format.space_after = Pt(0)
code_style.paragraph_format.line_spacing = 1
code_style.paragraph_format.left_indent = Cm(.1)
footer = sec.footer.paragraphs[0]
footer.alignment = WD_ALIGN_PARAGRAPH.CENTER
footer.add_run('Trang ').font.size = Pt(9)
field = OxmlElement('w:fldSimple')
field.set(qn('w:instr'), 'PAGE')
footer._p.append(field)
doc.core_properties.title = 'Báo cáo giải thích mã nguồn quản lý người dùng bệnh viện'
doc.core_properties.subject = 'Windows Forms C# SQL Server và phương án PostgreSQL'
doc.core_properties.author = 'Nhóm 1'

def p(text, bold=False):
    para = doc.add_paragraph()
    run = para.add_run(text)
    run.bold = bold
    return para

def h(text, level=1):
    return doc.add_heading(text, level)

def code(text, numbered=False, start=1):
    lines = text.splitlines()
    for i, line in enumerate(lines, start):
        para = doc.add_paragraph(style='Source code')
        if len(lines) <= 12:
            para.paragraph_format.keep_with_next = i < start + len(lines) - 1
        para.add_run(f'{i:03d}  {line}' if numbered else line)
    doc.add_paragraph().paragraph_format.space_after = Pt(2)

def table(headers, rows, widths):
    t = doc.add_table(rows=1, cols=len(headers))
    t.alignment = WD_TABLE_ALIGNMENT.CENTER
    t.autofit = False
    for c,w in zip(t.columns,widths):
        c.width = Cm(w)
    for cell, text, w in zip(t.rows[0].cells, headers, widths):
        cell.width = Cm(w)
        cell.text = text
    for values in rows:
        for cell,text,w in zip(t.add_row().cells,values,widths):
            cell.width = Cm(w)
            cell.text = str(text)
    borders = OxmlElement('w:tblBorders')
    for edge in ['top','left','bottom','right','insideH','insideV']:
        el = OxmlElement('w:'+edge)
        el.set(qn('w:val'),'single');el.set(qn('w:sz'),'4');el.set(qn('w:color'),'D9D9D9')
        borders.append(el)
    t._tbl.tblPr.append(borders)
    for ri,row in enumerate(t.rows):
        trpr = row._tr.get_or_add_trPr()
        if ri == 0:
            trpr.append(OxmlElement('w:tblHeader'))
        no_split = OxmlElement('w:cantSplit');trpr.append(no_split)
        for ci,cell in enumerate(row.cells):
            cell.vertical_alignment = WD_CELL_VERTICAL_ALIGNMENT.CENTER
            tcpr=cell._tc.get_or_add_tcPr()
            shade=OxmlElement('w:shd');shade.set(qn('w:fill'),'DDE7EF' if ri==0 else ('F6F8FA' if ri%2==0 else 'FFFFFF'));tcpr.append(shade)
            margins=OxmlElement('w:tcMar')
            for edge in ['top','left','bottom','right']:
                el=OxmlElement('w:'+edge);el.set(qn('w:w'),'90');el.set(qn('w:type'),'dxa');margins.append(el)
            tcpr.append(margins)
            for para in cell.paragraphs:
                para.paragraph_format.space_after=Pt(2)
                para.paragraph_format.line_spacing=1.05
                for run in para.runs:
                    run.font.size=Pt(9)
                    run.bold=ri==0
    doc.add_paragraph().paragraph_format.space_after=Pt(2)
    return t

def picture(path, width=17):
    para=doc.add_paragraph()
    para.alignment=WD_ALIGN_PARAGRAPH.CENTER
    inline=para.add_run().add_picture(str(path),width=Cm(width))
    inline._inline.docPr.set('descr',path.stem.replace('_',' '))

def diagram():
    font=ImageFont.truetype(r'C:\Windows\Fonts\arial.ttf',26)
    small=ImageFont.truetype(r'C:\Windows\Fonts\arial.ttf',22)
    im=Image.new('RGB',(1600,590),'white');dr=ImageDraw.Draw(im)
    boxes=[(30,35,480,250),(575,35,1025,250),(1120,35,1570,250)]
    texts=[['WINDOWS LAPTOP','WinForms C#','Forms → Services → Repository'],['SSH TUNNEL','Laptop 127.0.0.1:11433','→ Ubuntu 127.0.0.1:1433'],['UBUNTU PC','192.168.1.42','Docker hospital-sql','SQL Server QuanLyNguoiDung']]
    for b,ls in zip(boxes,texts):
        dr.rounded_rectangle(b,12,outline='#B0B0B0',width=2)
        for i,t in enumerate(ls):
            dr.text(((b[0]+b[2])/2,b[1]+32+i*40),t,font=font if i==0 else small,fill='black',anchor='mt')
    for x in [490,1035]:
        dr.line((x,140,x+65,140),fill='black',width=3);dr.polygon([(x+65,140),(x+53,132),(x+53,148)],fill='black')
    dr.text((800,295),'Kiến trúc đang dùng trong mã nguồn',font=font,fill='black',anchor='mt')
    dr.text((800,375),'Phương án phát triển cho hospital CSI',font=font,fill='black',anchor='mt')
    dr.text((800,427),'ESP32 → dịch vụ thu CSI → API có xác thực → PostgreSQL',font=font,fill='black',anchor='mt')
    dr.text((800,477),'WinForms → API kiểm tra quyền → hồ sơ và quyết định phê duyệt',font=small,fill='black',anchor='mt')
    dr.text((800,527),'API và thu CSI chưa được triển khai trong dự án này',font=small,fill='black',anchor='mt')
    path=WORK/'architecture.png';im.save(path);return path

coverage=[]
def source_file(number, filename, summary, blocks):
    lines=(ROOT/filename).read_text(encoding='utf-8-sig').splitlines()
    display_name = 'Migration hồ sơ SQL Server' if filename.endswith('.sql') else Path(filename).stem
    h(f'{number}  {display_name}',2)
    p(f'Tệp nguồn: {filename}. Tổng số dòng: {len(lines)}.',True)
    p(summary)
    starts=[b[0] for b in blocks]
    assert starts[0]==1 and starts==sorted(set(starts))
    for idx,(start,title,paras) in enumerate(blocks):
        end=starts[idx+1]-1 if idx+1<len(starts) else len(lines)
        assert start<=end
        h(title,3)
        p(f'Mã nguồn dòng {start} đến {end}.').paragraph_format.keep_with_next = True
        code('\n'.join(lines[start-1:end]),True,start)
        for text in paras:p(text)
        coverage.append({'file':filename,'start':start,'end':end,'title':title})

doc.add_paragraph('Báo cáo giải thích mã nguồn\nquản lý người dùng bệnh viện','Title')
doc.add_paragraph('Windows Forms C# và thiết kế cơ sở dữ liệu PostgreSQL','Subtitle')
p('Nhóm 1 • Bài tập 2.2 • Ngày 09 tháng 10 năm 2026')
p('Dự án cung cấp các chức năng đăng ký nhân viên, đăng nhập, xem hồ sơ và phê duyệt vai trò. Báo cáo trình bày từng nhóm lệnh trong toàn bộ 13 tệp C#, giải thích cấu trúc dữ liệu, cách các lớp phối hợp và quy trình sử dụng trên Windows cùng máy chủ Ubuntu.')
p('Phiên bản mã nguồn được phân tích hiện kết nối SQL Server bằng Microsoft.Data.SqlClient. Phần PostgreSQL là thiết kế chuyển đổi tương đương, có script tạo bảng riêng và hướng dẫn sửa lớp dữ liệu. Ứng dụng hiện tại chưa thể kết nối PostgreSQL chỉ bằng cách thay chuỗi kết nối. Các chức năng thu CSI từ ESP32, API, JWT, OTP và xác thực nhiều yếu tố chưa nằm trong mã nguồn này.',True)
h('Nội dung báo cáo',1)
for text in ['1  Phạm vi và cấu trúc dự án','2  Cấu trúc dữ liệu và luồng vận hành','3  Giải thích từng đoạn mã C#','4  Giải thích SQL Server và script triển khai','5  Thiết kế SQL cho PostgreSQL','6  Những thay đổi C# khi dùng PostgreSQL','7  Hướng dẫn cài đặt và sử dụng','8  Kiểm thử và xử lý lỗi','9  Thuật ngữ và tài liệu tham khảo']:
    p(text)
p('Cách đọc: chương 3 trích nguyên văn mã nguồn theo các khoảng dòng liên tiếp. Mỗi đoạn được giải thích ngay bên dưới. Số dòng thuộc bản mã nguồn tại thời điểm lập báo cáo; Word tự ngắt dòng dài khi hiển thị. Hướng dẫn thao tác thực tế nằm ở chương 7.')
doc.add_page_break()
h('1  Phạm vi và cấu trúc dự án')
p('Thư mục dự án trên Windows là D:\\Doc\\[Network Programming]\\BaiTap2.2. Tệp HospitalUsers.csproj tạo ứng dụng desktop dành cho Windows với .NET 10. Cơ sở dữ liệu đang đặt trên PC Ubuntu, còn Windows Forms chạy trên laptop. Như vậy dữ liệu tài khoản không nằm trong thư mục source và không được gửi lên Git cùng mã nguồn.')
table(['Thành phần','Vai trò'],[
('Program.cs','Điểm khởi chạy và lắp ghép dịch vụ với kho dữ liệu'),
('Models','Các record User, Registration và OperationResult'),
('Forms','AppForm, LoginForm, RegisterForm, MainForm, AdminForm'),
('Services','Validation, AuthService, AdminService'),
('Security','PasswordHasher tạo và xác minh mật khẩu đã băm'),
('Data','IUserRepository và UserRepository thực hiện SQL'),
('Diagnostics','SelfTest kiểm tra logic và trạng thái form'),
('database','002-profile.sql, apply-profile.sh, promote-admin.sh'),
('Start-App.ps1','Build ứng dụng, đọc cấu hình qua SSH và tạo tunnel')],[4,13])
h('1 1  Cấu hình biên dịch',2)
code((ROOT/'HospitalUsers/HospitalUsers.csproj').read_text(encoding='utf-8-sig'))
p('Microsoft.NET.Sdk cung cấp hệ thống build. OutputType=WinExe tạo ứng dụng giao diện; TargetFramework=net10.0-windows và UseWindowsForms=true bật Windows Forms. ImplicitUsings giảm số câu lệnh using phải khai báo; Nullable bật cảnh báo khi dùng giá trị có thể null. PackageReference nạp Microsoft.Data.SqlClient 7.1.1 để giao tiếp SQL Server. PostgreSQL cần driver Npgsql và các thay đổi ở chương 6.')
h('1 2  Cách tổ chức giao diện',2)
p('Toàn bộ điều khiển được tạo bằng C# trong constructor. Dự án không dùng các tệp Designer.cs hoặc bố cục kéo thả trong mã nguồn hiện có. AppForm là lớp nền, giúp các form dùng cùng màu sắc, thanh bên, nhãn, nút và ô nhập. Các tọa độ Point và Size là vị trí và kích thước điều khiển trong vùng Content.')
h('1 3  Xác thực và phân quyền',2)
p('Xác thực trả lời người dùng là ai, dựa trên mã nhân viên hoặc email và mật khẩu. Phân quyền quyết định tài khoản được thực hiện thao tác nào. IsAdmin là cờ quyền quản trị ứng dụng; RequestedRole là vai trò đề nghị; ApprovedRole là vai trò được duyệt. Doctor, Nurse và Edge_Engineer không phải tài khoản hay role SQL của cơ sở dữ liệu. Nhiều vai trò không đồng nghĩa với xác thực nhiều yếu tố như mật khẩu kết hợp OTP.')

h('2  Cấu trúc dữ liệu và luồng vận hành')
picture(diagram())
p('Hình 1. Kiến trúc hiện tại và vị trí dự kiến của API trong hệ thống CSI.')
h('2 1  Trách nhiệm của các lớp',2)
p('Forms nhận dữ liệu và hiển thị kết quả. Validation kiểm tra đầu vào. AuthService xử lý đăng ký và đăng nhập, gọi PasswordHasher và IUserRepository. AdminService kiểm tra điều kiện duyệt. UserRepository quản lý kết nối, tham số SQL và giao dịch. Các form không tự viết câu SQL; tuy nhiên MainForm tự tạo thêm repository khi mở màn hình admin, nên phần khởi tạo phụ thuộc vẫn còn nằm trong lớp giao diện.')
p('IUserRepository cho phép thay kho SQL Server bằng kho trong bộ nhớ trong SelfTest. Nếu đổi sang PostgreSQL, nên tạo PostgresUserRepository thực hiện cùng interface. Khi đó phần lớn logic validation, băm mật khẩu và bố cục các form có thể giữ lại; việc khởi tạo repository trong Program và MainForm cần chuyển sang driver mới hoặc truyền dịch vụ vào từ ngoài.')
h('2 2  Các bảng tài khoản',2)
table(['Cột SQL Server','Ý nghĩa','Cột PostgreSQL'],[
('UserId','Khóa chính của tài khoản','user_id'),('TenDangNhap','Mã nhân viên BV để đăng nhập','staff_id'),
('HoTen và Email','Danh tính và email nội bộ','full_name và email'),('Salt và MatKhauBam','Salt và hash Base64','salt và password_hash'),
('KhoaPhong','Khoa hoặc phòng có thể để trống','department'),('VaiTroDeNghi','Vai trò do người đăng ký đề nghị','requested_role'),
('SoDienThoai','Số điện thoại nhân viên','phone'),('DongYBaoMat','Đã đồng ý cam kết hay chưa','consent'),
('NgayTao và LanDangNhapCuoi','Mốc tạo và lần đăng nhập mới nhất','created_at và last_login'),
('IsAdmin','Quyền mở và xử lý màn hình admin','is_admin'),('ApprovalStatus','PENDING APPROVED hoặc REJECTED','approval_status'),
('ApprovedRole','Vai trò được duyệt','approved_role'),('ApprovedAt và ApprovedBy','Thời gian và người xử lý','approved_at và approved_by')],[5,7,5])
p('ApprovalAudit lưu mỗi quyết định với AuditId, AdminUserId, StaffUserId, Decision, ApprovedRole và ActionAt. AdminUserId và StaffUserId đều tham chiếu UserId trong Users: một tài khoản admin có thể tạo nhiều bản ghi audit; một tài khoản nhân viên cũng có thể được tham chiếu bởi nhiều bản ghi audit. Schema hiện tại không tự giới hạn một audit cho mỗi người dùng. ApprovedBy trong migration SQL Server chỉ là INT, chưa có khóa ngoại; bản PostgreSQL đề xuất bổ sung khóa ngoại cho cột tương ứng.')
h('2 3  Đăng ký',2)
p('RegisterForm đọc các ô thành Registration. AuthService gọi Validation.Register; dữ liệu sai được trả về ngay và không mở kết nối DB. Với dữ liệu đúng, dịch vụ chuẩn hóa tên, mã và email, kiểm tra tài khoản trùng, băm mật khẩu rồi INSERT. Trạng thái mới mặc định PENDING, IsAdmin mặc định false. Vai trò trong ô đăng ký chỉ là đề nghị, không tự cấp quyền admin hoặc quyền truy cập CSI.')
h('2 4  Đăng nhập',2)
p('LoginForm gọi AuthService.LoginAsync. Dịch vụ kiểm tra định dạng, tìm tài khoản theo mã hoặc email, tính lại PBKDF2 để so sánh hash. Nếu xác thực đúng, repository cập nhật thời gian đăng nhập từ máy chủ. Dịch vụ trả User với Salt và PasswordHash đã xóa khỏi đối tượng truyền vào MainForm. Nếu UPDATE thời gian đăng nhập thất bại, toàn bộ lần đăng nhập được trả về thất bại dù mật khẩu đúng.')
p('Tài khoản PENDING hoặc REJECTED vẫn được đăng nhập để xem hồ sơ; LoginAsync không kiểm tra trạng thái phê duyệt. Ứng dụng hiện không hiển thị dữ liệu bệnh nhân và không có luồng CSI để cấp quyền. Đây là điểm phải hiểu khi thuyết trình: đăng nhập vào hồ sơ và được phê duyệt vai trò là hai bước khác nhau.')
h('2 5  Duyệt tài khoản',2)
p('Admin đầu tiên được bật từ Ubuntu bằng promote-admin.sh. Sau khi đăng nhập lại, MainForm thấy IsAdmin=true và hiển thị nút Quản trị yêu cầu. AdminForm tải những tài khoản PENDING và IsAdmin=false. Khi duyệt, vai trò chọn phải đúng vai trò đề nghị. Repository cập nhật Users và thêm ApprovalAudit trong cùng giao dịch; nếu không cập nhật đúng một hàng thì rollback, nếu cả hai lệnh thành công mới commit.')
p('Điều kiện PENDING trong UPDATE giúp hai admin không cùng xử lý thành công một yêu cầu. Sau quyết định, hàng đó biến mất khỏi danh sách chờ. REJECTED chưa có luồng gửi lại yêu cầu trong giao diện. promote-admin.sh chỉ đặt IsAdmin=1, không đổi ApprovalStatus, không đặt ApprovedRole và không ghi ApprovalAudit; MainForm ưu tiên hiển thị Quản trị viên khi IsAdmin=true.')
doc.add_page_break()
h('3  Giải thích từng đoạn mã C#')
p('Các đoạn sau bao phủ toàn bộ dòng của 13 tệp .cs trong thư mục HospitalUsers, không bao gồm tệp tự sinh trong bin hoặc obj. Nhóm using và namespace được giải thích cùng phần khai báo; các dòng đóng ngoặc nằm trong đoạn tương ứng. Việc chia đoạn chỉ để đọc, không thay đổi mã nguồn.')
h('3 0  Cú pháp dùng nhiều trong dự án',2)
table(['Cú pháp','Ý nghĩa trong dự án'],[
('record và with','Record chứa dữ liệu; with tạo bản sao với vài thuộc tính được đổi'),
('string? và DateTime?','Giá trị có thể null; phải xử lý trước khi đọc'),
('?? và ?.','Giá trị dự phòng khi null và truy cập có kiểm tra null'),
('async và await','Chờ I/O mà không chặn luồng giao diện'),
('using và await using','Giải phóng đối tượng hoặc kết nối khi ra khỏi phạm vi'),
('Func<string>','Hàm lấy chuỗi kết nối khi cần, thay vì giữ một chuỗi cố định'),
('=> và lambda','Hàm ngắn hoặc hàm xử lý sự kiện'),
('Task và Task<T>','Thao tác bất đồng bộ không có hoặc có giá trị trả về'),
('DBNull.Value','Giá trị NULL của ADO.NET truyền xuống cơ sở dữ liệu'),
('Parameters','Gửi dữ liệu tách riêng với câu SQL, giảm rủi ro SQL injection')],[4.6,12.4])

source_file('3 1','HospitalUsers/Program.cs','Điểm vào ứng dụng và nơi tạo repository, dịch vụ xác thực cùng form đăng nhập.',[
(1,'Khai báo lớp khởi chạy',['using đưa các namespace Data, Forms và Services vào phạm vi. namespace HospitalUsers gom mã của ứng dụng. internal giới hạn Program trong assembly; static cho biết không cần tạo đối tượng Program.']),
(9,'Khởi tạo Windows Forms và chế độ kiểm thử',['STAThread đặt mô hình luồng giao diện phù hợp với các tính năng Windows như clipboard và COM. ApplicationConfiguration.Initialize áp dụng cấu hình mặc định của WinForms. ThreadException hiển thị lỗi chung cho ngoại lệ trên luồng giao diện; đây không phải hệ thống log hay bộ bắt toàn bộ ngoại lệ của tiến trình.','Nếu nhận đúng hai tham số và tham số đầu là --self-test, Main chạy SelfTest rồi return, do đó không mở LoginForm bình thường.']),
(19,'Lắp ghép kho dữ liệu và dịch vụ',['Lambda đọc HOSPITAL_DB_CONNECTION khi repository cần chuỗi kết nối; nếu biến không tồn tại thì trả chuỗi rỗng. AuthService được cấp UserRepository qua constructor. Application.Run mở LoginForm và duy trì vòng lặp sự kiện cho tới khi form chính của vòng lặp đóng.'])])

source_file('3 2','HospitalUsers/Models/User.cs','Ba record mô tả dữ liệu giữa giao diện, dịch vụ và repository.',[
(1,'Dữ liệu tài khoản',['User chứa định danh, hồ sơ, mốc thời gian và dữ liệu mật khẩu. UserId là khóa DB, StaffId là mã nhân viên. Dấu ? cho phép một số trường chưa có dữ liệu. Các tham số cuối có giá trị mặc định: không là admin, trạng thái PENDING, chưa có vai trò được duyệt. sealed ngăn kế thừa record này.']),
(8,'Dữ liệu đăng ký',['Registration chứa dữ liệu người dùng nhập, bao gồm Password và Confirmation chưa băm. Đối tượng chỉ dùng khi kiểm tra và đăng ký; Confirmation không được INSERT vào bảng. Department và RequestedRole có thể null trong đối tượng trước khi validation kiểm tra.']),
(12,'Kết quả thao tác',['OperationResult gồm Success, thông báo, lỗi theo từng trường và User khi đăng nhập thành công. Errors là dictionary để form gắn lỗi vào ô tương ứng. Các giá trị tùy chọn mặc định null giúp cả đăng ký và đăng nhập dùng cùng kiểu kết quả.'])])

source_file('3 3','HospitalUsers/Services/Validation.cs','Kiểm tra đầu vào trước khi truy cập cơ sở dữ liệu; không gọi SQL và không cấp quyền.',[
(1,'Danh mục và hàm kiểm tra cơ bản',['System.Globalization phục vụ phân loại ký tự Unicode; System.Text dùng chuẩn hóa chuỗi; Regex kiểm tra mẫu. Roles chỉ có Doctor, Nurse và Edge_Engineer. Departments là danh sách minh họa dùng đồng thời bởi validation và ComboBox. EmailDomain khai báo tên miền nhưng regex hiện viết trực tiếp hospitalX.vn.','IsStaffId dùng \\A và \\z để khớp toàn bộ chuỗi: BV- rồi 4 đến 7 ký tự A–Z hoặc chữ số. BV-T000 hợp lệ. IsEmail giới hạn 100 ký tự, local-part theo mẫu và tên miền đúng hospitalX.vn; IgnoreCase cho phép chữ hoa ở email. Mẫu này không phải bộ phân tích email tổng quát và không kiểm chứng hộp thư tồn tại. NormalizeName bỏ khoảng trắng đầu/cuối, chuẩn hóa Unicode và gộp các khoảng trắng thành một dấu cách.']),
(18,'Kiểm tra thông tin hồ sơ',['Register tạo dictionary lỗi rồi kiểm tra tất cả trường để người dùng sửa nhiều lỗi cùng lúc. StaffId được Trim trước khi kiểm tra. Họ tên phải dài 2–50 ký tự và chỉ chứa chữ Unicode, dấu kết hợp và khoảng trắng giữa các nhóm chữ. Email phải thuộc miền nội bộ. Khoa có thể null nhưng nếu có phải thuộc danh sách; vai trò bắt buộc nằm trong Roles. Số điện thoại phải có 10 chữ số, bắt đầu 03, 05, 07, 08 hoặc 09.','Các khóa StaffId, FullName, Email, Department, Role và Phone phải trùng khóa mà RegisterForm dùng trong dictionaries fields và errors. Nếu đổi khóa một phía mà không đổi phía kia, việc gắn lỗi theo trường sẽ sai.']),
(29,'Kiểm tra mật khẩu và cam kết',['Mật khẩu đăng ký dài 12–64 ký tự, có chữ hoa, chữ thường, chữ số và ký tự đặc biệt không phải chữ/số/khoảng trắng. Đây là điều kiện tối thiểu; đoạn mã không đánh giá mật khẩu bị lộ, không giới hạn số lần thử và không tự cấm mọi khoảng trắng ở vị trí khác.','Nếu đạt điều kiện cơ bản, Fold chuẩn hóa mật khẩu và các thành phần tên để so sánh không phân biệt dấu và hoa thường. Không cho mật khẩu chứa local-part của email hoặc thành phần họ tên dài ít nhất hai ký tự. Confirmation phải bằng Password theo so sánh chính xác. Consent phải true. Hàm trả toàn bộ lỗi, không ném ngoại lệ với dữ liệu sai bình thường.']),
(46,'Kiểm tra đăng nhập',['Login chấp nhận định danh đúng mẫu staff ID hoặc email. Mật khẩu chỉ kiểm tra độ dài 8–64, không yêu cầu lại chính sách tạo mật khẩu. Độ dài tối thiểu này khác mức 12 của đăng ký; đây là hành vi hiện tại để không ép các tài khoản cũ theo chính sách tạo mới. Hàm không quyết định tài khoản có tồn tại hay không.']),
(55,'Bỏ dấu để so sánh nội dung',['FormD tách chữ và dấu; Where bỏ NonSpacingMark; ToArray và new string ghép lại. Sau đó đ/Đ được thay bằng d/D và ToLowerInvariant chuẩn hóa hoa thường. Hàm này phục vụ phát hiện tên trong mật khẩu, không sửa mật khẩu gốc trước khi băm. Vì vậy mật khẩu đúng khi đăng nhập vẫn phải khớp nguyên văn.'])])

source_file('3 4','HospitalUsers/Security/PasswordHasher.cs','Tạo hash PBKDF2 và xác minh mật khẩu. Hash là giá trị một chiều, không phải bản mã có thể giải mã.',[
(1,'Tham số băm',['System.Security.Cryptography chứa bộ sinh số ngẫu nhiên và PBKDF2. Iterations=600_000 cố định số vòng lặp; tăng chi phí tính cho mỗi lần thử mật khẩu. Tham số này cần được giữ nhất quán khi xác minh các bản ghi đã tạo. Schema chưa lưu số vòng hay phiên bản thuật toán theo từng tài khoản, nên đổi hằng số ngay sẽ làm hash cũ không xác minh được.']),
(8,'Tạo salt và hash',['RandomNumberGenerator.GetBytes(16) tạo salt ngẫu nhiên 16 byte. Pbkdf2 dùng mật khẩu, salt, 600.000 vòng và HMAC-SHA256 để sinh 32 byte hash. Salt và hash được chuyển Base64 để lưu vào cột text. Salt 16 byte có chuỗi Base64 24 ký tự; hash 32 byte có 44 ký tự, phù hợp độ dài cột 32 và 64. Salt không cần giữ bí mật nhưng phải khác giữa tài khoản. Hai người dùng cùng mật khẩu vẫn thường có hash khác nhau.']),
(15,'Xác minh hash',['Verify giải mã Base64, kiểm tra độ dài salt và hash, tính lại PBKDF2 với mật khẩu nhập rồi FixedTimeEquals so sánh byte. So sánh thời gian cố định giúp hạn chế thông tin rò từ thời gian so sánh. Base64 hỏng gây FormatException và được trả false thay vì làm ứng dụng crash. Hàm không nhận null theo chữ ký; dữ liệu null trái schema vẫn có thể gây ngoại lệ khác, không được catch ở đây.'])])

source_file('3 5','HospitalUsers/Services/AuthService.cs','Lớp nghiệp vụ đăng ký và đăng nhập, độc lập với SQL cụ thể nhờ IUserRepository.',[
(1,'Thông báo chung và hash giả',['Constructor chính nhận IUserRepository. InvalidCredentials dùng chung cho sai mật khẩu và tài khoản không tồn tại để tránh tiết lộ người dùng đã đăng ký. ConnectionError dùng cho các sự cố SQL hoặc I/O. DummySalt và DummyHash có Base64 đúng kích thước để vẫn chạy PBKDF2 khi không tìm thấy tài khoản; việc này giảm chênh lệch thời gian ở bước băm, không bảo đảm mọi lần đăng nhập có thời gian bằng nhau.']),
(17,'Luồng đăng ký',['Validation.Register chạy trước mọi truy vấn. Khi hợp lệ, with tạo Registration mới có StaffId.Trim, tên đã chuẩn hóa, email Trim và chữ thường, phone Trim. ExistsAsync kiểm tra trùng trước để trả lỗi dễ hiểu. Task.Run đưa phép băm PBKDF2 nặng sang thread pool, tránh chặn giao diện. AddAsync nhận salt và hash đã băm; mật khẩu gốc trong Registration không được câu INSERT sử dụng.','Kiểm tra trùng trước chưa đủ chống hai đăng ký đồng thời. DuplicateUserException từ repository vẫn được bắt, để lỗi UNIQUE do cuộc đua giữa hai lần INSERT được chuyển thành thông báo trùng tài khoản. Các ngoại lệ khác đi qua Failure.']),
(34,'Luồng đăng nhập',['Validation.Login kiểm tra định dạng. FindAsync tìm bản ghi theo định danh đã Trim. Khi user null, toán tử ?. và ?? chọn salt/hash giả, sau đó Task.Run chạy Verify. Chỉ khi có User và mật khẩu đúng mới cập nhật LanDangNhapCuoi. Kết quả trả bản sao User có LastLogin mới và hai chuỗi Salt, PasswordHash rỗng.','Dịch vụ không kiểm tra ApprovalStatus tại LoginAsync. Vì vậy các tài khoản chưa được duyệt vẫn xem được hồ sơ. Hệ thống hiện không có token, cookie phiên hay xác thực server riêng; đối tượng User được giữ trong form của tiến trình.']),
(50,'Ánh xạ ngoại lệ thành lỗi giao diện',['ConfigurationException báo thiếu biến môi trường và hướng dẫn mở bằng Start-App.ps1. SqlException 207 hoặc 208 báo thiếu cột hoặc đối tượng do schema chưa cập nhật. Những lỗi SQL khác, timeout và IOException dùng thông báo kết nối chung. Các lỗi chưa phân loại có thông báo tổng quát. Do mọi SqlException còn lại bị gộp vào ConnectionError, lỗi quyền SQL hoặc CHECK cũng có thể bị trình bày như lỗi kết nối; cần xem log kỹ thuật hoặc tái hiện bằng SQL để chẩn đoán.'])])

source_file('3 6','HospitalUsers/Services/AdminService.cs','Kiểm tra quyền ở tầng nghiệp vụ trước khi tải danh sách chờ hoặc quyết định phê duyệt.',[
(1,'Phụ thuộc và phạm vi lớp',['Lớp nhận IUserRepository qua constructor. User là hồ sơ admin được truyền từ MainForm; service không tự đăng nhập lại tài khoản SQL hay cấp quyền hệ điều hành. Microsoft.Data.SqlClient chỉ dùng để phân loại ngoại lệ của provider hiện tại.']),
(9,'Tải danh sách chờ',['LoadPendingAsync trả lỗi ngay khi IsAdmin=false. Nếu có quyền, service gọi GetPendingUsersAsync và trả tuple gồm Users hoặc Error. Ngoại lệ được đổi thành thông báo qua SafeError. Việc kiểm tra cờ trong đối tượng không thay thế kiểm tra danh tính admin trên một server tin cậy.']),
(16,'Kiểm tra quyết định',['DecideAsync chỉ chấp nhận APPROVED hoặc REJECTED. APPROVED cần vai trò thuộc Validation.Roles; REJECTED đặt approvedRole=null. Repository kiểm tra thêm vai trò đề nghị và trạng thái PENDING, sau đó trả bool báo có cập nhật đúng một hàng hay không. Khi false, service báo yêu cầu không còn chờ hoặc admin chưa bật.','Các quy tắc không cho chọn Admin trong danh sách vai trò. Điều kiện đúng vai trò đề nghị được kiểm tra ở AdminForm và câu SQL, không được so sánh với dữ liệu hiện tại ngay trong AdminService; repository quyết định kết quả cuối cùng.']),
(34,'Thông báo lỗi quản trị',['Lỗi SQL 207 và 208 được hiểu là schema chưa cập nhật; các SqlException khác lại được gộp vào thông báo kết nối của AuthService. Chuyển sang Npgsql cần thay nhánh ngoại lệ này, nếu không lỗi PostgreSQL sẽ chỉ rơi vào thông báo tổng quát.'])])

source_file('3 7','HospitalUsers/Data/UserRepository.cs','Lớp chứa toàn bộ SQL đang chạy trên SQL Server, dùng tham số và kết nối bất đồng bộ.',[
(1,'Hợp đồng truy cập dữ liệu',['IUserRepository quy định sáu thao tác: kiểm tra tồn tại, thêm người dùng, tìm tài khoản, cập nhật đăng nhập cuối, tải hàng chờ và quyết định. Interface chỉ mô tả cách gọi, không viết SQL. Task<bool>, Task<User?> và IReadOnlyList làm rõ kết quả; phiên bản memory trong SelfTest và repository thực đều thực hiện hợp đồng này.']),
(17,'Ngoại lệ và chuỗi kết nối',['Hai lớp ngoại lệ tùy chỉnh không có thành viên riêng, chỉ giúp AuthService phân biệt lỗi trùng và lỗi cấu hình. Constructor chính của UserRepository giữ Func<string>, một hàm lấy chuỗi kết nối. Khi chuyển provider có thể tái sử dụng hai kiểu ngoại lệ, nhưng cần bỏ các kiểu SqlConnection và SqlCommand.']),
(22,'Tạo kết nối và câu lệnh',['Connection gọi hàm cung cấp chuỗi kết nối, từ chối chuỗi rỗng rồi tạo SqlConnection; chưa mở kết nối ở bước này. Command tạo SqlCommand với timeout 10 giây. Connect Timeout trong chuỗi kết nối khác CommandTimeout: một giá trị giới hạn lúc mở kết nối, giá trị kia giới hạn thực thi câu lệnh. using/await using ở các hàm sau giải phóng tài nguyên khi hoàn tất hoặc có lỗi.']),
(32,'Kiểm tra tài khoản trùng',['Câu SELECT COUNT(*) tìm hàng có TenDangNhap hoặc Email trùng. @staff và @email là tham số, có kiểu và độ dài cụ thể. OpenAsync mở kết nối; ExecuteScalarAsync trả ô đầu tiên; Convert.ToInt32 chuyển số lượng rồi so sánh >0. Phép so sánh email trong SQL Server phụ thuộc collation của cột hoặc DB; không thể khẳng định luôn bỏ qua hoa thường chỉ từ câu SQL này.']),
(42,'Thêm người dùng',['INSERT chỉ ghi trường định danh, hash, salt, hồ sơ và consent. Nó không ghi IsAdmin hoặc trạng thái phê duyệt, nên các default của DB áp dụng. Cột Vietnamese dùng NVarChar; phone/role dùng VarChar; consent dùng Bit. Với khoa hoặc vai trò null, (object?)... ?? DBNull.Value truyền SQL NULL.','ExecuteNonQueryAsync thực hiện INSERT không cần tập kết quả. Mã lỗi 2601 hoặc 2627 được đổi thành DuplicateUserException. Đây là lớp bảo vệ trước cuộc đua đăng ký đồng thời; các trường hợp lỗi khác được để dịch vụ phân loại.']),
(64,'Tìm người dùng và ánh xạ cột',['SELECT kê rõ 15 cột và tìm theo TenDangNhap hoặc Email. Nếu reader không đọc được hàng đầu, hàm trả null. Các số 0 đến 14 trong GetInt32, GetString, GetBoolean và GetDateTime là vị trí cột trong SELECT; thứ tự phải giữ đồng bộ với constructor User.','IsDBNull tránh gọi GetString hoặc GetDateTime trên SQL NULL. Email null được chuyển thành chuỗi rỗng; khoa, vai trò, điện thoại và LastLogin giữ null. Salt và hash phải có giá trị theo schema. Reader và connection được dispose bất đồng bộ. Khi đổi danh sách SELECT, phải cập nhật các ordinal, nếu không có thể đọc sai trường hoặc sai kiểu.']),
(85,'Ghi thời gian đăng nhập từ server',['UPDATE đặt LanDangNhapCuoi bằng SYSDATETIME trên SQL Server; OUTPUT inserted.LanDangNhapCuoi trả ngay giá trị vừa ghi. WHERE UserId=@id giới hạn một tài khoản. Nếu không có giá trị trả về, hàm ném InvalidOperationException. SQL Server DATETIME2 không mang múi giờ; thời gian hiển thị hiện phản ánh đồng hồ server theo schema đang dùng. PostgreSQL dùng RETURNING thay OUTPUT.']),
(97,'Tải các tài khoản chờ',['WHERE ApprovalStatus=PENDING AND IsAdmin=0 loại tài khoản đã xử lý và admin. ORDER BY NgayTao, UserId sắp theo thời điểm đăng ký rồi khóa ID. While ReadAsync chuyển mỗi hàng thành User. Salt và MatKhauBam có trong SELECT nhưng được thay bằng chuỗi rỗng trong đối tượng trả về; chúng vẫn đã được lấy qua kết nối. Khi tối ưu hoặc đưa lên API, nên bỏ hai cột này khỏi truy vấn hàng chờ và điều chỉnh ordinal.']),
(119,'Duyệt và ghi audit trong một giao dịch',['BeginTransactionAsync tạo transaction; cả update và audit được gắn với cùng connection và transaction. UPDATE chỉ tác động tới tài khoản target đang PENDING và không là admin. Với APPROVED, role phải bằng VaiTroDeNghi; với REJECTED, ApprovedRole thành NULL. EXISTS kiểm tra hàng có UserId=@admin và IsAdmin=1 trong DB. @admin là giá trị do client truyền, không phải danh tính ràng buộc với tài khoản DB.','Nếu số hàng thay đổi khác 1, rollback và trả false. Nếu thay đổi đúng một hàng, INSERT ApprovalAudit ghi người xử lý, nhân viên, quyết định, vai trò và giờ server. CommitAsync chỉ xảy ra sau khi INSERT thành công. Nếu có ngoại lệ trước commit, transaction được dispose và phần thay đổi chưa commit không được hoàn tất.','Vì ứng dụng trực tiếp sử dụng chung login SQL hospital_app, một client có quyền SQL có thể tự tạo lệnh với ID admin khác. EXISTS có ích cho quy trình nhưng không phải ranh giới xác thực an toàn cho bệnh viện thật. Kiểm tra actor và quyền phải được đặt trong API/server trước khi dùng dữ liệu nhạy cảm.'])])

source_file('3 8','HospitalUsers/Forms/AppForm.cs','Lớp form nền và các hàm dựng điều khiển dùng chung.',[
(1,'Màu sắc và vùng nội dung',['Navy, Blue, Muted và Red là các màu dùng cho nội dung, thao tác chính, lời hướng dẫn và lỗi. static readonly chia sẻ giá trị không gán lại sau khởi tạo. protected cho phép form con sử dụng. Content là panel chính chứa điều khiển của từng màn hình.']),
(11,'Cấu hình cửa sổ',['Text đặt tiêu đề cửa sổ; Name lấy tên kiểu form thực tế. Font, ForeColor và BackColor quy định giao diện chung. ClientSize=1060×690 là vùng bên trong cửa sổ. FixedSingle và MaximizeBox=false ngăn thay đổi kích thước thông thường. CenterScreen đặt vị trí mở. AutoScaleMode.Dpi hỗ trợ scale theo DPI nhưng các tọa độ cố định vẫn cần kiểm tra ở mức phóng đại cao.']),
(23,'Thanh bên và panel chính',['Sidebar dock bên trái rộng 245 pixel, thêm các nhãn giới thiệu. Nội dung các nhãn chỉ là giao diện, không thực thi phân quyền. Content dock Fill vào vùng còn lại, có AutoScroll để cuộn khi cần. Controls.Add lần lượt thêm Content và sidebar; cách dock tạo bố cục hai vùng thống nhất.']),
(37,'Tạo nhãn văn bản',['TextLabel trả Label mới với vị trí, kích thước, cỡ chữ, màu và tùy chọn bold. AutoSize=false giúp giữ vùng nhãn theo bố cục. color ?? Navy chọn Navy khi không truyền màu. Hàm expression-bodied dùng => thay một khối return ngắn.']),
(41,'Tạo nút thao tác',['ActionButton tạo nút cao 40 pixel, FlatStyle.Flat và con trỏ Hand. primary=true dùng nền xanh chữ trắng; false dùng nền trắng chữ xanh. UseVisualStyleBackColor=false cho phép màu tùy chỉnh được áp dụng. Name là định danh điều khiển, khác Text người dùng nhìn thấy.']),
(46,'Tạo nhãn lỗi',['ErrorLabel gọi TextLabel với chuỗi ban đầu rỗng, cỡ 9 và màu đỏ. Chiều cao mặc định dành chỗ để lỗi dài có thể xuống dòng mà không chồng lên ô tiếp theo.']),
(49,'Tạo ô nhập',['Input đặt Name, tọa độ, chiều rộng, MaxLength, viền và font. UseSystemPasswordChar=password che mật khẩu trên màn hình nhưng không mã hóa nội dung Text trong bộ nhớ. MaxLength là giới hạn giao diện, còn Validation vẫn cần kiểm tra để bảo vệ khi nhận dữ liệu từ nơi khác.'])])

source_file('3 9','HospitalUsers/Forms/LoginForm.cs','Màn hình đăng nhập, mở đăng ký và chuyển sang hồ sơ khi xác thực thành công.',[
(1,'Thành viên của form',['Form kế thừa AppForm và giữ AuthService. Các TextBox, Label, Button, CheckBox là điều khiển mà các hàm sau cần truy cập. busy ghi trạng thái đang chờ thao tác, giúp chặn việc gửi lặp và đóng form giữa chừng.']),
(19,'Dựng ô đăng nhập',['Constructor lưu dịch vụ và tạo nhãn cùng ô định danh. PlaceholderText chỉ gợi ý định dạng, không là dữ liệu mặc định. Ô mật khẩu dùng Input với password=true. Các ErrorLabel riêng cho từng ô giúp lỗi định dạng không bị trộn với lỗi SQL chung.']),
(31,'Các nút và lựa chọn hiện mật khẩu',['CheckedChanged đảo UseSystemPasswordChar khi tích chọn Hiện mật khẩu. Ba nút đăng nhập, đăng ký và thoát có chức năng riêng. AddRange thêm các điều khiển vào Content. order xác định trình tự khi bấm Tab, tránh phụ thuộc thứ tự tạo nhãn.']),
(42,'Liên kết phím và sự kiện',['AcceptButton dùng Enter để đăng nhập; CancelButton dùng Escape để thoát. Click đăng nhập gọi SubmitAsync bằng async event handler. Đăng ký gọi OpenRegistration; Thoát gọi Close. FormClosing hủy đóng nếu busy=true để thao tác đang chờ không bị kết thúc tùy tiện.']),
(49,'Gửi yêu cầu đăng nhập',['Nếu đã busy thì return. Hàm xóa lỗi cũ, gọi SetBusy(true), await service.LoginAsync rồi bật lại điều khiển. Khi thất bại, thông báo chung hiện ở lblThongBao; lỗi Identifier/Password được gắn vào nhãn riêng. Ô mật khẩu bị xóa; focus trở lại ô cần sửa.','Khi thành công, mật khẩu và trạng thái Hiện mật khẩu được xóa. LoginForm ẩn, MainForm chạy bằng ShowDialog; using giải phóng MainForm khi đóng. Khi người dùng đăng xuất, ShowDialog kết thúc và LoginForm hiện lại. Dấu ! ở result.User! bỏ cảnh báo nullable theo giả định dịch vụ trả User khi Success=true; nó không kiểm tra null ở runtime.']),
(76,'Mở màn hình đăng ký',['Mật khẩu cũ được xóa và form đăng nhập ẩn. RegisterForm dùng cùng AuthService. Sau khi form đăng ký đóng, LoginForm hiện lại. Nếu RegisteredStaffId có giá trị, ô định danh được điền sẵn và thông báo thành công hiện màu xanh. Cách chuyển form này không lưu phiên đăng nhập.']),
(92,'Trạng thái đang xử lý',['SetBusy cập nhật busy, khóa ô nhập cùng tất cả nút, đổi nhãn Đang xử lý và UseWaitCursor. Hàm đặt màu thông báo về Red cho yêu cầu đăng nhập mới. Khi false, các điều khiển được bật lại. Đây là quản lý tương tác UI, không phải khóa tài khoản trong DB.']),
(101,'Các điểm vào dành cho kiểm thử',['TestSubmitAsync nạp dữ liệu trực tiếp rồi chạy cùng SubmitAsync để kiểm tra handler thật. ReadyAfterFailure xác nhận nút đã bật và mật khẩu được xóa. StatusText cho SelfTest đọc thông báo. internal khiến các thành viên dùng được trong cùng assembly, không phải nút chức năng cho người dùng.'])])

source_file('3 10','HospitalUsers/Forms/RegisterForm.cs','Màn hình đăng ký hai cột, validation theo trường và gửi dữ liệu tới AuthService.',[
(1,'Kho điều khiển và trạng thái',['fields ánh xạ khóa nghiệp vụ tới Control; errors ánh xạ khóa đó tới Label. Điều này tránh viết riêng nhiều biến cho mỗi ô. status là lỗi chung; strength là chỉ báo điều kiện mật khẩu. RegisteredStaffId chỉ được form tự gán và được LoginForm đọc sau khi đăng ký thành công.']),
(18,'Dựng các trường đăng ký',['AddText tạo họ tên, staff ID, email, phone và hai ô mật khẩu với độ dài tối đa. AddCombo tạo khoa và vai trò; phần tử đầu là lựa chọn chưa có giá trị. Các tên Việt của vai trò chỉ là nhãn UI, không phải giá trị lưu DB. CheckBox cam kết được thêm vào fields; errors có nhãn cho Consent. Các nút submit/cancel và status được đặt ở cuối form.']),
(42,'Thứ tự Tab và sự kiện kiểm tra',['order xác định Tab từ họ tên đến cam kết. Enter kích hoạt đăng ký, Escape hủy. Khi điều khiển mất focus, ValidateField kiểm tra toàn bộ Registration nhưng chỉ hiển thị lỗi của trường đó.','TextChanged ở mật khẩu tính điểm 0–5 dựa trên độ dài tối thiểu và bốn nhóm ký tự. Điểm 5/5 chưa bảo đảm hợp lệ vì còn giới hạn tối đa, tên trong mật khẩu và xác nhận. Nếu đã nhập ô Confirmation thì mật khẩu thay đổi sẽ kiểm tra lại Confirmation. FormClosing ngăn đóng khi busy.']),
(64,'Hàm tạo ô văn bản',['AddText thêm nhãn, TextBox và nhãn lỗi vào Content, lưu ô và lỗi trong hai dictionaries dưới cùng key. Đối số x, y quy định vị trí; max giới hạn độ dài; password=true che ô mật khẩu.']),
(72,'Hàm tạo danh sách chọn',['AddCombo dùng DropDownList nên người dùng chỉ chọn mục có sẵn. Items.AddRange nạp danh sách, SelectedIndex=0 chọn mục gợi ý mặc định. Hàm lưu ComboBox và nhãn lỗi theo key, tương tự AddText.']),
(82,'Đọc dữ liệu thành đối tượng',['Value trả Text của điều khiển. Read dùng SelectedIndex của khoa và role để ánh xạ về Validation.Departments và Validation.Roles, trừ 1 vì danh sách UI có mục gợi ý ở đầu. Không chọn khoa hoặc vai trò thì gửi null. CheckBox.Checked trở thành Consent. ValidateField gọi Validation.Register(Read()) và lấy lỗi theo key, hoặc chuỗi rỗng khi trường đó đúng.']),
(92,'Gửi yêu cầu và phục hồi giao diện',['SubmitAsync chặn gửi lặp, xóa các nhãn lỗi và đọc dữ liệu. Sau đó khóa mọi trường và nút, đặt trạng thái chờ, rồi gọi RegisterAsync. Dịch vụ trả kết quả thì form bật lại điều khiển và con trỏ.','Khi thành công, RegisteredStaffId được gán để LoginForm biết mã vừa tạo; hai ô mật khẩu được xóa và form đóng. Khi thất bại, status hiện thông báo, lỗi theo trường được gắn vào labels, focus chuyển đến trường lỗi đầu theo thứ tự dictionary. Mật khẩu trong form đăng ký không tự xóa ở mọi nhánh thất bại như LoginForm.']),
(125,'Hiển thị lỗi cho ảnh kiểm thử',['ShowValidationForTest đọc form trống và đưa các lỗi vào nhãn để SelfTest chụp ảnh trạng thái lỗi. Hàm không đăng ký tài khoản và không gọi DB.'])])

source_file('3 11','HospitalUsers/Forms/MainForm.cs','Hiển thị hồ sơ của User được trả về sau đăng nhập và mở màn hình admin.',[
(1,'Các lớp được sử dụng',['Models cung cấp User. Data và Services được dùng để tạo repository và AdminService khi mở quản trị. MainForm chỉ nhận User trong constructor; form không tự tải lại dữ liệu tài khoản khi trạng thái thay đổi.']),
(9,'Dữ liệu hiển thị trong hồ sơ',['Switch đổi RequestedRole thành tên Việt. Mảng tuple rows ghép nhãn và giá trị hồ sơ. Các giá trị null dùng ?? hoặc ?. với định dạng thời gian. Nếu IsAdmin=true, trạng thái hiển thị Quản trị viên; nếu không, form đọc ApprovalStatus để hiện đã duyệt, từ chối hoặc chờ. Việc ưu tiên cờ admin không tự sửa trạng thái PENDING trong DB.']),
(22,'Đưa các trường lên giao diện',['Vòng foreach đặt nhãn bên trái và giá trị bên phải, tăng y sau mỗi hàng. Đoạn hướng dẫn bên dưới phụ thuộc admin hoặc trạng thái phê duyệt. Nội dung nói rõ ứng dụng bài tập chưa kết nối dữ liệu bệnh nhân hoặc CSI. Trạng thái trong form là ảnh chụp lúc đăng nhập, nên tài khoản vừa được admin duyệt cần đăng xuất và đăng nhập lại để thấy dữ liệu mới.']),
(35,'Đăng xuất và mở quản trị',['Nút Đăng xuất gọi Close; vì MainForm được LoginForm mở bằng ShowDialog nên sau đó quay lại màn hình đăng nhập. Với IsAdmin=true, form thêm nút Quản trị yêu cầu. Handler tạo AdminForm, AdminService và UserRepository mới, đọc lại biến HOSPITAL_DB_CONNECTION và chạy dialog. Muốn chuyển provider hoặc test toàn bộ giao diện, nên truyền AdminService từ điểm khởi tạo thay vì tạo SqlClient repository tại đây.'])])

source_file('3 12','HospitalUsers/Forms/AdminForm.cs','Màn hình danh sách đăng ký đang chờ và thao tác duyệt hoặc từ chối.',[
(1,'Điều khiển quản trị',['Form giữ User admin, AdminService, bảng grid, ComboBox cấp vai trò và ba nút. grid là DataGridView để chọn nhân viên; status dùng ErrorLabel nhưng màu có thể đổi xanh khi thành công. Các trường readonly giữ tham chiếu không gán lại sau constructor.']),
(17,'Dựng bảng danh sách',['Constructor nhận admin và service từ MainForm. Grid chỉ đọc, không cho thêm/xóa hàng thủ công, chọn cả hàng và chỉ chọn một hàng. AutoSizeColumnsMode.Fill chia chiều rộng theo cột; UserId được ẩn để UI dùng khóa chính mà không làm rối người dùng. Các cột còn lại hiển thị mã, tên, email, khoa, vai trò đề nghị và ngày tạo.']),
(43,'Chọn vai trò và nút xử lý',['ComboBox chỉ cho chọn Doctor, Nurse hoặc Edge_Engineer, mặc định Doctor. Người dùng phải đổi sang đúng vai trò đã đề nghị trước khi Duyệt nếu hàng đó là Nurse hoặc Edge_Engineer. Tải lại cập nhật danh sách; Duyệt và Từ chối xử lý yêu cầu được chọn.']),
(55,'Sự kiện của form',['Các Click gọi ReloadAsync hoặc DecideAsync với chuỗi quyết định. Shown tải dữ liệu khi form mở. FormClosing chặn đóng khi nhãn nút là Đang xử lý; đây là dấu hiệu UI thay cho cờ busy riêng. AcceptButton và CancelButton đều là Tải lại, nên Escape hiện tải lại thay vì đóng form trong phiên bản này.']),
(64,'Nạp hàng chờ từ dịch vụ',['ReloadAsync bật trạng thái chờ, gọi LoadPendingAsync, xóa rows cũ và thêm từng User trả về. Khoa null có nhãn Không thuộc khoa; vai trò null có nhãn Chưa chọn. status xanh khi tải được, đỏ nếu lỗi. SetBusy(false) bật lại điều khiển. Khi danh sách rỗng, form hiện không có yêu cầu đang chờ; đây không đồng nghĩa DB không có người dùng.']),
(79,'Duyệt hoặc từ chối một hàng',['Nếu chưa chọn hàng thì chỉ báo lỗi. MessageBox yêu cầu xác nhận; chọn No thì return. Hàm đọc UserId từ cột ẩn, chọn role khi APPROVED và null khi REJECTED. Khi duyệt, role phải trùng RequestedRole hiển thị trên hàng, nếu không thao tác dừng trước truy vấn.','Service thực hiện quyết định. Khi thành công, ReloadAsync tải lại và hàng đã xử lý biến mất; thông báo thành công của result được thay bằng thông báo số hàng của lần reload. Điều kiện DB kiểm tra lại PENDING và role đề nghị để bảo vệ trước dữ liệu UI đã cũ.']),
(101,'Khóa thao tác và điểm vào kiểm thử',['SetBusy khóa grid, danh sách vai trò và tất cả nút, đổi nhãn Duyệt thành Đang xử lý và bật con trỏ chờ. TestLoadAsync cho SelfTest gọi cùng service mà không phải bấm giao diện.'])])

source_file('3 13','HospitalUsers/Diagnostics/SelfTest.cs','Bộ tự kiểm tra logic, mô phỏng repository và chụp giao diện; không thay thế kiểm thử tích hợp SQL Server hoặc PostgreSQL.',[
(1,'Các lớp phục vụ kiểm thử',['SelfTest dùng chính Models, Services, PasswordHasher và Forms của ứng dụng. internal static cho phép Program gọi chế độ tự kiểm tra trong cùng assembly.']),
(11,'Vòng lặp giao diện cho kiểm thử',['Run tạo thư mục kết quả và một form host ẩn bằng Opacity=0. Khi host Shown, ExecuteAsync chạy các kiểm tra trong ngữ cảnh WinForms. Ngoại lệ được thêm thành dòng FAIL và đặt ExitCode=1. finally luôn ghi self-test.txt và đóng host để kết thúc Application.Run.']),
(25,'Kiểm tra đăng ký và mật khẩu',['Hàm Check ném ngoại lệ nếu điều kiện sai, nên bộ test dừng ở thất bại đầu tiên. MemoryRepository cung cấp một tài khoản giả. Các ca kiểm tra tên tiếng Việt, phone sai, miền email giả, mật khẩu quá ngắn hoặc chứa tên, xác nhận sai và trường trống. repo.Calls chứng minh các đầu vào không hợp lệ không truy vấn repository.','Các ca tiếp theo kiểm tra đăng ký, hash không là mật khẩu gốc, trùng tài khoản, mô phỏng cuộc đua INSERT, đăng nhập bằng mã hoặc email, cập nhật LastLogin, loại salt/hash khỏi profile, thông báo sai mật khẩu giống tài khoản không tồn tại, salt ngẫu nhiên và xử lý Base64 hỏng. Các kết quả này dùng kho nhớ, không tạo tài khoản thật trên server.']),
(64,'Kiểm tra quyền và quyết định admin',['Test từ chối tải hàng chờ và duyệt khi không là admin. Một User giả được đổi IsAdmin=true và UserId=99 để test dịch vụ. Nó không phải bản ghi admin được đăng ký trong DB. Các kiểm tra không cho cấp role Admin, không cho đổi Nurse thành Doctor, cho duyệt Nurse, tăng ApprovalAudits và loại tài khoản khỏi hàng chờ.','MemoryRepository không xác minh adminUserId bằng bảng người dùng như EXISTS trong SQL thật. Vì vậy bộ test này chứng minh logic service và điều kiện mô phỏng, không chứng minh mọi quyền hoặc khóa ngoại trên SQL Server. Bộ test cũng chưa thực thi ca từ chối thành công riêng, dù mã hỗ trợ REJECTED.']),
(79,'Chụp các trạng thái giao diện',['Các form được tạo và chụp bằng dữ liệu giả. Admin approvals được chụp sau khi tài khoản test đã được duyệt, nên hình có thể hiển thị hàng chờ rỗng. main-admin và main-staff khác nhau theo cờ IsAdmin của User. Đây là ảnh minh họa giao diện, không là bằng chứng đăng ký thành công trên DB thật.']),
(90,'Kết nối SQL thất bại thật',['Repository được trỏ đến 127.0.0.1:1 với timeout ngắn. Test gọi SubmitAsync qua TestSubmitAsync rồi kiểm tra nút đăng nhập bật lại, mật khẩu được xóa và thông báo đúng. Đây là kiểm tra lỗi kết nối SQL thật, không phải thao tác dừng container hospital-sql. Kết quả cuối nhắc rằng migration, đăng ký DB thật và service-stop test vẫn chưa được bộ test này xác minh.']),
(102,'Hàm chụp form',['Capture mở form, Refresh và Application.DoEvents để vẽ, tạo Bitmap rồi DrawToBitmap và Save PNG. Sau đó Hide form. Application.DoEvents chỉ dùng ở công cụ chụp kiểm thử; trong luồng nghiệp vụ chính nên tránh dùng để chờ vì có thể gây xử lý sự kiện lồng nhau.']),
(113,'Kho dữ liệu trong bộ nhớ',['MemoryRepository lưu tối đa một User trong Stored. Calls đếm vài thao tác; ForceInsertRace mô phỏng DuplicateUserException. ExistsAsync và FindAsync tìm theo mã hoặc email, so sánh email bỏ qua hoa thường. AddAsync lưu hash/salt vào User giả với trạng thái PENDING.','UpdateLastLoginAsync dùng DateTime.Now trên máy chạy test, khác SYSDATETIME của server. GetPendingUsersAsync chỉ trả Stored khi PENDING và không là admin. DecideRequestAsync kiểm tra đúng user ID, không phải admin và đúng vai trò khi duyệt, rồi thay trạng thái và tăng số audit. Nó không có DB transaction, constraint hoặc audit row thật; không được dùng thay repository sản phẩm.'])])

doc.add_page_break()
h('4  Giải thích SQL Server và script triển khai')
p('Tệp 002-profile.sql hiện có là migration T-SQL, không phải SQL PostgreSQL và cũng không tạo bảng Users ban đầu. Nó yêu cầu database QuanLyNguoiDung, bảng dbo.Users với các trường gốc và tài khoản DB hospital_app đã tồn tại. Schema gốc tạo Users không nằm trong các tệp SQL của thư mục dự án hiện tại; các cột gốc trong báo cáo được đối chiếu từ UserRepository.')
source_file('4 1','database/002-profile.sql','Migration mở rộng hồ sơ và quyền phê duyệt trên cơ sở dữ liệu SQL Server hiện có.',[
(1,'Thiết lập phiên làm việc',['Các SET bật những lựa chọn cần cho filtered index, riêng NUMERIC_ROUNDABORT tắt. QUOTED_IDENTIFIER quy định cách hiểu dấu nháy kép đối với tên đối tượng và là điều kiện của SQL Server khi tạo hoặc sửa dữ liệu trong bảng có filtered index. SET XACT_ABORT ON làm lỗi runtime phù hợp hủy giao dịch thay vì để một phần thay đổi tiếp tục. Những lệnh này thuộc SQL Server; không mang nguyên sang PostgreSQL.']),
(10,'Chọn database và mở giao dịch',['USE chọn QuanLyNguoiDung; BEGIN TRANSACTION mở giao dịch trước các ALTER TABLE. Cùng một phiên sqlcmd được giữ qua GO, nên GO không commit hoặc tạo kết nối mới.']),
(12,'Thêm các trường hồ sơ',['COL_LENGTH kiểm tra cột đã có chưa; khi trả NULL mới thêm KhoaPhong, VaiTroDeNghi, SoDienThoai hoặc DongYBaoMat. Cách này giúp chạy lại mà không thêm trùng tên cột. NVARCHAR giữ Unicode, VARCHAR dùng cho giá trị ASCII, BIT là boolean của SQL Server. DongYBaoMat NOT NULL có default 0 để các hàng cũ cũng có giá trị. Việc kiểm tra tồn tại chưa phát hiện cột có kiểu hoặc constraint sai.']),
(20,'Thêm trường quản trị',['IsAdmin mặc định 0; ApprovalStatus mặc định PENDING. Các trường ApprovedRole, ApprovedAt và ApprovedBy cho phép NULL khi chưa xử lý. ApprovedAt dùng DATETIME2; ApprovedBy hiện chỉ là INT, chưa gắn khóa ngoại trong migration này.']),
(30,'Chia batch và tạo UNIQUE email',['GO là dấu tách batch của sqlcmd/SSMS, không phải câu SQL mà engine chạy. Batch thứ hai tham chiếu các cột vừa được thêm ở batch trước. UNIQUE INDEX UX_Users_Email áp dụng cho hàng Email IS NOT NULL, gọi là filtered index. Nếu dữ liệu hiện có chứa email trùng theo quy tắc collation thì tạo index thất bại; không nên xóa tùy tiện người dùng để sửa lỗi.']),
(33,'Giới hạn vai trò và trạng thái',['Các CHECK chỉ cho phép ba role và ba trạng thái; role đề nghị và role được duyệt có thể NULL. Kiểm tra sys.check_constraints tránh tạo lại constraint có cùng tên trên Users. Chúng không tự kiểm tra rằng APPROVED phải có role đúng yêu cầu hoặc IsAdmin gắn với tài khoản xác thực; các điều kiện đó hiện nằm trong nghiệp vụ và UPDATE.']),
(42,'Tạo bảng nhật ký phê duyệt',['OBJECT_ID kiểm tra ApprovalAudit chưa tồn tại. AuditId INT IDENTITY(1,1) tăng tự động và làm khóa chính. Hai khóa ngoại trỏ Users(UserId) giúp không ghi audit cho người không tồn tại. Decision chỉ APPROVED/REJECTED, role được duyệt được giới hạn tương tự Users. ActionAt bắt buộc có giá trị, repository cung cấp SYSDATETIME.']),
(53,'Chỉ mục truy vấn hàng chờ',['IX_Users_PendingApproval là chỉ mục thông thường trên ApprovalStatus và NgayTao, kèm các cột INCLUDE phục vụ danh sách. Nó không có WHERE nên khác filtered index UNIQUE email. Chỉ mục có thể giúp truy vấn hàng chờ nhưng hiệu quả thực tế còn tùy số hàng và kế hoạch thực thi; không bảo đảm truy vấn luôn chỉ đọc index.']),
(55,'Hoàn tất và cấp quyền',['COMMIT hoàn tất giao dịch schema. GRANT cấp quyền cập nhật bốn cột phê duyệt của Users và đọc/thêm ApprovalAudit cho hospital_app. Các quyền SELECT, INSERT và cập nhật đăng nhập cuối của phần gốc không được tạo ở đây. SELECT sys.columns in tên cột để kiểm tra migration.','Hai GRANT nằm sau COMMIT, nên lỗi cấp quyền có thể xảy ra sau khi schema đã commit; không nên suy ra mọi lỗi làm schema quay về ban đầu. Cần kiểm tra cả tên cột lẫn quyền tài khoản ứng dụng trước khi chạy lại.'])])
h('4 2  Script cập nhật schema',2)
code((ROOT/'database/apply-profile.sh').read_text(encoding='utf-8-sig'),True)
p('Shebang khai báo Bash; set -Eeuo pipefail yêu cầu dừng khi lỗi thông thường, biến chưa khai báo hoặc pipeline lỗi. EUID phải là 0, vì script cần Docker và backup bằng quyền phù hợp. script_dir tính thư mục chứa script từ dirname của $0; test -f xác nhận 002-profile.sql có mặt. backup-sql.sh được gọi trước SQL, nhưng nội dung backup script không nằm trong source đang phân tích nên báo cáo không suy diễn cách nó xác minh bản sao lưu.')
p('docker exec -i chạy bash trong container hospital-sql và chuyển nội dung SQL qua stdin. SQLCMDPASSWORD lấy MSSQL_SA_PASSWORD bên trong container, không in password. sqlcmd dùng localhost, login sa, -C chấp nhận chứng chỉ máy SQL local, -I bật QUOTED_IDENTIFIER, -b trả mã lỗi khi batch SQL thất bại và -l 15 giới hạn đăng nhập. Dấu < chuyển file SQL vào command; dấu \\ nối dòng lệnh Bash. Chỉ khi lệnh SQL kết thúc thành công, script mới in Profile schema update complete.')
h('4 3  Script bật admin đầu tiên',2)
code((ROOT/'database/promote-admin.sh').read_text(encoding='utf-8-sig'),True)
p('Script yêu cầu sudo tương tự migration, nhận staff_id từ tham số thứ nhất và kiểm tra mẫu BV- với 4–7 ký tự in hoa/số. Regex này cũng làm chuỗi nhúng vào SQL bị giới hạn ký tự, không thể chứa nháy hoặc dấu chấm phẩy để chèn câu lệnh. Nếu không đúng, script dừng trước khi truy cập DB.')
p('Heredoc <<SQL gửi một batch T-SQL. IF NOT EXISTS báo không tìm thấy tài khoản; UPDATE chỉ đặt IsAdmin=1 cho TenDangNhap trùng exact staff ID theo collation DB. Tài khoản cần được đăng ký thành công trước. PRINT báo đã bật quyền. Script không tạo mới tài khoản, không đổi password hoặc RequestedRole và không tự duyệt các hồ sơ khác.')
p('Lỗi UPDATE failed ... QUOTED_IDENTIFIER xảy ra khi phiên sqlcmd của promote-admin.sh có setting OFF dù migration đã dùng ON. SET là cấu hình phiên, không tự truyền sang phiên mới. Vì bảng Users có filtered index, thao tác UPDATE cũng cần lựa chọn phù hợp. Cả apply-profile.sh và promote-admin.sh hiện đều có -I trong bản source. Sửa file ở Windows không tự đồng bộ bản ~/hospital-server trên Ubuntu. [1]')
h('4 4  Script mở ứng dụng trên Windows',2)
code((ROOT/'Start-App.ps1').read_text(encoding='utf-8-sig'),True)
p('Start-App.ps1 đặt ErrorActionPreference=Stop rồi build .csproj bằng dotnet. Nếu build thất bại, script dừng. SSH dùng BatchMode, kiểm tra host key nghiêm ngặt và timeout 10 giây để đọc app.env trên Ubuntu. DB_PASSWORD được lấy từ dòng cấu hình nhưng không in ra. Không được đưa file cấu hình này lên Git.')
p('TcpClient thử xem 127.0.0.1:11433 có listener chưa. Nếu chưa, Start-Process tạo ssh.exe ở chế độ ẩn với -N và forward 11433 trên Windows đến 1433 tại Ubuntu; ExitOnForwardFailure giúp báo lỗi không mở được forward. Việc listener tồn tại không chứng minh đó đúng là tunnel của dự án, nên nếu cổng bị chương trình khác chiếm phải kiểm tra tiến trình và đích kết nối.')
p('Script dựng HOSPITAL_DB_CONNECTION chỉ cho tiến trình hiện tại và ứng dụng con, khởi chạy dotnet run --no-build rồi khôi phục biến môi trường trước đó trong finally. Password có thể tồn tại trong bộ nhớ tiến trình; gán biến null không bảo đảm xóa mọi bản sao khỏi bộ nhớ. Tunnel mới được tạo không tự bị đóng trong finally hiện tại. TrustServerCertificate=True đi cùng -C ở SQL command là cấu hình lab qua SSH đã kiểm tra host key, không thay thế kiểm chứng chứng chỉ cho máy chủ public.')

doc.add_page_break()
h('5  Thiết kế SQL cho PostgreSQL')
p('Bản PostgreSQL bên dưới dành cho database mới, dùng tên lowercase snake_case để tránh phải đặt nháy kép cho CamelCase. Mô hình giữ hai bảng Users và ApprovalAudit nhưng đổi tên thành public.users và public.approval_audit. File đi kèm là 001-schema.postgresql.sql. Đây là thiết kế tham khảo chuyển đổi, không phải schema đã triển khai trên Ubuntu và không tự chuyển bản ghi từ SQL Server.')
p('Các cột thời gian dùng timestamptz thay DATETIME2 để biểu diễn một thời điểm rõ ràng. created_at mặc định statement_timestamp. approved_by có khóa ngoại bổ sung về users. UNIQUE email dùng lower(email) để chủ động tránh tài khoản trùng chỉ khác hoa thường. Các điểm này được nêu rõ vì không hoàn toàn là thay cú pháp một đổi một so với migration T-SQL. [2] [3]')
PG_SQL = '''-- PostgreSQL 16+ reference schema for a NEW database.
-- Run as the schema owner. This does not migrate SQL Server records.
-- IF NOT EXISTS does not repair an existing table with a different shape.
BEGIN;

CREATE TABLE IF NOT EXISTS public.users (
    user_id integer GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    staff_id varchar(20) NOT NULL UNIQUE,
    full_name varchar(50) NOT NULL,
    email varchar(100),
    salt varchar(32) NOT NULL,
    password_hash varchar(64) NOT NULL,
    department varchar(30),
    requested_role varchar(20),
    phone varchar(10),
    consent boolean NOT NULL DEFAULT false,
    created_at timestamptz NOT NULL DEFAULT statement_timestamp(),
    last_login timestamptz,
    is_admin boolean NOT NULL DEFAULT false,
    approval_status varchar(20) NOT NULL DEFAULT 'PENDING',
    approved_role varchar(20),
    approved_at timestamptz,
    approved_by integer REFERENCES public.users(user_id),
    CONSTRAINT ck_users_requested_role CHECK (
        requested_role IS NULL OR requested_role IN
        ('Doctor', 'Nurse', 'Edge_Engineer')),
    CONSTRAINT ck_users_approved_role CHECK (
        approved_role IS NULL OR approved_role IN
        ('Doctor', 'Nurse', 'Edge_Engineer')),
    CONSTRAINT ck_users_approval_status CHECK (
        approval_status IN ('PENDING', 'APPROVED', 'REJECTED'))
);

CREATE UNIQUE INDEX IF NOT EXISTS ux_users_email
    ON public.users (lower(email)) WHERE email IS NOT NULL;

CREATE INDEX IF NOT EXISTS ix_users_pending_approval
    ON public.users (approval_status, created_at)
    INCLUDE (staff_id, full_name, email, department, requested_role);

CREATE TABLE IF NOT EXISTS public.approval_audit (
    audit_id integer GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    admin_user_id integer NOT NULL REFERENCES public.users(user_id),
    staff_user_id integer NOT NULL REFERENCES public.users(user_id),
    decision varchar(20) NOT NULL CHECK (
        decision IN ('APPROVED', 'REJECTED')),
    approved_role varchar(20) CHECK (
        approved_role IS NULL OR approved_role IN
        ('Doctor', 'Nurse', 'Edge_Engineer')),
    action_at timestamptz NOT NULL
);

COMMIT;
'''
(OUT/'001-schema.postgresql.sql').write_text(PG_SQL,encoding='utf-8')
pg_lines=PG_SQL.splitlines()
for start,end,title,explain in [
(1,5,'5 1  Mở giao dịch','BEGIN nhóm thao tác DDL vào một giao dịch. Script được chạy trên database đã chọn bằng psql -d; PostgreSQL không dùng USE hoặc GO. IF NOT EXISTS giúp không tạo lại đối tượng có cùng tên nhưng không bảo đảm bảng cũ đúng cấu trúc. Script này nên áp dụng cho database mới; nâng cấp schema đã có cần migration ALTER riêng.'),
(6,23,'5 2  Các cột của users','GENERATED ALWAYS AS IDENTITY sinh khóa tự động, tương đương mục đích IDENTITY của SQL Server. PostgreSQL VARCHAR với encoding UTF8 lưu được tiếng Việt, không cần NVARCHAR hoặc tiền tố N trước chuỗi. boolean dùng true/false thay BIT 0/1. Cột có thể NULL giữ tính linh hoạt của hồ sơ cũ; validation của form vẫn yêu cầu các trường thiết yếu. Staff ID là NOT NULL UNIQUE. approved_by REFERENCES users tạo quan hệ tự tham chiếu.'),
(24,32,'5 3  CHECK cho vai trò và trạng thái','Ba CHECK giới hạn requested_role, approved_role và approval_status giống mô hình nghiệp vụ. IS NULL OR cho phép role trống. Các CHECK không thay thế validation thông báo theo trường và không chứng minh admin là người thực hiện câu SQL. Kiểm tra đúng vai trò được đề nghị vẫn phải có trong câu UPDATE xử lý yêu cầu.'),
(33,39,'5 4  Chỉ mục email và hàng chờ','WHERE email IS NOT NULL tạo partial index. lower(email) làm các email chỉ khác hoa thường bị xem là trùng, khớp cách AuthService lưu email lowercase. Chỉ mục thứ hai hỗ trợ lọc theo approval_status và thứ tự thời gian, INCLUDE chứa các trường của hàng chờ. PostgreSQL không có lỗi yêu cầu SET QUOTED_IDENTIFIER khi tạo hoặc cập nhật các index này. [3]'),
(40,51,'5 5  Bảng nhật ký','approval_audit có identity và hai khóa ngoại về users. Các quyết định được giới hạn APPROVED/REJECTED. action_at là timestamptz do thao tác duyệt cung cấp. INSERT audit phải cùng transaction với UPDATE user để tránh có quyết định mà thiếu log hoặc log mà chưa có quyết định.'),
(52,len(pg_lines),'5 6  Commit schema','COMMIT lưu mọi thao tác thành công trong giao dịch. Khi chạy bằng psql nên bật ON_ERROR_STOP=1; nếu SQL lỗi thì dừng, thay vì bỏ qua lỗi và tiếp tục các lệnh không đúng. File không chứa password, CREATE ROLE hoặc GRANT; quyền được thiết lập riêng bằng tài khoản quản trị.')]:
    h(title,2);code('\n'.join(pg_lines[start-1:end]),True,start);p(explain)
h('5 7  Cấp quyền cho login của ứng dụng',2)
p('Giả sử role hospital_app đã được tạo, dùng tài khoản sở hữu schema để cấp quyền sau. Đây là quyền DB cho login dùng chung của ứng dụng lab, khác vai trò Doctor hoặc Admin trong bảng users. Tên database của bản PostgreSQL dùng lowercase quanlynguoidung. [4]')
code('''GRANT CONNECT ON DATABASE quanlynguoidung TO hospital_app;
GRANT USAGE ON SCHEMA public TO hospital_app;
GRANT SELECT ON public.users TO hospital_app;
GRANT INSERT (staff_id, full_name, email, salt, password_hash,
    department, requested_role, phone, consent)
    ON public.users TO hospital_app;
GRANT UPDATE (last_login, approval_status, approved_role,
    approved_at, approved_by) ON public.users TO hospital_app;
GRANT SELECT, INSERT ON public.approval_audit TO hospital_app;
GRANT USAGE, SELECT ON ALL SEQUENCES IN SCHEMA public TO hospital_app;''')
p('Quyền INSERT theo cột không cho client tự ghi is_admin, approval_status hoặc approved_by khi đăng ký. Quyền UPDATE không có is_admin nên admin đầu tiên phải được bật bởi quản trị DB. Các lệnh không cấp DELETE hay ALTER TABLE. ALL SEQUENCES ở đây chỉ áp dụng cho các sequence đã có; nếu tạo mới sequence sau này phải cấp thêm quyền hoặc dùng ALTER DEFAULT PRIVILEGES phù hợp.')
p('Login dùng chung vẫn có thể tự gửi UPDATE các cột phê duyệt hoặc đọc hash của tài khoản khác vì các quyền đã cấp. Để đưa vào bệnh viện, API phải giữ credential DB trên server, xác thực actor và thực hiện quyết định theo quyền đã kiểm tra. Việc đổi SQL Server sang PostgreSQL không tự giải quyết ranh giới bảo mật này.')
h('5 8  Các truy vấn PostgreSQL tương đương',2)
p('Các ví dụ dưới dùng $1, $2 theo tham số vị trí của Npgsql. Chúng là mẫu cho repository, không thể dán nguyên vào psql mà chưa bind tham số. Các tên cột snake_case phải được ánh xạ về User giống phần giải thích FindAsync.')
for title, sql, explanation in [
('Kiểm tra trùng', '''SELECT EXISTS (
    SELECT 1 FROM public.users
    WHERE staff_id = $1 OR lower(email) = lower($2)
);''','Thay COUNT(*) bằng EXISTS khi chỉ cần biết có hay không. $1 là staff ID, $2 là email. Việc so sánh lower(email) đồng nhất với UNIQUE index.'),
('Thêm tài khoản', '''INSERT INTO public.users
    (staff_id, password_hash, salt, full_name, email,
     department, requested_role, phone, consent)
VALUES ($1, $2, $3, $4, $5, $6, $7, $8, $9);''','Chỉ ghi các trường do đăng ký tạo, còn is_admin và approval_status lấy default. Thứ tự Add parameter trong Npgsql phải trùng thứ tự vị trí.'),
('Tìm hồ sơ', '''SELECT user_id, staff_id, full_name, email, department,
       requested_role, phone, consent, created_at, last_login,
       salt, password_hash, is_admin, approval_status, approved_role
FROM public.users
WHERE staff_id = $1 OR lower(email) = lower($1);''','Giữ 15 cột cùng thứ tự ánh xạ hiện có để chuyển reader thuận tiện. Email được tìm không phân biệt hoa thường; staff ID vẫn so sánh chính xác.'),
('Cập nhật lần đăng nhập', '''UPDATE public.users SET last_login = statement_timestamp()
WHERE user_id = $1
RETURNING last_login;''','RETURNING trả giá trị mới giống mục đích OUTPUT inserted của SQL Server. timestamptz cần đọc và trình bày múi giờ đúng. [5]'),
('Danh sách chờ', '''SELECT user_id, staff_id, full_name, email, department,
       requested_role, phone, consent, created_at, last_login,
       is_admin, approval_status, approved_role
FROM public.users
WHERE approval_status = 'PENDING' AND is_admin = false
ORDER BY created_at, user_id;''','Ví dụ đã bỏ salt/password_hash vì màn hình admin không cần; do vậy phải thay ordinal ánh xạ reader từ vị trí 10 trở đi.'),
('Quyết định và audit', '''-- Run both commands in ONE Npgsql transaction.
UPDATE public.users
SET approval_status = $1,
    approved_role = CASE WHEN $1 = 'APPROVED' THEN $2 ELSE NULL END,
    approved_at = statement_timestamp(), approved_by = $3
WHERE user_id = $4 AND approval_status = 'PENDING'
  AND is_admin = false
  AND ($1 = 'REJECTED' OR requested_role = $2)
  AND EXISTS (SELECT 1 FROM public.users
              WHERE user_id = $3 AND is_admin = true);

-- Insert only if UPDATE changed exactly one row.
INSERT INTO public.approval_audit
    (admin_user_id, staff_user_id, decision, approved_role, action_at)
VALUES ($1, $2, $3, $4, statement_timestamp());''','Tham số của UPDATE lần lượt là decision, role, admin ID, staff ID. INSERT dùng bộ tham số riêng: admin ID, staff ID, decision, role; khi từ chối thì role phải NULL. C# kiểm tra affectedRows==1 trước INSERT. Nếu không đúng một hàng thì rollback; nếu INSERT lỗi cũng rollback. Không nên ghép INSERT vô điều kiện khi UPDATE không tác động hàng nào.')]:
    h(title,3);code(sql);p(explanation)

doc.add_page_break()
h('6  Những thay đổi C# khi dùng PostgreSQL')
p('Các mục sau là hướng dẫn chuyển đổi, không phải những thay đổi đã áp dụng vào ứng dụng. Script PostgreSQL đi kèm chưa được chạy trên một instance PostgreSQL thật trong quá trình viết báo cáo. Giữ database SQL Server đang dùng cho tới khi repository mới và các kiểm thử tích hợp đã hoàn thành.')
table(['SQL Server hiện tại','PostgreSQL tương ứng'],[
('Microsoft.Data.SqlClient','Npgsql'),('SqlConnection và SqlCommand','NpgsqlConnection và NpgsqlCommand'),
('SqlTransaction','NpgsqlTransaction'),('SqlDbType.NVarChar hoặc VarChar','NpgsqlDbType.Varchar hoặc Text'),
('SqlDbType.Bit / Int','NpgsqlDbType.Boolean / Integer'),('SqlException.Number 2601 hoặc 2627','PostgresException.SqlState 23505'),
('Lỗi SQL 207 hoặc 208','SQLSTATE 42703 hoặc 42P01'),('dbo.Users và CamelCase','public.users và snake_case'),
('OUTPUT inserted.LanDangNhapCuoi','RETURNING last_login'),('SYSDATETIME()','statement_timestamp()'),
('HOSPITAL_DB_CONNECTION có Server và User ID','Host Port Database Username Password')],[8.5,8.5])
h('6 1  Driver và thời gian sống của kết nối',2)
p('Thêm gói NuGet Npgsql vào .csproj và tạo PostgresUserRepository : IUserRepository. NpgsqlDataSource thường được tạo một lần cho ứng dụng và dùng pool kết nối, thay vì tạo data source mới mỗi thao tác. Những kết nối mở bằng OpenConnectionAsync vẫn cần await using. Npgsql khuyến nghị data source và hỗ trợ tham số vị trí $1, $2. [6]')
code('''// Illustrative code for the NEW PostgreSQL repository.
using Npgsql;
using NpgsqlTypes;

await using var dataSource = NpgsqlDataSource.Create(connectionString);
await using var connection = await dataSource.OpenConnectionAsync();
await using var command = new NpgsqlCommand(
    "SELECT user_id FROM public.users WHERE staff_id = $1", connection);
command.Parameters.Add(new NpgsqlParameter
{
    NpgsqlDbType = NpgsqlDbType.Varchar,
    Value = staffId
});
var value = await command.ExecuteScalarAsync();''')
p('Đoạn này minh họa kiểu provider và cách bind tham số, chưa là lớp repository hoàn chỉnh. Với role hoặc department NULL, dùng DBNull.Value và khai báo NpgsqlDbType rõ để provider biết kiểu. Các command trong transaction phải dùng cùng connection. Cần giữ kiểm tra rows affected, rollback và audit như mô tả chương 5.')
h('6 2  Ngoại lệ và mã lỗi',2)
code('''catch (PostgresException ex) when (ex.SqlState == "23505")
{
    throw new DuplicateUserException();
}''')
p('23505 biểu thị vi phạm UNIQUE; repository chuyển thành DuplicateUserException để AuthService vẫn trả thông báo trùng thân thiện. 42703 là undefined_column, 42P01 là undefined_table; hai mã này tương ứng lỗi schema chưa khớp. Không dùng SqlException.Number của SQL Server để kiểm tra PostgreSQL. Lỗi network thường là NpgsqlException, có thể khác PostgresException từ server; cần phân biệt với lỗi constraint hoặc thiếu quyền. [7]')
h('6 3  Chuỗi kết nối và SSH tunnel',2)
code('''Host=127.0.0.1;Port=15432;Database=quanlynguoidung;
Username=hospital_app;Password=<read from protected configuration>;
SSL Mode=VerifyFull;Root Certificate=<trusted PostgreSQL CA file>;''')
p('Đây là mẫu thông số, các dấu <...> phải được thay bằng cấu hình thật; không lưu password trong source. Khi dùng VerifyFull qua 127.0.0.1, chứng chỉ phải có SAN phù hợp tên hoặc IP được dùng; nếu không sẽ không xác minh được. Cần lựa chọn cấu hình TLS khớp chứng chỉ và cách tunnel, thay vì chép TrustServerCertificate của SqlClient sang Npgsql. Tài liệu Npgsql mô tả các lựa chọn SSL Mode và chuỗi kết nối. [8]')
p('Tunnel minh họa PostgreSQL chuyển cổng 15432 của Windows tới cổng mặc định 5432 tại Ubuntu. Cổng 11433→1433 trong Start-App.ps1 là của SQL Server. Script hiện tại cũng đọc cấu hình hospital-sql và tạo chuỗi SqlClient, do đó phải sửa cả cổng, cấu hình và chuỗi kết nối khi chuyển PostgreSQL.')
code('ssh -N -L 127.0.0.1:15432:127.0.0.1:5432 khim@192.168.1.42')
h('6 4  Thời gian và đọc dữ liệu',2)
p('Với timestamptz, Npgsql hiện trả DateTime biểu thị UTC; ghi DateTime vào timestamptz cũng cần giá trị UTC. MainForm phải chuyển sang múi giờ hiển thị mong muốn thay vì chỉ ToString ngay. Có thể dùng .ToLocalTime khi máy client chắc chắn đặt đúng múi giờ, hoặc TimeZoneInfo để chọn Asia/Ho_Chi_Minh tương ứng môi trường. Giá trị datetime của SQL Server cũ không có múi giờ nên việc chuyển dữ liệu cần biết múi giờ nguồn. [9]')
h('6 5  Phần giữ được và phần phải đổi',2)
p('Giữ lại Models, phần lớn Validation, PasswordHasher và bố cục Forms. AuthService và AdminService cần sửa ánh xạ ngoại lệ provider. Program phải tạo repository mới. MainForm hiện hard-code UserRepository khi mở admin nên phải thay hoặc tốt hơn là nhận AdminService qua constructor. SelfTest.MemoryRepository vẫn dùng được, nhưng test lỗi kết nối thật phải chuyển sang Npgsql. Các SQL trong UserRepository phải chuyển tên bảng, kiểu boolean, thời gian, RETURNING và binding tham số.')
p('Nếu chuyển dữ liệu cũ, cần sao lưu, export/import, kiểm tra số hàng, khóa chính, UNIQUE email và khóa ngoại, xử lý múi giờ, rồi đồng bộ identity sequence trước khi thêm tài khoản mới. Không được chèn chuỗi mật khẩu nguyên văn vào password_hash; phải giữ salt/hash và cùng tham số PBKDF2 hoặc thực hiện quy trình đặt lại mật khẩu có chủ đích.')

doc.add_page_break()
h('7  Hướng dẫn cài đặt và sử dụng')
h('7 1  Quy trình đang chạy với SQL Server',2)
p('Đây là quy trình cho dự án hiện tại. PC Ubuntu cần bật, laptop và PC truy cập được nhau tại 192.168.1.42, SSH key đã cấu hình và host key đã xác minh. .NET 10 SDK dùng để build trên Windows. Ubuntu cần Docker, container hospital-sql, database QuanLyNguoiDung và login hospital_app cùng cấu hình app.env đã tạo từ bước setup ban đầu.')
p('Bước 1. Trên Ubuntu, xác nhận container rồi chạy migration đã được sửa. Các file script và 002-profile.sql phải cùng nằm trong ~/hospital-server; bản script Ubuntu phải chứa -I ở lệnh sqlcmd của cả hai script.')
code('''sudo docker ps
grep sqlcmd ~/hospital-server/apply-profile.sh
grep sqlcmd ~/hospital-server/promote-admin.sh
sudo bash ~/hospital-server/apply-profile.sh''')
p('Nếu grep không có -I, mở đúng tệp bằng sudo nano và thêm -I sau -C. Trong nano, Ctrl+O rồi Enter để lưu, Ctrl+X để thoát. apply-profile.sh phải in Profile schema update complete; đừng chỉ dựa vào việc quay về shell prompt. Password sudo là mật khẩu Ubuntu, không phải mật khẩu tài khoản app hay SQL.')
p('Bước 2. Mở ứng dụng trên Windows bằng PowerShell để nhận cấu hình DB và SSH tunnel.')
code("& 'D:\\Doc\\[Network Programming]\\BaiTap2.2\\Start-App.ps1'")
p('Nếu dùng Visual Studio, mở HospitalUsers.csproj với bản hỗ trợ .NET 10. Chạy thẳng exe mà thiếu HOSPITAL_DB_CONNECTION sẽ bị báo chưa cấu hình. Start-App.ps1 là cách đã có để truyền cấu hình vào tiến trình. Một cửa sổ chạy ssh -N mà không in gì thường là tunnel đang giữ kết nối; không cần đóng cửa sổ đó để mong nhận prompt.')
h('7 2  Đăng ký nhân viên',2)
p('Tại Đăng nhập chọn Đăng ký tài khoản mới. Điền họ tên có chữ và khoảng trắng, staff ID dạng BV-1024, email thuộc hospitalX.vn, số điện thoại hợp lệ, khoa nếu có, vai trò đề nghị, mật khẩu và xác nhận. hospitalX.vn là miền minh họa trong validation; chương trình không gửi email và không kiểm tra mailbox.')
p('Mật khẩu cần 12–64 ký tự với bốn nhóm chữ hoa, chữ thường, số, ký tự đặc biệt; tránh chứa họ tên hoặc local-part email. Tích đồng ý cam kết rồi bấm Đăng ký. Khi thành công form đăng ký đóng, staff ID được điền sẵn ở form đăng nhập. Nếu chỉ thấy dữ liệu đã nhập trên form nhưng còn báo lỗi thì tài khoản chưa chắc đã được lưu. Sau đăng ký mới, IsAdmin=false và trạng thái PENDING.')
h('7 3  Bật admin đầu tiên',2)
p('Chỉ thực hiện sau khi tài khoản đã đăng ký thành công. Ví dụ staff ID đã lưu là BV-T000 thì trên Ubuntu chạy:')
code('sudo bash ~/hospital-server/promote-admin.sh BV-T000')
p('Thông báo thành công là Administrator access enabled for the specified account. Nếu báo account was not found, kiểm tra lại mã trong DB và lần đăng ký. Nếu báo UPDATE failed với QUOTED_IDENTIFIER, chỉnh chính promote-admin.sh thêm -I; chỉnh apply-profile.sh không làm thay đổi phiên SQL của promote-admin.sh. Admin mới phải đăng xuất rồi đăng nhập lại để User trong form nhận IsAdmin=true.')
h('7 4  Phê duyệt hoặc từ chối',2)
p('Đăng nhập tài khoản admin và bấm Quản trị yêu cầu. Bấm Tải lại nếu cần. Chọn một hàng đang PENDING. Ở Cấp vai trò chọn đúng Doctor, Nurse hoặc Edge_Engineer theo Vai trò đề nghị của hàng. Bấm Duyệt rồi Yes để xác nhận; muốn từ chối thì bấm Từ chối và Yes. Việc chọn Doctor cho yêu cầu Nurse bị chặn; đây là hành vi dự kiến.')
p('Sau xử lý, tài khoản rời danh sách chờ. Người được duyệt đăng xuất và đăng nhập lại để hồ sơ hiện Đã duyệt. Tài khoản được promote thành admin sẽ không nằm trong hàng chờ vì truy vấn loại IsAdmin=true. Màn hình rỗng có thể là tất cả yêu cầu đã xử lý hoặc chỉ có admin, không có nghĩa bảng Users rỗng. Không thể cấp role Admin từ ComboBox, và chưa có nút gửi lại yêu cầu đã REJECTED.')
h('7 5  Xem dữ liệu trên Ubuntu',2)
p('Chạy lệnh đầu trong Terminal Ubuntu để mở sqlcmd. Các dòng SELECT sau phải nhập ở prompt 1> của sqlcmd, không phải prompt $ của shell. GO ở dòng riêng gửi batch SQL tới server; EXIT thoát sqlcmd. Không nhập lệnh Linux như cat vào prompt SQL.')
code('''sudo docker exec -it hospital-sql bash -lc 'SQLCMDPASSWORD="$MSSQL_SA_PASSWORD" /opt/mssql-tools18/bin/sqlcmd -S localhost -U sa -C -I -d QuanLyNguoiDung' ''')
code('''SELECT UserId, TenDangNhap, HoTen, IsAdmin, ApprovalStatus, ApprovedRole
FROM dbo.Users;
GO
SELECT AuditId, AdminUserId, StaffUserId, Decision, ApprovedRole, ActionAt
FROM dbo.ApprovalAudit ORDER BY AuditId DESC;
GO
EXIT''')
p('Không cần đọc file MDF trực tiếp để xem người dùng. File dữ liệu của SQL Server ở trong container dưới /var/opt/mssql; đường dẫn thật trên Ubuntu phụ thuộc mount. Muốn xác định vùng lưu trữ từ chính container đang chạy, dùng lệnh sau trong shell:')
code("sudo docker inspect hospital-sql --format '{{range .Mounts}}{{println .Source \"->\" .Destination}}{{end}}'")
p('Sao lưu bằng script backup-sql.sh đã có, kiểm tra kết quả và giữ bản sao ra thiết bị khác. Lệnh docker inspect chỉ đọc cấu hình; không xóa volume hoặc container để sửa lỗi đăng ký.')
h('7 6  Chuẩn bị PostgreSQL sau khi chuyển repository',2)
p('Hướng dẫn sau áp dụng cho một PostgreSQL server đã cài trên Ubuntu và database mới. Nó chưa làm app hiện tại chạy được. Dùng psql thay sqlcmd; không dùng script Docker SQL Server để thao tác PostgreSQL.')
code('''# Ubuntu Terminal. Create these only if they do not already exist.
sudo -u postgres createuser --pwprompt hospital_app
sudo -u postgres createdb --owner=postgres quanlynguoidung

# Copy 001-schema.postgresql.sql to this Ubuntu path first.
sudo -u postgres psql -v ON_ERROR_STOP=1 -d quanlynguoidung \
    -f /home/khim/hospital-server/001-schema.postgresql.sql''')
p('Sau đó mở psql bằng sudo -u postgres psql -d quanlynguoidung và chạy phần GRANT ở chương 5. Role hospital_app phải có mật khẩu và cách kết nối phù hợp pg_hba.conf; chỉ tạo role và bảng không tự cấu hình truy cập mạng. Khi repository mới hoạt động, đăng ký một tài khoản qua app để tạo salt/hash đúng rồi bật admin bằng SQL quản trị có kiểm tra đúng một hàng:')
code('''BEGIN;
UPDATE public.users SET is_admin = true
WHERE staff_id = 'BV-T000'
RETURNING user_id, staff_id, is_admin;
-- COMMIT only after checking that exactly the intended row was returned.
COMMIT;''')
p('Nếu không có hàng hoặc sai tài khoản, dùng ROLLBACK thay COMMIT. Các truy vấn xem dữ liệu trên PostgreSQL dùng SELECT từ public.users và public.approval_audit, kết thúc bằng dấu chấm phẩy; không thêm GO. \\q thoát psql, \\dt xem danh sách bảng, \\d public.users xem cấu trúc.')

h('8  Kiểm thử và xử lý lỗi')
h('8 1  Chạy build và self test hiện tại',2)
code("""dotnet build 'D:\\Doc\\[Network Programming]\\BaiTap2.2\\HospitalUsers\\HospitalUsers.csproj'
dotnet 'D:\\Doc\\[Network Programming]\\BaiTap2.2\\HospitalUsers\\bin\\Debug\\net10.0-windows\\HospitalUsers.dll' --self-test 'D:\\Doc\\[Network Programming]\\BaiTap2.2\\test-output'""")
p('Đọc self-test.txt và số PASS/FAIL của lần chạy. Bộ test hiện có 27 điều kiện Check, phần lớn dùng MemoryRepository; thêm một kết nối SQL bị từ chối thật để kiểm tra khôi phục UI. Kết quả tự kiểm tra trước đó không xác nhận migration hoặc promotion mới trên Ubuntu đã thành công. Báo cáo này không ghi các ca tích hợp chưa thực hiện là Đạt.')
h('8 2  Các ca kiểm thử tích hợp cần thực hiện',2)
table(['Ca','Thao tác','Kết quả cần quan sát'],[
('Đăng ký hợp lệ','Dùng staff ID và email mới','Một hàng Users mới; hash khác password; PENDING và IsAdmin=false'),
('Trùng dữ liệu','Đăng ký lại mã hoặc email','Lỗi trùng, không thêm hàng mới'),
('Validation','Sai phone hoặc mật khẩu xác nhận','Lỗi đúng ô, không INSERT'),
('Đăng nhập','Đúng mã/email và password','MainForm hiện hồ sơ đúng, LastLogin được cập nhật'),
('Sai thông tin','Sai password hoặc mã chưa có','Cùng lỗi chung; xóa password và bật lại nút'),
('Bootstrap admin','Promote một tài khoản đã có','IsAdmin=true; đăng nhập lại hiện nút quản trị'),
('Duyệt đúng role','Admin duyệt yêu cầu Nurse thành Nurse','Users APPROVED, ApprovedRole=Nurse và một audit mới'),
('Role sai','Duyệt Nurse thành Doctor','UI hoặc DB chặn, không có audit mới'),
('Từ chối','Admin từ chối hàng PENDING','REJECTED, ApprovedRole=NULL, có audit'),
('Xử lý đồng thời','Hai admin xử lý cùng yêu cầu','Chỉ một UPDATE thành công và một quyết định được commit'),
('Lỗi mạng','Ngắt tunnel rồi thử đăng nhập','Lỗi dễ hiểu; UI không kẹt trạng thái chờ'),
('PostgreSQL','Chạy lại toàn bộ ca với repository mới','Kiểm chứng schema, role, UTC, UNIQUE và transaction thực')],[3.1,5.3,8.6])
h('8 3  Tra cứu lỗi thường gặp',2)
table(['Thông báo hoặc dấu hiệu','Nguyên nhân cần kiểm tra','Cách xử lý'],[
('Schema chưa cập nhật','Migration chưa commit hoặc app dùng DB khác','Chạy migration, đọc output, kiểm tra các cột trong đúng DB'),
('CREATE INDEX hoặc UPDATE lỗi QUOTED_IDENTIFIER','Phiên sqlcmd chưa bật lựa chọn cần cho filtered index','Thêm -I vào đúng script phát sinh lỗi; SET ở phiên khác không truyền sang'),
('Account was not found','Mã chưa tồn tại hoặc gõ sai','Đăng ký thành công trước và đọc staff ID từ Users'),
('Admin button chưa hiện','User trong form vẫn giữ IsAdmin cũ','Đăng xuất rồi đăng nhập lại'),
('Hàng chờ rỗng','Đã duyệt/từ chối hoặc tài khoản là admin','Đọc Users; tạo một đăng ký nhân viên mới để thử'),
('Không thể kết nối DB','Tunnel, container, password, quyền hoặc lỗi SQL bị gộp','Kiểm tra ssh, docker ps và lỗi server cụ thể; không đoán chỉ dựa vào UI'),
('psql lỗi USE GO hoặc NVARCHAR','Đang chạy T-SQL trên PostgreSQL','Dùng script PostgreSQL và psql -d đúng database'),
('SQLSTATE 23505','Vi phạm UNIQUE trong PostgreSQL','Không INSERT tiếp; ánh xạ về lỗi trùng'),
('SQLSTATE 42703 hoặc 42P01','Sai tên cột/bảng hoặc schema','Kiểm tra snake_case, public và migration'),
('Đã duyệt nhưng hồ sơ chưa đổi','MainForm dùng User lấy lúc đăng nhập','Đăng nhập lại để đọc trạng thái mới')],[5,5.5,6.5])
h('8 4  Giới hạn của phiên bản hiện tại',2)
p('Chưa có server API, token phiên, khóa sau nhiều lần sai, OTP, quên mật khẩu, gửi email thật, thu CSI hoặc dữ liệu bệnh nhân. Quyền duyệt trong WinForms là luồng minh họa dùng chung login DB. MainForm và AdminForm giữ User do client nhận sau đăng nhập, vì vậy hệ thống hospital thực tế phải đặt quyết định truy cập tại server và kiểm tra quyền ở mỗi yêu cầu.')
p('Code hiện chưa có log ngoại lệ chi tiết; cách gom mọi SqlException thành lỗi kết nối có thể làm chẩn đoán khó. UI dùng tọa độ cố định nên cần kiểm tra DPI. Bộ tự kiểm tra memory không bảo đảm constraint, permissions, transaction và collation của DB thật. Các giới hạn này là phạm vi cần xử lý trong giai đoạn mở rộng, không phải chức năng đã hoàn thành.')

h('9  Thuật ngữ và tài liệu tham khảo')
table(['Thuật ngữ','Giải thích'],[
('Repository','Lớp tập trung truy cập dữ liệu phía sau một hợp đồng'),
('Migration','Script thay đổi cấu trúc DB đã có'),
('Salt và hash','Salt ngẫu nhiên và kết quả băm dùng xác minh mật khẩu'),
('Transaction','Nhóm thay đổi cùng commit hoặc cùng rollback'),
('Audit','Bản ghi ai xử lý tài khoản nào khi nào và bằng quyết định gì'),
('SSH tunnel','Chuyển tiếp cổng qua kết nối SSH được xác thực'),
('Filtered hoặc partial index','Chỉ mục chỉ chứa các hàng thỏa điều kiện WHERE'),
('Identity','Cột khóa được sinh tự động'),
('SQLSTATE','Mã lỗi chuẩn dạng chuỗi do PostgreSQL trả về'),
('timestamptz','Kiểu biểu diễn thời điểm có xử lý múi giờ của PostgreSQL')],[4.7,12.3])
p('Nguồn chính của phần phân tích là các tệp .cs, .csproj, .sql, .sh và Start-App.ps1 trong dự án tại thời điểm lập báo cáo. Các trích mã trong chương 3 và 4 giữ nguyên nội dung theo khoảng dòng. PostgreSQL schema và các ví dụ chuyển đổi là phần được thiết kế để giải thích kỹ thuật, chưa được triển khai vào ứng dụng hiện tại.')
references=[
('[1] Microsoft Learn về sqlcmd và tùy chọn -I','https://learn.microsoft.com/en-us/sql/tools/sqlcmd/sqlcmd-utility?view=sql-server-ver17'),
('[2] PostgreSQL 16 CREATE TABLE','https://www.postgresql.org/docs/16/sql-createtable.html'),
('[3] PostgreSQL 16 Partial Indexes','https://www.postgresql.org/docs/16/indexes-partial.html'),
('[4] PostgreSQL 16 GRANT','https://www.postgresql.org/docs/16/sql-grant.html'),
('[5] PostgreSQL 16 UPDATE và RETURNING','https://www.postgresql.org/docs/16/sql-update.html'),
('[6] Npgsql Basic Usage','https://www.npgsql.org/doc/basic-usage.html'),
('[7] PostgreSQL 16 Error Codes','https://www.postgresql.org/docs/16/errcodes-appendix.html'),
('[8] Npgsql Connection String Parameters','https://www.npgsql.org/doc/connection-string-parameters.html'),
('[9] Npgsql Date and Time Handling','https://www.npgsql.org/doc/types/datetime.html')]
for title,url in references:p(title+'\n'+url)

doc.save(OUT/'BaoCao_GiaiThichCode_WinForms_PostgreSQL.docx')
(WORK/'coverage.json').write_text(json.dumps(coverage,ensure_ascii=False,indent=2),encoding='utf-8')
print(json.dumps({'docx':str(OUT/'BaoCao_GiaiThichCode_WinForms_PostgreSQL.docx'),'source_files':len(set(x['file'] for x in coverage)),'source_blocks':len(coverage),'paragraphs':len(doc.paragraphs)},ensure_ascii=False))

