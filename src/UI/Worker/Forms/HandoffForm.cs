using HospitalUsers.Models;
using HospitalUsers.Services;
using HospitalUsers.UI;

namespace HospitalUsers.Forms;

internal sealed class HandoffForm : Form
{
    private readonly HospitalApiClient api;
    private readonly string room;
    private readonly ListBox notes = new() { Dock = DockStyle.Fill };
    private readonly TextBox preview = new() { Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, Dock = DockStyle.Fill };
    private readonly TextBox patient = new() { Width = 170, MaxLength = 64, PlaceholderText = "Mã bệnh nhân (tùy chọn)" };
    private readonly TextBox draft = new() { Dock = DockStyle.Fill, Multiline = true, MaxLength = 2000, ScrollBars = ScrollBars.Vertical, PlaceholderText = "Ghi chú cho ca tiếp theo" };
    private readonly Label status = new() { AutoSize = true };
    private readonly FlowLayoutPanel actions = new() { AutoSize = true, Dock = DockStyle.Fill };
    private readonly Button confirm = new() { Text = "Đánh dấu đã đọc", AutoSize = true, Enabled = false };
    private bool busy;

    public HandoffForm(HospitalApiClient api, string room)
    {
        this.api = api;
        this.room = room;
        Text = $"Bàn giao ca • Phòng {room}";
        ClientSize = new Size(780, 560);
        MinimumSize = new Size(620, 470);
        StartPosition = FormStartPosition.CenterParent;
        Font = UiTheme.Body;
        BackColor = UiTheme.CanvasBg;
        UiTheme.StyleFlatButton(confirm, HospitalButtonVariant.Secondary);
        var layout = new TableLayoutPanel { Padding = new Padding(16), Dock = DockStyle.Fill, RowCount = 5, ColumnCount = 2, BackColor = UiTheme.CanvasBg };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 43));
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 57));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 70));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 30));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.Controls.Add(notes, 0, 0);
        layout.Controls.Add(preview, 1, 0);
        layout.Controls.Add(patient, 0, 1);
        layout.Controls.Add(draft, 0, 2);
        layout.SetColumnSpan(draft, 2);
        layout.Controls.Add(actions, 0, 3);
        layout.SetColumnSpan(actions, 2);
        layout.Controls.Add(status, 0, 4);
        layout.SetColumnSpan(status, 2);
        var refresh = new Button { Text = "Tải lại", AutoSize = true, Padding = new Padding(8, 3, 8, 3) };
        UiTheme.StyleFlatButton(refresh, HospitalButtonVariant.Secondary);
        var save = new Button { Text = "Gửi ghi chú", AutoSize = true, Padding = new Padding(8, 3, 8, 3) };
        UiTheme.StyleFlatButton(save, HospitalButtonVariant.Primary);
        actions.Controls.AddRange([save, confirm, refresh]);
        save.Click += async (_, _) => await RunAsync(async () =>
        {
            var result = await api.SaveHandoffAsync(room, new(patient.Text.Trim(), draft.Text.Trim()));
            if (result.Value is null) { status.Text = result.Error; return; }
            draft.Clear();
            patient.Clear();
            await LoadNotesAsync(result.Value.Id);
            status.Text = "Đã gửi ghi chú bàn giao.";
        });
        refresh.Click += async (_, _) => await RunAsync(() => LoadNotesAsync());
        confirm.Click += async (_, _) => await RunAsync(async () =>
        {
            if (notes.SelectedItem is not Item selected) return;
            var result = await api.ReadHandoffAsync(room, selected.Note.Id);
            if (result.Value is null) { status.Text = result.Error; return; }
            await LoadNotesAsync(selected.Note.Id);
            status.Text = "Đã đánh dấu đã đọc cho tài khoản của bạn.";
        });
        notes.SelectedIndexChanged += (_, _) => UpdateSelection();
        Shown += async (_, _) => await RunAsync(() => LoadNotesAsync());
        Controls.Add(layout);
    }

    private async Task LoadNotesAsync(Guid? selected = null)
    {
        var result = await api.GetHandoffsAsync(room);
        notes.Items.Clear();
        if (result.Value is null) { status.Text = result.Error; return; }
        foreach (var note in result.Value)
        {
            int index = notes.Items.Add(new Item(note));
            if (note.Id == selected) notes.SelectedIndex = index;
        }
        if (notes.SelectedIndex < 0 && notes.Items.Count > 0) notes.SelectedIndex = 0;
        status.Text = $"{result.Value.Count(note => note.ReadAt is null)} ghi chú chưa đọc";
    }

    private async Task RunAsync(Func<Task> action)
    {
        if (busy) return;
        busy = true;
        actions.Enabled = false;
        try { await action(); }
        finally { actions.Enabled = true; busy = false; UpdateSelection(); }
    }

    private void UpdateSelection()
    {
        var note = (notes.SelectedItem as Item)?.Note;
        preview.Text = note is null ? "" : (note.PatientId is { } id ? $"Bệnh nhân {id}{Environment.NewLine}{Environment.NewLine}" : "") + note.Text;
        confirm.Enabled = note is { ReadAt: null };
    }

    private sealed record Item(HandoffNote Note)
    {
        public override string ToString() => $"{(Note.ReadAt is null ? "Chưa đọc" : "Đã đọc")} · {Note.CreatedAt.ToLocalTime():dd/MM HH:mm} · {Note.Author}";
    }
}
