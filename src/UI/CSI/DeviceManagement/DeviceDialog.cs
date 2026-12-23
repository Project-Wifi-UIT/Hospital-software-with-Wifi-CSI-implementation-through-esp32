using Hospital.Csi;
using HospitalUsers.Forms.CsiControls;

namespace HospitalUsers.Forms;

internal sealed partial class CsiForm
{
    private sealed class DeviceDialog : Form
    {
        private readonly ConsoleAccess access;
        private readonly NodeHealth? node;
        private readonly string operation;
        private readonly ComboBox? destination;
        private readonly TextBox? fingerprint;
        private readonly TextBox? device;
        private readonly TextBox? proposal;
        private readonly CheckBox? reviewed;
        private readonly Button submit;

        internal bool IsConfirmation => operation == "confirm";

        internal static bool ValidDevice(string value) => value.Length is > 0 and <= 50 &&
            value.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_');

        internal static bool Fingerprint(string? value) =>
            value is { Length: 64 } && value.All(Uri.IsHexDigit);

        internal static bool Eligible(ConsoleSnapshot snapshot, ConsoleAccess access, NodeHealth node, string operation)
        {
            if (!ConsoleSnapshot.SameScope(snapshot.Access, access) ||
                access is not { Fleet: true, Manage: true, Role: "DeviceTechnician" } ||
                node.Retired || !ValidDevice(node.Device) ||
                snapshot.Fleet?.Nodes.SingleOrDefault(n => n.Device == node.Device) is not { Retired: false } current ||
                node.Room != current.Room || node.Pending != current.Pending ||
                (node.Room != null && !access.Rooms.Contains(node.Room))) return false;

            return operation switch
            {
                "assign" => node.Room == null && access.Rooms.Length > 0,
                "rotate" => node.Room != null,
                "remap" => node.Room != null && !node.Pending && access.Rooms.Any(r => r != node.Room),
                _ => false
            };
        }

        internal bool StillEligible(ConsoleSnapshot snapshot) =>
            node == null ? ConsoleSnapshot.SameScope(access, snapshot.Access) : Eligible(snapshot, access, node, operation);

        internal DeviceDialog(ConsoleAccess access, NodeHealth? node, string operation, Font font)
        {
            this.access = access;
            this.node = node;
            this.operation = operation;
            Text = operation switch
            {
                "assign" => "Gán phòng",
                "rotate" => "Đổi khóa",
                "remap" => "Đề xuất chuyển phòng",
                "confirm" => "Xác nhận chuyển phòng",
                _ => throw new ArgumentException(nameof(operation))
            };
            AccessibleName = Text;
            StartPosition = FormStartPosition.CenterParent;
            MinimizeBox = false;
            Font = font;
            AutoScaleMode = AutoScaleMode.Dpi;
            BackColor = Color.White;
            ForeColor = CsiDesign.Navy;
            var scroll = new Panel { Dock = DockStyle.Fill, AutoScroll = true };
            var rows = new TableLayoutPanel
            {
                AutoSize = true, Dock = DockStyle.Top, ColumnCount = 1, Padding = new Padding(14)
            };
            rows.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            scroll.Controls.Add(rows);
            Controls.Add(scroll);

            void Add(Control control)
            {
                control.TabIndex = rows.RowCount;
                control.Dock = DockStyle.Top;
                control.Margin = new Padding(3, 4, 3, 4);
                rows.RowStyles.Add(new RowStyle(SizeType.AutoSize));
                rows.Controls.Add(control, 0, rows.RowCount++);
            }
            void Explain(string text) => Add(new Label { Text = text, AutoSize = true, UseMnemonic = false });
            TextBox Field(string title, int length, bool mask = false)
            {
                Explain(title);
                var input = new TextBox { AccessibleName = title, MaxLength = length + 1, UseSystemPasswordChar = mask };
                Add(input);
                input.TextChanged += (_, _) =>
                {
                    if (reviewed != null) reviewed.Checked = false;
                    ValidateInput();
                };
                return input;
            }

            submit = ActionButton(Text);
            submit.AccessibleName = Text;
            submit.DialogResult = DialogResult.OK;
            Explain($"Nhiệm vụ: {access}");
            if (node != null) Explain($"Thiết bị: {node.Device} · Phòng: {node.Room ?? "chưa gán"}");
            if (operation is "assign" or "remap")
            {
                Explain("Phòng đích");
                destination = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, AccessibleName = "Phòng đích" };
                destination.Items.AddRange(access.Rooms.Where(r => r != node?.Room).ToArray());
                destination.SelectedIndexChanged += (_, _) => ValidateInput();
                Add(destination);
            }
            if (operation is "assign" or "rotate")
            {
                Explain("Chỉ nhập dấu vân tay SHA-256 gồm 64 ký tự thập lục phân. Không nhập khóa API gốc hoặc khóa WSSEC1.");
                fingerprint = Field("SHA-256 của khóa API mới", 64, true);
            }
            if (operation == "remap")
                Explain("Sau khi gửi, hãy chuyển mã đề xuất, mã thiết bị và phòng đích cho người có quyền xác nhận độc lập. Thời điểm chuyển dự kiến sau 15 phút nếu được duyệt.");
            if (IsConfirmation)
            {
                Explain("Máy chủ không hỗ trợ xem trước đề xuất tại phòng đích. Hãy đối chiếu mã thiết bị, mã đề xuất và phòng đích với thông tin bàn giao. Không tự xác nhận đề xuất của mình.");
                Explain($"Phòng thuộc phạm vi hiện tại: {string.Join(", ", access.Rooms)}");
                device = Field("Mã thiết bị", 50);
                proposal = Field("Mã đề xuất (UUID có dấu gạch nối)", 36);
                reviewed = new CheckBox
                {
                    AutoSize = true, Text = "Tôi đã kiểm tra phòng đích và không phải người đề xuất."
                };
                reviewed.CheckedChanged += (_, _) => ValidateInput();
                Add(reviewed);
            }

            var cancel = new Button { Text = "Hủy", AutoSize = true, DialogResult = DialogResult.Cancel, TabIndex = 1 };
            CancelButton = cancel;
            var actions = new FlowLayoutPanel { AutoSize = true };
            actions.Controls.AddRange([submit, cancel]);
            Add(actions);
            rows.SizeChanged += (_, _) =>
            {
                int width = Math.Max(1, rows.ClientSize.Width - rows.Padding.Horizontal - 6);
                foreach (Control item in rows.Controls)
                    if (item is Label or CheckBox) item.MaximumSize = new Size(width, 0);
            };
            AppForm.FitToWorkingArea(this, 540, IsConfirmation ? 470 : 370, 320, 240);
            ValidateInput();
        }

        private void ValidateInput() => submit.Enabled = Request() != null;

        internal DeviceRequest? Request()
        {
            if (IsConfirmation)
            {
                return reviewed?.Checked == true && device != null && ValidDevice(device.Text) &&
                    proposal?.Text.Length == 36 && Guid.TryParseExact(proposal.Text, "D", out var id) && id != Guid.Empty
                    ? new TransferConfirmation(access, device.Text, id) : null;
            }
            if (node == null || (destination != null && destination.SelectedIndex < 0) ||
                (fingerprint != null && !Fingerprint(fingerprint.Text))) return null;
            return new DeviceChange(access, node, operation, destination?.SelectedItem as string, fingerprint?.Text);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing && fingerprint is { IsDisposed: false }) fingerprint.Clear();
            base.Dispose(disposing);
        }
    }
}
