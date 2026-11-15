// Hien QR, nhan ma TOTP hoac ma khoi phuc va gui len may chu.
// Ma lien ket va ma khoi phuc la bi mat; khong chup hoac ghi log du lieu that.
using HospitalUsers.Models;
using HospitalUsers.Services;
using QRCoder;

namespace HospitalUsers.Forms;

public sealed class AuthenticatorForm : Form
{
    private readonly IAuthenticatorAuthService service;
    private OperationResult challenge;
    private readonly Label title=new() { AutoSize=true,Font=new Font("Segoe UI",19,FontStyle.Bold) };
    private readonly Label description=new() { AutoSize=true,MaximumSize=new Size(520,0) };
    private readonly PictureBox qr=new() { Size=new Size(240,240),SizeMode=PictureBoxSizeMode.Zoom,Visible=false };
    private readonly TextBox secret=new() { ReadOnly=true,Width=520,Visible=false };
    private readonly Label prompt=new() { AutoSize=true };
    private readonly TextBox code=new() { Width=520,MaxLength=64 };
    private readonly Label message=new() { AutoSize=true,MaximumSize=new Size(520,0),ForeColor=Color.Firebrick };
    private readonly Button submit=new() { Text="Xác nhận",AutoSize=true,MinimumSize=new Size(140,40) };
    private readonly Button cancel=new() { Text="Hủy",AutoSize=true,MinimumSize=new Size(100,40) };
    private bool busy;
    public OperationResult? Result { get; private set; }
    // Tao giao dien nhap ma xac thuc dong (QR, ma TOTP 6 so, ma thiet lap hoac ma khoi phuc).
    public AuthenticatorForm(IAuthenticatorAuthService service,OperationResult challenge)
    {
        this.service=service;this.challenge=challenge;
        Text="Xác thực tài khoản";Font=new Font("Segoe UI",11);ClientSize=new Size(580,650);
        StartPosition=FormStartPosition.CenterParent;MinimumSize=new Size(600,400);MaximizeBox=false;BackColor=Color.White;
        var layout=new FlowLayoutPanel { Dock=DockStyle.Fill,Padding=new Padding(24),FlowDirection=FlowDirection.TopDown,WrapContents=false,AutoScroll=true };
        foreach(Control control in new Control[]{title,description,qr,secret,prompt,code,submit,cancel,message}) { control.Margin=new Padding(0,0,0,14);layout.Controls.Add(control); }
        Controls.Add(layout);AcceptButton=submit;CancelButton=cancel;
        submit.Click+=async (_,_)=>await Submit();cancel.Click+=(_,_)=>Close();
        FormClosing+=(_,e)=>e.Cancel=busy;
        Shown+=(_,_)=>code.Select();
        FormClosed+=(_,_)=>{ qr.Image?.Dispose();secret.Clear();code.Clear(); };
        Render();
    }
    // Cap nhat tieu de, goi y nhap ma va ve ma QR cuc bo neu may chu tra ve AuthenticatorUri.
    private void Render()
    {
        bool setup=challenge.AuthenticatorSecret is not null;
        bool token=challenge.OtpPurpose=="totp-setup-required";
        title.Text=setup?"Liên kết ứng dụng xác thực":token?"Thiết lập tài khoản":"Xác thực tài khoản";
        description.Text=challenge.Message;
        code.Clear();code.UseSystemPasswordChar=token;code.MaxLength=token?64:35;
        prompt.Text=token?"Mã thiết lập một lần do quản trị viên cấp":challenge.OtpPurpose=="totp-recovery"?"Mã khôi phục đã lưu (không phải mã 6 chữ số)":setup?"Mã 6 chữ số từ ứng dụng xác thực":"Mã 6 chữ số hoặc mã khôi phục chưa dùng";
        secret.Visible=qr.Visible=setup;
        secret.Text=challenge.AuthenticatorSecret??"";
        if(setup&&challenge.AuthenticatorUri is not null)
        {
            using var generator=new QRCodeGenerator();
            using var data=generator.CreateQrCode(challenge.AuthenticatorUri,QRCodeGenerator.ECCLevel.M);
            using var png=new PngByteQRCode(data);
            using var stream=new MemoryStream(png.GetGraphic(6));
            using var image=Image.FromStream(stream);
            qr.Image?.Dispose();qr.Image=new Bitmap(image);
            description.Text+="\nGoogle Authenticator, Microsoft Authenticator hoặc ứng dụng TOTP tương thích. Có thể nhập khóa thủ công bên dưới QR.";
        }
        code.Focus();
    }
    // Gui ma thiet lap de lay QR hoac xac thuc ma TOTP/ma khoi phuc; luu ma khoi phuc neu moi kich hoat.
    private async Task Submit()
    {
        if(busy)return;
        if(string.IsNullOrWhiteSpace(code.Text)){message.Text="Vui lòng nhập mã.";return;}
        bool completed=false;
        busy=true;submit.Enabled=cancel.Enabled=code.Enabled=false;UseWaitCursor=true;
        try
        {
            if(challenge.OtpPurpose=="totp-setup-required")
            {
                var next=await service.BeginAuthenticatorSetupAsync(challenge.ChallengeId!,code.Text.Trim());
                if(next.ChallengeId is null){message.Text=next.Message;return;}
                challenge=next;message.Text="";Render();return;
            }
            Result=await service.VerifyOtpAsync(challenge.ChallengeId!,code.Text.Trim(),challenge.OtpPurpose!);
            message.Text=Result.Message;code.Clear();
            if(!Result.Success)return;
            if(Result.RecoveryCodes is {Count:>0} codes) ShowRecoveryCodes(codes);
            // A setup response is never a login session. Re-enter the normal login flow.
            // Phan hoi thiet lap khong cap phien dang nhap; nguoi dung can dang nhap lai voi ma moi.
            completed=true;
        }
        finally {busy=false;submit.Enabled=cancel.Enabled=code.Enabled=true;UseWaitCursor=false;}
        if(completed){DialogResult=DialogResult.OK;Close();}
    }
    // Hien hop thoai bat buoc xac nhan da luu 10 ma khoi phuc (hoac luu ra tep txt) chi mot lan.
    private void ShowRecoveryCodes(IReadOnlyList<string> codes)
    {
        using var form=new Form { Text="Lưu mã khôi phục",ClientSize=new Size(600,520),StartPosition=FormStartPosition.CenterParent,Font=Font,ControlBox=false };
        var text=new TextBox { Multiline=true,ReadOnly=true,Font=new Font("Consolas",12),Dock=DockStyle.Fill,Text="Mỗi mã dùng một lần. Lưu riêng khỏi điện thoại.\r\n\r\n"+string.Join("\r\n",codes) };
        var saved=new CheckBox { Text="Tôi đã lưu các mã khôi phục ở nơi an toàn",Dock=DockStyle.Top,Height=40 };
        var done=new Button { Text="Hoàn tất",Dock=DockStyle.Bottom,Height=44,Enabled=false };
        var save=new Button { Text="Lưu vào tệp…",Dock=DockStyle.Bottom,Height=44 };
        saved.CheckedChanged+=(_,_)=>done.Enabled=saved.Checked;
        done.Click+=(_,_)=>form.Close();
        save.Click+=(_,_)=>
        {
            using var dialog=new SaveFileDialog { Filter="Text files|*.txt",FileName="hospital-recovery-codes.txt" };
            if(dialog.ShowDialog(form)==DialogResult.OK)
            {
                try { File.WriteAllLines(dialog.FileName,codes);saved.Checked=true; }
                catch(IOException) { MessageBox.Show(form,"Không thể lưu tệp. Chọn vị trí khác."); }
                catch(UnauthorizedAccessException) { MessageBox.Show(form,"Không có quyền ghi vào vị trí này."); }
            }
        };
        var bottom=new Panel {Dock=DockStyle.Bottom,Height=132};bottom.Controls.Add(saved);bottom.Controls.Add(save);bottom.Controls.Add(done);
        form.Controls.Add(text);form.Controls.Add(bottom);form.ShowDialog(this);text.Clear();
    }
    // Mo hop thoai xac thuc dang modal va ep dang nhap lai neu vua hoan tat thiet lap lan dau.
    public static OperationResult Complete(IWin32Window owner,IAuthenticatorAuthService service,OperationResult start)
    {
        using var form=new AuthenticatorForm(service,start);
        if(form.ShowDialog(owner)!=DialogResult.OK||form.Result is null)return new(false,"Đã hủy xác thực.");
        if(start.OtpPurpose=="totp-setup-required"&&form.Result.Success)return new(false,"Đã liên kết ứng dụng xác thực. Hãy đăng nhập lại bằng mã mới.");
        return form.Result;
    }
}
