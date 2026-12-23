using HospitalUsers.Models;
using HospitalUsers.Services;
using HospitalUsers.UI;

namespace HospitalUsers.Forms;

internal sealed class ResetReviewForm : Form
{
    private readonly HospitalApiClient client;
    private readonly ListBox pending = new() { Dock = DockStyle.Fill, IntegralHeight = false, HorizontalScrollbar = true };
    private readonly Label status = new() { AutoSize = true, Dock = DockStyle.Top, Padding = new(0, 8, 0, 14) };
    private readonly HospitalButton refresh = new() { Text = "Làm mới", Width = 150, Height = 42 };
    private readonly HospitalButton approve = new() { Text = "Duyệt", Width = 150, Height = 42 };
    private readonly HospitalButton deny = new() { Text = "Từ chối", Width = 150, Height = 42, Variant = HospitalButtonVariant.Secondary };
    private bool busy;

    public ResetReviewForm(HospitalApiClient api)
    {
        client = api;
        Text = "Yêu cầu đặt lại mật khẩu nhân viên";
        Font = new Font("Segoe UI", 10);
        AutoScaleMode = AutoScaleMode.Dpi;
        StartPosition = FormStartPosition.CenterParent;
        MinimumSize = new Size(580, 320);
        ClientSize = new Size(840, 440);
        Padding = new Padding(18);
        var bar = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, Padding = new(0, 10, 0, 0) };
        bar.Controls.AddRange([refresh, deny, approve]);
        pending.AccessibleName = "Nhân viên đã xác minh email";
        pending.Format += (_, e) =>
        {
            if (e.ListItem is ResetReview item)
                e.Value = $"{item.StaffId}  •  {item.FullName}  •  Đã xác minh email {item.VerifiedAt.ToLocalTime():HH:mm:ss}  •  Hết hạn {item.ExpiresAt.ToLocalTime():HH:mm:ss}";
        };
        pending.FormattingEnabled = true;
        Controls.AddRange([pending, status, bar]);
        Shown += async (_, _) => await UpdateAsync();
        refresh.Click += async (_, _) => await UpdateAsync();
        approve.Click += async (_, _) => await UpdateAsync(true);
        deny.Click += async (_, _) => await UpdateAsync(false);
        pending.SelectedIndexChanged += (_, _) => Buttons();
        Buttons();
    }

    private void Buttons()
    {
        approve.Enabled = deny.Enabled = !busy && pending.SelectedItem is ResetReview;
        refresh.Enabled = !busy;
        pending.Enabled = !busy;
    }

    private async Task UpdateAsync(bool? decision = null)
    {
        if (busy) return;
        busy = true;
        Buttons();
        try
        {
            string feedback = "";
            if (decision is bool allow && pending.SelectedItem is ResetReview item)
            {
                var question = allow ? "Đã kiểm tra danh tính nhân viên và cho phép đặt lại mật khẩu?" : "Từ chối yêu cầu này?";
                if (MessageBox.Show(this, $"{item.StaffId} — {item.FullName}\n{question}", Text,
                    MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
                feedback = await client.ReviewResetAsync(item.Id, allow)
                    ? (allow ? "Đã duyệt. " : "Đã từ chối. ") : "Không thể xử lý yêu cầu. ";
                if (IsDisposed) return;
            }
            var rows = await client.PendingResetsAsync();
            if (IsDisposed) return;
            pending.Items.Clear();
            if (rows != null) pending.Items.AddRange(rows);
            status.Text = feedback + (rows == null ? "Không thể tải yêu cầu. Kiểm tra quyền quản lý tài khoản."
                : $"Đang chờ duyệt ({rows.Length}). Hãy xác minh danh tính qua kênh độc lập.");
        }
        finally { busy = false; if (!IsDisposed) Buttons(); }
    }
}
