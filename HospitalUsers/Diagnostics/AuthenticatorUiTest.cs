// Chup bon trang thai man hinh xac thuc bang du lieu gia.
// Khong gui yeu cau mang va khong dung khoa hay ma khoi phuc cua nguoi that.
using HospitalUsers.Forms;
using HospitalUsers.Models;
using HospitalUsers.Services;

namespace HospitalUsers.Diagnostics;

// Lop kiem thu giao dien Authenticator bang du lieu gia lap
internal static class AuthenticatorUiTest
{
    // Render 4 trang thai man hinh Authenticator va chup anh PNG khong goi mang
    public static void Run(string output)
    {
        Directory.CreateDirectory(output);
        using var service=new HospitalApiClient("http://127.0.0.1:1");
        foreach(string purpose in new[]{"totp-setup-required","totp-enrollment","totp-login","totp-recovery"})
        {
            // Public synthetic fixture only; never use real enrollment material in captures.
            bool enrollment=purpose=="totp-enrollment";
            const string fixture="JBSWY3DPEHPK3PXPJBSWY3DPEHPK3PXP";
            var challenge=new OperationResult(false,enrollment?"Quét QR và nhập mã 6 chữ số để liên kết tài khoản.":"Xác thực bằng ứng dụng hoặc mã khôi phục đã lưu.",
                ChallengeId:new string('A',64),OtpPurpose:purpose,AuthenticatorSecret:enrollment?fixture:null,
                AuthenticatorUri:enrollment?$"otpauth://totp/Hospital%3ABV-DEMO?secret={fixture}&issuer=Hospital&algorithm=SHA1&digits=6&period=30":null);
            using var form=new AuthenticatorForm(service,challenge);
            form.Show();Application.DoEvents();
            using var bitmap=new Bitmap(form.Width,form.Height);
            form.DrawToBitmap(bitmap,new Rectangle(0,0,form.Width,form.Height));
            bitmap.Save(Path.Combine(output,purpose+".png"));form.Close();
        }
        File.WriteAllText(Path.Combine(output,"result.txt"),"Rendered four authenticator states with synthetic fixture data; no network requests made.");
    }
}
