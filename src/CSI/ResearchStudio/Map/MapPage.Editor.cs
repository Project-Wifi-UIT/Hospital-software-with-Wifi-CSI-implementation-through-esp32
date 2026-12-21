namespace Csi.Research.Studio;

public sealed partial class MapPage
{
    private readonly Panel inspector = new() { AutoScroll = true, Name = "inspector" };
    private readonly Panel fields = new() { Name = "fields" };
    private readonly Button toggle = new(), fit = new(), plus = new(), minus = new();
    private readonly Label title = new() { TextAlign = ContentAlignment.MiddleLeft, AutoEllipsis = true };
    private readonly StudioComboBox floors = new(), items = new(), destination = new();
    private readonly NumericUpDown width = new(), depth = new(), elevation = new();
    private readonly NumericUpDown obstacleWidth = new(), obstacleDepth = new(), x = new(), y = new();
    private readonly TextBox name = new() { MaxLength = 32 };
    private readonly Button direction = new(), removeLevel = new(), remove = new();
    private readonly Label observed = new() { UseMnemonic = false };
    private readonly List<Action> translations = [];
    private bool editing, arranging;

    private void BuildEditor()
    {
        Controls.AddRange([toggle, minus, plus, fit, canvas, inspector, title]);
        inspector.Controls.Add(fields);
        ActionButton(toggle, "toggle", "", "", () =>
        {
            editing = !editing;
            Arrange();
            if (editing) floors.Focus();
            else canvas.Focus();
        });
        ActionButton(minus, "out", "−", "−", () => canvas.Zoom(.8f));
        ActionButton(plus, "in", "+", "+", () => canvas.Zoom(1.25f));
        ActionButton(fit, "fit", "Fit", "Vừa", canvas.Fit);
        translations.Add(() =>
        {
            plus.AccessibleName = L("Zoom in", "Phóng to");
            minus.AccessibleName = L("Zoom out", "Thu nhỏ");
            fit.AccessibleName = L("Fit plan", "Vừa khung");
            canvas.AccessibleDescription = L(
                "Space selects. Arrows move. Shift + arrows pan. + / − zoom. Home fits the plan.",
                "Phím cách để chọn. Mũi tên để di chuyển. Shift + mũi tên để kéo nền. + / − để thu phóng. Home để xem toàn cảnh.");
        });
        VisibleChanged += (_, _) => { if (active && Visible) ShowLatest(); };
        observed.TextChanged += (_, _) => Arrange(keepPosition: true);

        Note("Local plan · cm", "Sơ đồ cục bộ · cm", true);
        Note("Editable examples, not measurements. No tracking. Closing discards the plan.",
            "Kích thước mẫu, không phải số đo. Không theo dõi. Sơ đồ sẽ mất khi đóng ứng dụng.");
        Choice(floors, "levels", "Level", "Tầng", index => SwitchLevel(levels[index]));
        AddButton("level", "+ Level", "+ Tầng", () => NewLevel(false));
        AddButton("mezzanine", "+ Mezzanine", "+ Tầng lửng", () => NewLevel(true));
        ActionButton(removeLevel, "removeLevel", "Delete empty", "Xóa tầng trống", () =>
        {
            levels.Remove(Level);
            SwitchLevel(levels[0]);
        });
        Field(width, "width", "Width (cm)", "Rộng (cm)", v => Level.Width = v, true);
        Field(depth, "depth", "Depth (cm)", "Dài (cm)", v => Level.Depth = v, true);
        Field(elevation, "elevation", "Elevation (cm)", "Cao độ (cm)", v => Level.Elevation = v);
        Note("Move objects inside the new bounds before shrinking.",
            "Di chuyển vật vào trong giới hạn mới trước khi thu nhỏ.");

        Note("Placement", "Bố trí", true);
        var snap = new CheckBox { Checked = true, Name = "snap" };
        Append(snap);
        Translate(snap, "Snap · 10 cm", "Bắt lưới · 10 cm");
        snap.CheckedChanged += (_, _) => canvas.Snap = snap.Checked;
        AddButton("device", "+ Device", "+ Thiết bị", () => Place(PlanKind.Device));
        AddButton("camera", "+ Camera", "+ Camera", () => Place(PlanKind.Camera));
        AddButton("obstacle", "+ Obstacle", "+ Vật cản", () => Place(PlanKind.Obstacle));
        Choice(items, "items", "Selection", "Đối tượng", index =>
        {
            Level.Selected = Level.Items[index];
            Bind();
            canvas.Reveal();
        });
        Caption(name, "label", "Label", "Tên");
        name.TextChanged += (_, _) =>
        {
            if (binding || Level.Selected == null) return;
            Level.Selected.Label = name.Text;
            Bind();
        };
        Field(x, "x", "X (cm)", "X (cm)", v => Level.Selected!.X = v);
        Field(y, "y", "Y (cm)", "Y (cm)", v => Level.Selected!.Y = v);
        Field(obstacleWidth, "objectWidth", "Obstacle width (cm)", "Rộng vật cản (cm)", v => Level.Selected!.Width = v);
        Field(obstacleDepth, "objectDepth", "Obstacle depth (cm)", "Dài vật cản (cm)", v => Level.Selected!.Depth = v);
        ActionButton(remove, "remove", "Delete item", "Xóa đối tượng", () => { Level.RemoveSelected(); Bind(); });

        Note("Planned links", "Liên kết dự kiến", true);
        Note("Dashed arrows between devices on this level. Zoom in for close pairs.",
            "Mũi tên nét đứt giữa các thiết bị cùng tầng. Phóng to khi ở gần nhau.");
        Choice(destination, "target", "From → to", "Từ → đến", _ => UpdateDirection());
        ActionButton(direction, "link", "Link", "Liên kết", ToggleDirection);

        var heading = new ScrollHeading(inspector) { Name = "frameHeading", Tag = StudioRoles.Surface };
        Append(heading);
        Translate(heading, "Last frame · ↑ ↓", "Khung gần nhất · ↑ ↓");
        Note("Reported links only. Independent of this plan.", "Liên kết từ dữ liệu, độc lập với sơ đồ.");
        Append(observed);
        Note("Controls", "Thao tác", true);
        Note("Drag objects to move or drag the background to pan. Scroll to zoom. Circles are devices, squares are cameras.",
            "Kéo vật để di chuyển, kéo nền để xem, cuộn để thu phóng. Hình tròn là thiết bị, hình vuông là camera.");
        var help = new Label();
        Append(help);
        translations.Add(() => help.AccessibleName = help.Text = canvas.AccessibleDescription);
    }

    private sealed class ScrollHeading : Label
    {
        private readonly Panel viewport;

        internal ScrollHeading(Panel viewport)
        {
            this.viewport = viewport;
            SetStyle(ControlStyles.Selectable, true);
            TabStop = true;
            GotFocus += (_, _) => Invalidate();
            LostFocus += (_, _) => Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            if (Focused) ControlPaint.DrawFocusRectangle(e.Graphics, ClientRectangle, ForeColor, BackColor);
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            int y = -viewport.AutoScrollPosition.Y;
            int step = Math.Max(Font.Height, viewport.ClientSize.Height - Font.Height);
            int? next = keyData switch
            {
                Keys.Up => y - Font.Height,
                Keys.Down => y + Font.Height,
                Keys.PageUp => y - step,
                Keys.PageDown => y + step,
                Keys.Home => 0,
                Keys.End => viewport.DisplayRectangle.Height,
                _ => null
            };
            if (next is null) return base.ProcessCmdKey(ref msg, keyData);
            viewport.AutoScrollPosition = new Point(0, Math.Max(0, next.Value));
            return true;
        }
    }

    private void Append(Control control)
    {
        control.TabIndex = fields.Controls.Count;
        control.Enter += (_, _) => inspector.ScrollControlIntoView(control);
        fields.Controls.Add(control);
    }

    private void Translate(Control control, string en, string vi) =>
        translations.Add(() => control.AccessibleName = control.Text = L(en, vi));

    private void Note(string en, string vi, bool heading = false)
    {
        var label = new Label { Tag = heading ? StudioRoles.Surface : StudioRoles.Muted, UseMnemonic = false };
        Append(label);
        Translate(label, en, vi);
    }

    private void Caption(Control control, string id, string en, string vi)
    {
        Note(en, vi);
        control.Name = id;
        translations.Add(() => control.AccessibleName = L(en, vi));
        Append(control);
    }

    private void Choice(ComboBox box, string id, string en, string vi, Action<int> change)
    {
        box.DropDownStyle = ComboBoxStyle.DropDownList;
        box.FlatStyle = FlatStyle.Flat;
        Caption(box, id, en, vi);
        box.SelectedIndexChanged += (_, _) =>
        {
            if (!binding && box.SelectedIndex >= 0) change(box.SelectedIndex);
        };
    }

    private void Field(NumericUpDown field, string id, string en, string vi, Action<int> edit, bool resize = false)
    {
        Caption(field, id, en, vi);
        field.ValueChanged += (_, _) =>
        {
            if (binding) return;
            edit((int)field.Value);
            Bind();
            if (resize) canvas.Fit();
            else canvas.Reveal();
        };
    }

    private void AddButton(string id, string en, string vi, Action action) =>
        ActionButton(new Button(), id, en, vi, action);

    private void ActionButton(Button button, string id, string en, string vi, Action action)
    {
        if (button.Parent == null) Append(button);
        button.Name = id;
        button.Tag = StudioRoles.Button;
        Translate(button, en, vi);
        button.Click += (_, _) => action();
    }

    void IStudioThemed.ApplyPalette(StudioPalette palette) => ApplyPalette(palette);

    private void ApplyPalette(StudioPalette palette)
    {
        BackColor = palette.Background;
        ForeColor = palette.Text;
        canvas.Apply(palette);
        foreach (Control control in fields.Controls)
        {
            if (control is TextBox or ComboBox or NumericUpDown)
            {
                control.BackColor = palette.Surface;
                control.ForeColor = palette.Text;
            }
            if (control is Label && control.Tag as string == StudioRoles.Surface)
            {
                control.BackColor = palette.SurfaceAlt;
                control.ForeColor = palette.Accent;
            }
        }
        foreach (Control child in Controls)
            StudioStyler.Apply(child, palette);
        observed.ForeColor = palette.Link;
    }

    private void Arrange(bool keepPosition = false)
    {
        if (arranging || Width < 1 || Height < 1) return;
        arranging = true;
        try
        {
            int row = Math.Max(30, Font.Height + 14);
            int side = Math.Max(245, Font.Height * 16);
            bool compact = Width < side + 290;
            int left = compact ? Width : Width - side;
            toggle.Visible = compact;
            title.Visible = !compact;
            toggle.AccessibleName = toggle.Text = editing ? L("Plan", "Sơ đồ") : L("Edit plan", "Sửa sơ đồ");
            int tool = Math.Min(left / 6, row + 4);
            int fitWidth = Math.Min(left / 4, row * 2);
            int start = left - 2 * tool - fitWidth;
            toggle.SetBounds(0, 0, start, row);
            title.SetBounds(6, 0, start - 8, row);
            minus.SetBounds(start, 0, tool, row);
            plus.SetBounds(start + tool, 0, tool, row);
            fit.SetBounds(left - fitWidth, 0, fitWidth, row);
            canvas.SetBounds(0, row + 2, left, Math.Max(1, Height - row - 2));
            canvas.Visible = !compact || !editing;
            inspector.SetBounds(compact ? 0 : left, compact ? row + 2 : 0,
                compact ? Width : side, compact ? Height - row - 2 : Height);
            inspector.Visible = !compact || editing;
            int usable = Math.Max(1, inspector.Width - SystemInformation.VerticalScrollBarWidth - 16);
            int top = 6;
            fields.SuspendLayout();
            foreach (Control c in fields.Controls)
            {
                int height = row;
                if (c is Label label)
                {
                    height = TextRenderer.MeasureText(label.Text, Font, new Size(usable, int.MaxValue),
                        TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix | TextFormatFlags.TextBoxControl).Height + 5;
                    if (label.Tag as string == StudioRoles.Surface) top += 8;
                }
                c.SetBounds(8, top, usable, height);
                top += c.Height + 4;
            }
            fields.Size = new Size(usable + 16, top + 6);
            fields.ResumeLayout();
            inspector.AutoScrollMinSize = new Size(0, fields.Height);
            if (!keepPosition && inspector.ContainsFocus)
                foreach (Control child in fields.Controls)
                    if (child.ContainsFocus) inspector.ScrollControlIntoView(child);
        }
        finally { arranging = false; }
    }
}
