// Thu bam phim, chuyen man hinh va xu ly mat ket noi SQL.
// Chi dung voi database thu rieng; script co dung va mo lai container thu.
using System.Reflection;
using System.Runtime.InteropServices;
using HospitalUsers.Data;
using HospitalUsers.Forms;
using HospitalUsers.Services;

namespace HospitalUsers.Diagnostics;

// Kiem thu tuong tac ban phim (Tab/Enter/Escape), chuyen form va mat ket noi SQL
internal static partial class UiWorkflowTest
{
    // Khoi chay form an thuc thi kich ban UI va ghi ui-test.txt
    internal static void Run(string output)
    {
        Directory.CreateDirectory(output);
        using var host = new Form { ShowInTaskbar = false, Opacity = 0 };
        host.Shown += async (_, _) =>
        {
            var log = new List<string> { "UTC: " + DateTimeOffset.UtcNow.ToString("O"), "WinForms dialog-key dispatch and real controls; isolated SQL database." };
            try { await Execute(output, log); }
            catch (Exception ex) { log.Add("FAIL: " + ex.Message); Environment.ExitCode = 1; }
            finally { File.WriteAllLines(Path.Combine(output, "ui-test.txt"), log); host.Close(); }
        };
        Application.Run(host);
    }
    private sealed class DashboardReader : IAdminLogReader, IPatientAssistantAuditReader, ISessionAuditReader
    {
        public Guid Id { get; } = Guid.NewGuid();
        public Task<Models.SessionAuditEntry[]> GetSessionAuditAsync() =>
            Task.FromResult(new[] { new Models.SessionAuditEntry(Guid.NewGuid(), DateTimeOffset.UnixEpoch, true, true),
                new Models.SessionAuditEntry(Guid.NewGuid(), DateTimeOffset.UnixEpoch.AddSeconds(1), false, false) });

        public Guid? Inspected { get; private set; }

        public Task<IReadOnlyList<Models.AdminSystemLogEntry>> GetLogsAsync(Models.User admin,
            string? keyword = null, string? severity = null, string? status = null) =>
            Task.FromResult<IReadOnlyList<Models.AdminSystemLogEntry>>(
                [new("account", DateTimeOffset.UtcNow, "TEST", "Test", "Admin", "Login",
                    "INFO", "SUCCESS", null, "/login", "", "{}", "")]);

        public Task<Models.AdminSystemLogEntry?> GetLogByIdAsync(Models.User admin, string logId) =>
            throw new InvalidOperationException("Unexpected account lookup.");

        public Task<Models.PatientAssistantAdminAuditResponse> GetPatientAssistantAuditAsync(
            Models.User admin, Guid? requestId = null)
        {
            Inspected = requestId;
            var decision = new Models.PatientAssistantAdminAuditEvent(Guid.NewGuid(), Id, DateTimeOffset.UtcNow,
                "decision", Guid.NewGuid(), "guard", "emergency", "allow", "emergency",
                "emergency_escalated", null, null, false, null);
            var outcome = decision with { EventId = Guid.NewGuid(), EventType = "outcome",
                Stage = "response", PolicyDecision = null, HttpStatus = 200 };
            return Task.FromResult(new Models.PatientAssistantAdminAuditResponse("memory",
                [new(Id, outcome.RecordedAtUtc, decision.ResourceId, decision.PromptTopicClass,
                    decision.GuardVerdict, 200, null, true, false, null, "CRITICAL", "SUCCESS", decision, outcome)]));
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WindowRect(Rectangle bounds)
    {
        public int Left = bounds.Left, Top = bounds.Top, Right = bounds.Right, Bottom = bounds.Bottom;
    }

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern nint SendMessageW(nint window, uint message, nuint wParam, ref WindowRect lParam);

    private static void CheckAssistantDashboard(Models.User admin)
    {
        var reader = new DashboardReader();
        using var form = new AdminDashboardForm(admin, logService: reader) { ShowInTaskbar = false, Opacity = 0 };
        form.Show();
        Application.DoEvents();
        var grid = C<DataGridView>(form, "grdLogs");
        var source = C<ComboBox>(form, "cboNguonLog");
        var filters = C<TableLayoutPanel>(form, "tblLogFilters");
        var info = C<TableLayoutPanel>(form, "tblAdminInfo");
        var summary = C<Label>(form, "lblLogSummary");
        var body = C<Panel>(form, "pnlBody");
        int originalDpi = form.DeviceDpi;
        CheckWidths(originalDpi);
        Rectangle originalBounds = form.Bounds;
        int targetDpi = originalDpi == 120 ? 96 : 120;
        try
        {
            var scaledSize = Size.Round(originalBounds.Size * ((float)targetDpi / originalDpi));
            ChangeDpi(targetDpi, new Rectangle(originalBounds.Location, scaledSize));
            CheckWidths(targetDpi);
        }
        finally
        {
            ChangeDpi(originalDpi, originalBounds);
        }
        CheckWidths(originalDpi);

        void ChangeDpi(int dpi, Rectangle bounds)
        {
            // Synthetic top-level transition only. Send synchronously so the suggested RECT stays valid.
            const uint WM_DPICHANGED = 0x02E0;
            var suggested = new WindowRect(bounds);
            SendMessageW(form.Handle, WM_DPICHANGED, (nuint)(dpi | (dpi << 16)), ref suggested);
            Application.DoEvents();
            AssertDpi(dpi);
        }

        void AssertDpi(int expected)
        {
            if (form.DeviceDpi != expected)
                throw new InvalidOperationException($"Expected dashboard DPI {expected}, got {form.DeviceDpi}.");
        }

        void CheckWidths(int dpi)
        {
            // Cap wide test widths to the available working area so CI runners
            // with small screens don't fail on Windows window size clamping.
            int maxWidth = Math.Min(1260, (int)(Screen.FromControl(form).WorkingArea.Width / (dpi / 96f) * 0.90));
            foreach (int width in new[] { maxWidth, 760, 800, 799, maxWidth })
                CheckLayout(width, dpi, maxWidth);
        }

        void CheckLayout(int width, int dpi, int maxWidth)
        {
            // Set the form size (best effort — OS may clamp to working area).
            // We verify layout at the ACTUAL achieved size, not the requested size,
            // because window frame calculations vary across DPI transitions and
            // CI runner screen sizes differ from dev machines.
            var working = Screen.FromControl(form).WorkingArea;
            int maxHeight = (int)(working.Height / (dpi / 96f) * 0.90);
            int testHeight = Math.Min(740, maxHeight);
            Size requested = form.LogicalToDeviceUnits(new Size(width, testHeight));
            form.Size = requested + (form.Size - form.ClientSize);
            Application.DoEvents();
            AssertDpi(dpi);

            // Use ACTUAL client size for all layout assertions.
            Size actual = form.ClientSize;
            string size = $"requested {width}, actual {actual.Width}x{actual.Height} at {form.DeviceDpi} DPI";
            bool narrow = actual.Width < form.LogicalToDeviceUnits(800);

            // Verify responsive layout matches the actual width category.
            if (info.ColumnCount != (narrow ? 1 : 3))
                throw new InvalidOperationException($"Expected {(narrow ? 1 : 3)} info columns for {(narrow ? "narrow" : "wide")} layout, got {info.ColumnCount} ({size}).");

            if (narrow && filters.RowCount < 2)
                throw new InvalidOperationException($"Expected 2+ filter rows in narrow layout, got {filters.RowCount} ({size}).");

            // Single-row filters only at very wide widths (1200+).
            if (!narrow && actual.Width >= form.LogicalToDeviceUnits(1200) && filters.RowCount != 1)
                throw new InvalidOperationException($"Expected 1 filter row at wide width, got {filters.RowCount} ({size}).");

            var controls = filters.Controls.Cast<Control>().ToArray();
            if (!filters.Parent!.ClientRectangle.Contains(filters.Bounds) ||
                controls.Length != 5 || controls.Any(c => !c.Visible || c.Width <= 0 || c.Height <= 0 ||
                !filters.ClientRectangle.Contains(c.Bounds) ||
                controls.Any(other => c != other && c.Bounds.IntersectsWith(other.Bounds))))
                throw new InvalidOperationException($"Dashboard filters overlap or clip ({size}).");

            if (!summary.Visible || string.IsNullOrWhiteSpace(summary.Text) ||
                summary.Width <= 0 || summary.Height < summary.Font.Height ||
                !grid.Visible || grid.Width <= 0 || grid.Height < grid.ColumnHeadersHeight + grid.RowTemplate.Height ||
                !body.ClientRectangle.Contains(summary.Bounds) || !body.ClientRectangle.Contains(grid.Bounds) ||
                summary.Bottom > grid.Top)
                throw new InvalidOperationException($"Dashboard summary or grid obscured ({size}, summary {summary.Bounds}, grid {grid.Bounds}).");
        }
        void Expect(int count)
        {
            if (grid.Rows.Count != count)
                throw new InvalidOperationException($"Expected {count} logs, got {grid.Rows.Count}.");
        }
        Expect(4);
        source.SelectedIndex = 1;
        Expect(3);
        if (grid.Rows[1].Cells[3].Value?.ToString() != "Đăng xuất" ||
            grid.Rows[2].Cells[3].Value?.ToString() != "Đăng nhập")
            throw new InvalidOperationException("Session actions not displayed.");
        if (grid.Rows[0].Tag is not Models.AdminSystemLogEntry { LogId: "account" })
            throw new InvalidOperationException("Account filter failed.");
        source.SelectedIndex = 2;
        Expect(1);
        C<ComboBox>(form, "cboLocMucDo").SelectedIndex = 1;
        Expect(0);
        C<ComboBox>(form, "cboLocMucDo").SelectedIndex = 3;
        Expect(1);
        C<ComboBox>(form, "cboLocTrangThai").SelectedIndex = 3;
        Expect(0);
        C<ComboBox>(form, "cboLocTrangThai").SelectedIndex = 1;
        Expect(1);
        var style = grid.Rows[0].DefaultCellStyle;
        if (style.Font?.Bold != true || style.ForeColor.R <= style.ForeColor.G ||
            !C<Label>(form, "lblLogSummary").Text.Contains("memory"))
            throw new InvalidOperationException("Critical assistant styling or memory warning missing.");
        grid.CurrentCell = grid.Rows[0].Cells[0];
        grid.Rows[0].Selected = true;
        string? payload = null;
        form.BeginInvoke(() =>
        {
            using var detail = Application.OpenForms.OfType<LogDetailForm>().SingleOrDefault();
            if (detail is null) return;
            if (C<Label>(detail, "lblVal7").Text == reader.Id.ToString("D") &&
                C<Label>(detail, "lblVal5").Text == "200" &&
                C<Label>(detail, "lblVal1").Text == "Hướng dẫn cấp cứu")
                payload = C<TextBoxBase>(detail, "txtPayload").Text;
            detail.Close();
        });
        C<Button>(form, "btnKiemTraLog").PerformClick();
        if (reader.Inspected != reader.Id || payload is null)
            throw new InvalidOperationException("Assistant detail routing failed.");
        if (!payload.Contains("Đầy đủ") || payload.Contains('{') || payload.Contains("JSON"))
            throw new InvalidOperationException("Unexpected audit detail format.");
        var sample = reader.GetPatientAssistantAuditAsync(admin).Result.Entries.Single();
        var routed = sample with { PromptTopicClass = "symptoms", GuardVerdict = "allowed",
            Outcome = sample.Outcome! with { RouteKind = "department", DepartmentCode = "DA_LIEU", ElapsedMs = 42 } };
        var mapped = AdminDashboardForm.MapAssistantLog("memory", routed);
        if (!mapped.Action.Contains("Da liễu") || !mapped.Action.StartsWith("Gợi ý"))
            throw new InvalidOperationException("Department missing from action.");
        using var routeDetail = new LogDetailForm(mapped, AssistantLogDisplay.From(routed), false);
        if (C<Label>(routeDetail, "lblVal6").Text != "42 ms" ||
            !C<Label>(routeDetail, "lblVal2").Text.Contains("Da liễu"))
            throw new InvalidOperationException("Missing elapsed time or department.");
    }

    internal static void CheckDashboardLogs()
    {
        var admin = new Models.User(1, "TEST", "Test administrator", "", null, null, null,
            true, DateTime.UtcNow, null, "", "", IsAdmin: true);
        Task.Run(() => PreviewLogChecks.Run(admin)).GetAwaiter().GetResult();
        using var live = new AdminDashboardForm(admin) { ShowInTaskbar = false, Opacity = 0 };
        live.Show();
        Application.DoEvents();
        if (C<DataGridView>(live, "grdLogs").Rows.Count != 0 || C<Button>(live, "btnLamMoiLog").Enabled)
            throw new InvalidOperationException("A dashboard without a server log source must show logs as unavailable.");

        var logs = new SimulatedAdminLogService();
        logs.RecordActionAsync(admin, "Test failure", "INFO", "failed", "/preview", "", "{}", "")
            .GetAwaiter().GetResult();
        logs.RecordActionAsync(admin, "Test critical success", "CRITICAL", "SUCCESS", "/preview", "", "{}", "")
            .GetAwaiter().GetResult();
        using var preview = new AdminDashboardForm(admin, logService: logs)
            { ShowInTaskbar = false, Opacity = 0 };
        preview.Show();
        Application.DoEvents();
        var logRows = C<DataGridView>(preview, "grdLogs").Rows;
        if (logRows.Count == 0)
            throw new InvalidOperationException("Explicit preview mode should display its sample activity.");
        var failedRow = logRows.Cast<DataGridViewRow>().Single(row => row.Tag is Models.AdminSystemLogEntry { Status: "failed" });
        if (failedRow.Cells["colStatus"].Style.Font?.Bold != true)
            throw new InvalidOperationException("Log status highlighting must be case-insensitive.");
        var criticalRow = logRows.Cast<DataGridViewRow>().Single(row =>
            row.Tag is Models.AdminSystemLogEntry { Action: "Test critical success" });
        if (criticalRow.Cells["colStatus"].Style.ForeColor != criticalRow.DefaultCellStyle.ForeColor)
            throw new InvalidOperationException("A critical entry's status should use the row's warning color.");
        if (LogDetailForm.FormatSeverity(null) != "Chưa ghi nhận" || LogDetailForm.FormatStatus(null) != "Chưa ghi nhận")
            throw new InvalidOperationException("Log details must label missing severity and status values.");

        CheckAssistantDashboard(admin);

        var delayed = new PreviewLogChecks.DelayedLogService();
        using var refreshing = new AdminDashboardForm(admin, logService: delayed)
            { ShowInTaskbar = false, Opacity = 0 };
        refreshing.Show();
        Application.DoEvents();
        refreshing.LoadLogsAsync().GetAwaiter().GetResult();
        if (delayed.Loads != 1 || C<Button>(refreshing, "btnLamMoiLog").Enabled)
            throw new InvalidOperationException("A pending log refresh should finish before a queued refresh starts.");
        delayed.FirstLoad.SetException(new HttpRequestException("Test log load failure"));
        Application.DoEvents();
        if (delayed.Loads != 2 || !C<Button>(refreshing, "btnLamMoiLog").Enabled)
            throw new InvalidOperationException("A queued log refresh should run after a failed load.");

        using var accounts = new AccountManagementForm(admin, new SimulatedUserManagementService())
            { ShowInTaskbar = false, Opacity = 0 };
        accounts.Show();
        Application.DoEvents();
        var grid = C<DataGridView>(accounts, "grdAccounts");
        var blockedRow = grid.Rows.Cast<DataGridViewRow>().First(row => row.Tag is Models.ManagedAccountSummary { Status: "BLOCKED" });
        grid.CurrentCell = blockedRow.Cells[0];
        blockedRow.Selected = true;
        var toggle = C<Button>(accounts, "btnChanBoChan");
        if (!toggle.Enabled || toggle.BackColor != Color.FromArgb(24, 114, 76))
            throw new InvalidOperationException("A blocked selection should show the unblock action.");
        grid.ClearSelection();
        if (toggle.Enabled || toggle.BackColor != Color.FromArgb(0, 108, 239))
            throw new InvalidOperationException("Clearing account selection must reset and disable the block action.");
        CheckDepartmentWorkflows(admin);
    }

    // Helpers tim control theo ten, mo phong phim tat dialog, cho trang thai va chup anh
    private static T C<T>(Control form, string name) where T : Control => form.Controls.Find(name, true).SingleOrDefault() as T ?? throw new InvalidOperationException("Missing control " + name + "; disposed=" + form.IsDisposed);
    private static void Key(Form form, Keys key) => typeof(Form).GetMethod("ProcessDialogKey", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(form, [key]);
    private static async Task Until(Func<bool> ready)
    {
        var end = DateTime.UtcNow.AddSeconds(20);
        while (!ready()) { if (DateTime.UtcNow > end) throw new TimeoutException("UI state did not arrive."); await Task.Delay(50); }
    }
    private static void Capture(Form form, string path)
    {
        form.Refresh(); using var bitmap = new Bitmap(form.Width, form.Height);
        form.DrawToBitmap(bitmap, new Rectangle(0, 0, form.Width, form.Height)); bitmap.Save(path);
    }
    // Kiem tra thu tu Tab/Enter tren RegisterForm, LoginForm, MainForm va tinh huong dung SQL container
    private static async Task Execute(string output, List<string> log)
    {
        void Check(bool ok, string name) { if (!ok) throw new InvalidOperationException(name); log.Add("PASS: " + name); }
        var repo = new UserRepository(() => Environment.GetEnvironmentVariable("HOSPITAL_DB_CONNECTION") ?? "");
        // v0.9.0 - Su dung TestAuthService (IAuthService seam) cho kiem thu UI
        var auth = new TestAuthService(repo);
        string id = "BV-U" + Guid.NewGuid().ToString("N")[..6].ToUpperInvariant();
        string password = "Verify!" + Guid.NewGuid().ToString("N") + "Az";
        void Fill(RegisterForm form)
        {
            C<TextBox>(form,"txtHoTen").Text="Kiểm Thử Giao Diện";
            C<TextBox>(form,"txtMaNhanVien").Text=id;
            C<TextBox>(form,"txtEmail").Text=id.ToLowerInvariant()+"@hospitalX.vn";
            C<TextBox>(form,"txtSoDienThoai").Text="0912345678";
            C<ComboBox>(form,"cboKhoaPhong").SelectedIndex=1;
            C<ComboBox>(form,"cboVaiTro").SelectedIndex=2;
            C<TextBox>(form,"txtMatKhau").Text=password;
            C<TextBox>(form,"txtXacNhanMatKhau").Text=password;
            C<CheckBox>(form,"chkDongYBaoMat").Checked=true;
        }
        using (var form = new RegisterForm(auth))
        {
            form.Show(); form.Activate(); await Task.Delay(150); Fill(form);
            string[] order=["txtHoTen","txtMaNhanVien","txtEmail","txtSoDienThoai","cboKhoaPhong","cboVaiTro","txtMatKhau","txtXacNhanMatKhau","chkDongYBaoMat","lnkThoaThuan","btnDangKy","btnHuy"];
            C<Control>(form,order[0]).Focus();
            for(int i=1;i<order.Length;i++) { Key(form,Keys.Tab); Check(C<Control>(form,order[i]).Focused,"Register Tab reaches " + order[i] + " (active=" + form.ActiveControl?.Name + ")"); }
            C<TextBox>(form,"txtXacNhanMatKhau").Text="mismatch";
            form.ActiveControl=C<TextBox>(form,"txtXacNhanMatKhau"); await Task.Delay(100); Key(form,Keys.Enter);
            await Until(()=>C<Button>(form,"btnDangKy").Enabled);
            await Task.Delay(100);
            log.Add("BT03 active="+form.ActiveControl?.Name+"; confirmationError="+C<Label>(form,"lblErrorConfirmation").Text+"; status="+C<Label>(form,"lblThongBao").Text);
            Check(C<TextBox>(form,"txtXacNhanMatKhau").Focused && C<Label>(form,"lblErrorConfirmation").Text.Length>0 && await repo.FindAsync(id) is null,"BT03 Enter rejects mismatch, focuses confirmation and creates no SQL row");
            Capture(form,Path.Combine(output,"ui-mismatch.png"));
            Fill(form); C<TextBox>(form,"txtHoTen").Text=""; form.ActiveControl=C<TextBox>(form,"txtXacNhanMatKhau"); await Task.Delay(100); Key(form,Keys.Enter);
            await Until(()=>C<Button>(form,"btnDangKy").Enabled);
            Check(C<TextBox>(form,"txtHoTen").Focused && C<Label>(form,"lblErrorFullName").Text.Length>0 && await repo.FindAsync(id) is null,"BT04 Enter rejects missing name, focuses name and creates no SQL row");
            Capture(form,Path.Combine(output,"ui-required.png")); form.Close();
        }
        using var login = new LoginForm(auth); login.Show(); login.Activate(); await Task.Delay(150);
        string[] loginOrder=["txtTenDangNhap","txtMatKhau","chkHienMatKhau","btnQuenMatKhau","btnDangNhap","btnDangKy","btnThoat"];
        C<Control>(login,loginOrder[0]).Focus();
        for(int i=1;i<loginOrder.Length;i++) { Key(login,Keys.Tab); Check(C<Control>(login,loginOrder[i]).Focused,"Login Tab reaches " + loginOrder[i]); }
        Exception? timerError=null; bool registerSeen=false;
        using var timer = new System.Windows.Forms.Timer { Interval=100 };
        timer.Tick += (_,_) =>
        {
            var form=Application.OpenForms.OfType<RegisterForm>().FirstOrDefault();
            if(form is null) return; timer.Stop();
            try { registerSeen=true; Fill(form); C<TextBox>(form,"txtXacNhanMatKhau").Focus(); Key(form,Keys.Enter); }
            catch(Exception ex) { timerError=ex; form.Close(); }
        };
        timer.Start();
        C<Button>(login,"btnDangKy").PerformClick();
        if(timerError is not null) throw timerError;
        Check(registerSeen && login.Visible && C<TextBox>(login,"txtTenDangNhap").Text==id && await repo.FindAsync(id) is not null,"BT01 Login to Register to Login via Enter creates SQL account and prefills identifier");
        bool mainSeen=false, logoutSeen=false;
        using var mainTimer = new System.Windows.Forms.Timer { Interval=100 };
        mainTimer.Tick += (_,_) =>
        {
            var main=Application.OpenForms.OfType<MainForm>().FirstOrDefault(); if(main is null) return; mainTimer.Stop();
            try
            {
                mainSeen=C<Label>(main,"lblGreeting").Text.Contains("Kiểm Thử Giao Diện");
                C<Button>(main,"btnDangXuat").Focus(); Key(main,Keys.Tab);
                Check(C<Button>(main,"btnDangXuat").Focused,"Main Tab cycles to logout for non-admin account");
                Capture(main,Path.Combine(output,"ui-main.png")); main.FormClosed += (_,_) => logoutSeen=true; Key(main,Keys.Enter);
            }
            catch(Exception ex) { timerError=ex; main.Close(); }
        };
        C<TextBox>(login,"txtMatKhau").Text=password; C<TextBox>(login,"txtMatKhau").Focus(); mainTimer.Start(); Key(login,Keys.Enter);
        await Until(()=>mainSeen && logoutSeen && login.Visible || timerError is not null);
        if(timerError is not null) throw timerError;
        Check(mainSeen && logoutSeen && C<TextBox>(login,"txtMatKhau").Text.Length==0,"BT05 Enter authenticates SQL account, opens Main, then Enter logs out to Login");
        using var cancelTimer=new System.Windows.Forms.Timer { Interval=100 };
        cancelTimer.Tick+=(_,_)=>{ var f=Application.OpenForms.OfType<RegisterForm>().FirstOrDefault(); if(f is null)return; cancelTimer.Stop(); Key(f,Keys.Escape); };
        cancelTimer.Start(); C<Button>(login,"btnDangKy").PerformClick();
        Check(login.Visible,"Register Escape returns to Login");
        log.Add("Synthetic fixture account: " + id); login.Close();
        try
        {
            Check((await auth.LoginAsync(id,password)).Success,"BT08 baseline login succeeds before stopping isolated SQL Server");
            await Fixture("printf stop > /home/khim/hospital-sql-test/control");
            await State("stopped");
            log.Add("UTC SQL stopped: " + DateTimeOffset.UtcNow.ToString("O"));
            using var failed=new LoginForm(auth); failed.Show();
            await failed.TestSubmitAsync(id,password);
            Check(failed.ReadyAfterFailure && failed.StatusText==AuthService.ConnectionError,"BT08 stopped SQL service: actual LoginForm reports connection error, clears password, re-enables login without crash");
            Capture(failed,Path.Combine(output,"sql-stopped.png")); failed.Close();
        }
        finally { await Fixture("printf start > /home/khim/hospital-sql-test/control"); }
        await State("ready");
        Check((await auth.LoginAsync(id,password)).Success,"BT08 recovery: same account authenticates after SQL service restarts");
        log.Add("UTC SQL recovered: " + DateTimeOffset.UtcNow.ToString("O"));
    }
    // Dieu khien stop/start container SQL co lap qua SSH cho bai test BT08
    private static async Task<string> Fixture(string command)
    {
        var start=new System.Diagnostics.ProcessStartInfo("ssh.exe") { UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true };
        foreach(var arg in new[]{"-n","-o","BatchMode=yes","-o","ConnectTimeout=10","-o","StrictHostKeyChecking=yes","-o","HostKeyAlias=192.168.1.42","khim@100.125.141.13",command}) start.ArgumentList.Add(arg);
        using var process=System.Diagnostics.Process.Start(start)!;
        var stdout=process.StandardOutput.ReadToEndAsync(); var stderr=process.StandardError.ReadToEndAsync();
        using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(30));
        try { await process.WaitForExitAsync(timeout.Token); }
        catch(OperationCanceledException) { process.Kill(true); throw new TimeoutException("SSH fixture control timed out."); }
        await stderr;
        if(process.ExitCode!=0) throw new InvalidOperationException("Isolated fixture control failed.");
        return (await stdout).Trim();
    }
    // Cho trang thai container SQL dat gia tri mong muon (ready/stopped)
    private static async Task State(string expected)
    {
        for(int i=0;i<60;i++) { if(await Fixture("cat /home/khim/hospital-sql-test/state")==expected)return; await Task.Delay(1000); }
        throw new TimeoutException("SQL fixture did not reach " + expected);
    }
}
