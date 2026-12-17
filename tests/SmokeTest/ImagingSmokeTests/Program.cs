using System.Diagnostics;
using System.Net;
using HospitalUsers.Forms;
using HospitalUsers.Models;
using HospitalUsers.Security;
using HospitalUsers.Services;
using Hospital.Imaging;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;

internal static class Program
{
    /// <summary>Khởi chạy WinForms và API giả lập chỉ trên loopback.</summary>
    [STAThread]
    private static int Main(string[] args)
    {
        if (args is ["--audit-support"])
            return AuditSupportChecks.Run().GetAwaiter().GetResult();
        string tool = Path.GetFullPath(args.Single());
        Environment.SetEnvironmentVariable("HOSPITAL_ABE_TOOL", tool);
        using var fixture = ImagingFixture.Create(tool).GetAwaiter().GetResult();
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);

        var builder = WebApplication.CreateBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.UseKestrel(options => options.Listen(IPAddress.Loopback, 0));
        var app = builder.Build();
        app.Run(fixture.Reply);
        app.StartAsync().GetAwaiter().GetResult();
        try
        {
            using var api = new HospitalApiClient(app.Urls.Single());
            using var host = new Form { Opacity = 0, ShowInTaskbar = false };
            int result = 1;
            host.Shown += async (_, _) =>
            {
                try
                {
                    await Run(host, api, fixture);
                    result = 0;
                }
                catch (Exception ex) { Console.Error.WriteLine($"FAIL: {ex.Message}"); }
                finally { host.Close(); }
            };
            Application.Run(host);
            return result;
        }
        finally { app.DisposeAsync().AsTask().GetAwaiter().GetResult(); }
    }

    /// <summary>Đăng nhập thử, kiểm tra quyền thấy nút và mở cửa sổ thật.</summary>
    /// <param name="host">Cửa sổ kiểm thử chạy vòng lặp WinForms.</param>
    /// <param name="api">Máy khách gọi API giả lập qua loopback.</param>
    /// <param name="fixture">Trạng thái và dữ liệu tổng hợp của API giả lập.</param>
    private static async Task Run(Form host, HospitalApiClient api, ImagingFixture fixture)
    {
        var login = await api.LoginAsync("BV-DM900", "Synthetic!Test2026");
        Check(login.Success && login.User is not null, "Imaging fixture opens a hospital session");
        var doctor = login.User!;

        using var nurse = new MainForm(doctor with { ApprovedRole = "Nurse" }, authService: api) { Opacity = 0 };
        nurse.Show(host);
        Check(!Find<Button>(nurse, "btnImagingStudies").Visible, "Nurse cannot open the imaging viewer");
        nurse.Close();

        using var main = new MainForm(doctor, authService: api) { Opacity = 0 };
        main.Show(host);
        var open = Find<Button>(main, "btnImagingStudies");
        Check(open.Visible, "Approved API doctor can open the imaging viewer");

        bool seen = false;
        using var locateViewer = new System.Windows.Forms.Timer { Interval = 20 };
        locateViewer.Tick += (_, _) =>
        {
            var viewer = Application.OpenForms.Cast<Form>().FirstOrDefault(form => form.Name == "ImagingStudiesForm");
            if (viewer is null) return;
            locateViewer.Stop();
            seen = true;
            viewer.Close();
        };
        locateViewer.Start();
        open.PerformClick();
        locateViewer.Stop();
        Check(seen, "Main form opened the imaging viewer");
        using var protectedViewer = new ImagingStudiesForm(api, _ => fixture.SelectedKey) { Opacity = 0 };
        protectedViewer.Show(host);
        await RunViewer(protectedViewer, fixture);
        Check(fixture.InvalidBearerRequests == 0, "Imaging requests used the existing hospital bearer");
    }

    /// <summary>Kiểm tra các trạng thái tải, mở ảnh, thử lại và từ chối.</summary>
    /// <param name="viewer">Cửa sổ hình ảnh mở qua nút trên trang chủ.</param>
    /// <param name="fixture">Máy chủ giả lập có thể thay đổi trạng thái phản hồi ảnh.</param>
    private static async Task RunViewer(Form viewer, ImagingFixture fixture)
    {
        var patients = Find<ComboBox>(viewer, "cboImagingPatients");
        var studies = Find<ListBox>(viewer, "lstImagingStudies");
        var preview = Find<PictureBox>(viewer, "picImagingPreview");
        var open = Find<Button>(viewer, "btnOpenImage");
        var reload = Find<Button>(viewer, "btnReloadPatients");

        await Until(() => patients.Items.Count == 2, "assigned patients");
        Check(studies.Items.Count == 0 && preview.Image is null, "Patient load starts without a study or preview");
        patients.SelectedIndex = 0;
        await Until(() => studies.Items.Count == 2, "selected patient's studies");
        Check(studies.GetItemText(studies.Items[0])?.Contains("20/11/2026", StringComparison.Ordinal) == true &&
              studies.GetItemText(studies.Items[1])?.Contains("20/11/2026", StringComparison.Ordinal) == true,
            "Study dates keep their source calendar day across time zones");
        studies.SelectedIndex = 1;
        Check(!open.Enabled, "Study without an image cannot request a preview");
        studies.SelectedIndex = 0;
        Check(open.Enabled && fixture.ImageRequests == 0, "A study selection does not fetch encrypted pixels automatically");

        fixture.SelectedKey = fixture.WrongKey;
        open.PerformClick();
        await Until(() => open.Enabled, "wrong CP-ABE key");
        Check(preview.Image is null, "The wrong CP-ABE key does not render an image");
        fixture.SelectedKey = fixture.DoctorKey;
        open.PerformClick();
        await Until(() => preview.Image is not null, "decrypted DICOM preview");
        var first = preview.Image!;
        Check(first.Width == 128 && first.Height == 128, "Preview decrypts and renders actual DICOM in memory");

        fixture.ImageStatus = 503;
        open.PerformClick();
        await Until(() => open.Enabled, "image retry");
        Check(studies.Items.Count == 2 && preview.Image is null, "503 clears preview and preserves study metadata");
        fixture.ImageStatus = 200;
        open.PerformClick();
        await Until(() => preview.Image is not null, "retry encrypted DICOM");
        Check(preview.Image is not null, "Retry restores the preview");

        // Chỉ thu hồi quyền đọc danh sách; giữ nguyên ảnh và không bấm nút trên form.
        int downloadsBeforeRevoke = fixture.ImageRequests;
        fixture.StudiesRevoked = true;
        await Until(() => studies.Items.Count == 0, "cleared study after 404");
        Check(preview.Image is null && !open.Enabled, "404 removes study metadata and preview");

        Check(fixture.ImageRequests == downloadsBeforeRevoke, "Idle revocation clears preview without downloading image again");
        fixture.StudiesRevoked = false;
        patients.SelectedIndex = 1;
        await Until(() => studies.Items.Count == 2, "second patient's studies");
        studies.SelectedIndex = 0;
        fixture.ImageStatus = 401;
        open.PerformClick();
        await Until(() => !reload.Enabled, "session expiration");
        Check(patients.Items.Count == 0 && studies.Items.Count == 0 && preview.Image is null,
            "401 clears all imaging data in the window");
    }

    /// <summary>Tìm điều khiển theo tên qua cây điều khiển thật.</summary>
    /// <typeparam name="T">Kiểu của điều khiển cần lấy.</typeparam>
    /// <param name="parent">Cửa sổ chứa điều khiển.</param>
    /// <param name="name">Tên ổn định của điều khiển trong giao diện.</param>
    private static T Find<T>(Control parent, string name) where T : Control =>
        parent.Controls.Find(name, searchAllChildren: true).OfType<T>().Single();

    /// <summary>Chờ điều kiện hữu hạn để không chặn vòng lặp giao diện.</summary>
    /// <param name="ready">Điều kiện cần đạt.</param>
    /// <param name="description">Tên trạng thái dùng khi hết hạn.</param>
    private static async Task Until(Func<bool> ready, string description)
    {
        var timeout = Stopwatch.StartNew();
        while (!ready())
        {
            if (timeout.Elapsed > TimeSpan.FromSeconds(6)) throw new TimeoutException(description);
            await Task.Delay(20);
        }
    }

    /// <summary>Báo kết quả của một kiểm tra.</summary>
    /// <param name="condition">Điều kiện đúng khi kiểm tra đạt.</param>
    /// <param name="description">Mô tả kết quả không chứa dữ liệu thật.</param>
    private static void Check(bool condition, string description)
    {
        if (!condition) throw new InvalidOperationException(description);
        Console.WriteLine($"PASS: {description}");
    }
}

/// <summary>Trả dữ liệu tổng hợp và trạng thái HTTP cho trình xem qua loopback.</summary>
internal sealed class ImagingFixture(DirectoryInfo work, ClinicalEnvelope envelope, string uid) : IDisposable
{
    private const string Token = "synthetic-imaging-session";
    private static readonly UserProfile Doctor = new(1, "BV-DM900", "Synthetic Doctor", "doctor@example.invalid",
        null, "Doctor", null, true, DateTime.UtcNow, null, false, "APPROVED", "Doctor");
    private const string RecordId = "50ed1edc4d63473db6855b06424c6027";
    internal string DoctorKey => Path.Combine(work.FullName, "doctor.key");
    internal string WrongKey => Path.Combine(work.FullName, "wrong.key");
    internal string? SelectedKey { get; set; }
    private int imageRequests;
    private int invalidBearerRequests;
    internal volatile bool StudiesRevoked;
    internal volatile int ImageStatus = 200;
    internal int ImageRequests => Volatile.Read(ref imageRequests);
    internal int InvalidBearerRequests => Volatile.Read(ref invalidBearerRequests);

    /// <summary>Trả lời luồng xác thực và các yêu cầu hình ảnh với dữ liệu giả lập.</summary>
    /// <param name="context">Yêu cầu và phản hồi HTTP từ máy khách thử.</param>
    internal async Task Reply(HttpContext context)
    {
        var path = context.Request.Path.Value;
        var response = context.Response;
        if (path == "/api/auth/login")
        {
            await response.WriteAsJsonAsync(new ApiResult(true, "Fixture", User: Doctor, AccessToken: Token));
            return;
        }
        if (context.Request.Headers.Authorization != $"Bearer {Token}")
        {
            Interlocked.Increment(ref invalidBearerRequests);
            response.StatusCode = 401;
            return;
        }
        switch (path)
        {
            case "/api/imaging/patients":
                await response.WriteAsJsonAsync(new
                {
                    patients = new[]
                    {
                        new { patientId = "DEMO-P1", displayName = "Synthetic One" },
                        new { patientId = "DEMO-P2", displayName = "Synthetic Two" }
                    }
                });
                break;
            case "/api/imaging/patients/DEMO-P1/studies":
            case "/api/imaging/patients/DEMO-P2/studies":
                if (StudiesRevoked) { response.StatusCode = 404; break; }
                await response.WriteAsJsonAsync(new
                {
                    studies = new[]
                    {
                        new { studyId = "s1", recordId = Guid.ParseExact(RecordId, "N"), date = "2026-11-20T00:30:00+14:00", modalities = new[] { "CT" }, imageId = (string?)uid },
                        new { studyId = "s2", recordId = Guid.Empty, date = "2026-11-20T23:30:00-12:00", modalities = new[] { "MR" }, imageId = (string?)null }
                    }
                });
                break;
            case var value when value == $"/api/imaging/patients/DEMO-P1/studies/{RecordId}/images/{uid}" ||
                value == $"/api/imaging/patients/DEMO-P2/studies/{RecordId}/images/{uid}":
                Interlocked.Increment(ref imageRequests);
                response.StatusCode = ImageStatus;
                if (response.StatusCode == 200)
                {
                    await response.WriteAsJsonAsync(envelope);
                }
                break;
            default:
                response.StatusCode = 404;
                break;
        }
    }

    internal static async Task<ImagingFixture> Create(string tool)
    {
        var work = Directory.CreateTempSubdirectory("hospital-imaging-ui-");
        try
        {
            var scope = Guid.NewGuid();
            string publicKey = Path.Combine(work.FullName, "public.key");
            string master = Path.Combine(work.FullName, "master.key");
            await RunTool("setup", publicKey, master);
            await RunTool("issue-doctor", master, Path.Combine(work.FullName, "doctor.key"), $"imaging:{scope:N}");
            await RunTool("issue-doctor", master, Path.Combine(work.FullName, "wrong.key"), $"imaging:{Guid.NewGuid():N}");
            var fixture = DicomFixture.Parse(await DicomFixture.Create("DEMO-P1"), "DEMO-P1");
            var envelope = await new ClinicalCryptography(tool).SealAsync(publicKey, Guid.NewGuid(), scope, "Dicom",
                fixture.Bytes, CancellationToken.None);
            return new(work, envelope, fixture.Uids.SopInstanceUid);
        }
        catch
        {
            Delete(work);
            throw;
        }

        async Task RunTool(params string[] args)
        {
            var start = new ProcessStartInfo(tool) { UseShellExecute = false, CreateNoWindow = true };
            foreach (string arg in args) start.ArgumentList.Add(arg);
            using var process = Process.Start(start) ?? throw new InvalidOperationException("CP-ABE tool failed to start.");
            await process.WaitForExitAsync();
            if (process.ExitCode != 0) throw new InvalidOperationException("CP-ABE tool failed.");
        }
    }

    public void Dispose() => Delete(work);

    private static void Delete(DirectoryInfo directory)
    {
        foreach (var file in directory.EnumerateFiles()) file.Delete();
        directory.Delete();
    }
}
