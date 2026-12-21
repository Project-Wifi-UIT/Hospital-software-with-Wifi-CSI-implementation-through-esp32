namespace Csi.Research.Studio;

public sealed partial class CalibrationPage
{
    private sealed class WizardSurface : UserControl
    {
        internal Action? Escape, Toggle;
        internal Action<int>? ScrollPage;
        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            if (keyData == Keys.Escape) { Escape?.Invoke(); return true; }
            if (keyData == Keys.F11) { Toggle?.Invoke(); return true; }
            if (keyData is Keys.PageDown or Keys.PageUp)
            {
                ScrollPage?.Invoke(keyData == Keys.PageDown ? 1 : -1);
                return true;
            }
            return base.ProcessCmdKey(ref msg, keyData);
        }
    }

    private readonly WizardSurface surface = new() { Dock = DockStyle.Fill, Name = "Wizard" };
    private readonly Panel toolbar = new() { Dock = DockStyle.Top };
    private readonly Panel scroll = new() { Dock = DockStyle.Fill, AutoScroll = true, Name = "Scroll" };
    private readonly Panel content = new() { Name = "Content" };
    private readonly Font headingFont = new("Segoe UI", 22, FontStyle.Bold);
    private readonly Font compactHeadingFont = new("Segoe UI", 18, FontStyle.Bold);
    private readonly Font bodyFont = new("Segoe UI", 11);
    private readonly Button cancel = Command("Cancel"), full = Command("Full"),
        start = Command("Start"), retry = Command("Retry"), approve = Command("Approve");
    private readonly Label heading = Caption("Instruction"), detail = Caption("Detail"),
        studyLabel = Caption("StudyLabel"), splitLabel = Caption("SplitLabel"),
        createLabel = Caption("CreateLabel"), metrics = Caption("Metrics"), stage = Caption("Stage");
    private readonly TextBox study = new() { Name = "Study", MaxLength = 32767 };
    private readonly ComboBox split = SelectList("Split"), creation = SelectList("Create");
    private readonly string[] splits = ["train", "validation", "test", "check-v2"];
    private readonly CheckBox record = Choice("Record"), camera = Choice("Camera"), sound = Choice("Sound"),
        standing = Choice("Standing"), sitting = Choice("Sitting"), walking = Choice("Walking"),
        train = Choice("Train"), evaluate = Choice("Evaluate");
    private CheckBox[] choices => [record, camera, sound, standing, sitting, walking, train, evaluate];
    private readonly PreviewBox preview = new() { ShowGuide = true, Name = "Preview", MinimumSize = Size.Empty };
    private readonly ProgressBar difference = new() { Name = "Difference", Maximum = 1000 };
    private readonly ProgressBar progress = new() { Name = "Progress", Maximum = 6 };
    private StudioSettings settings = new();
    private Form? window;
    private bool arranging;
    private Control[] rows = [];

    private static CheckBox Choice(string name) => new() { Name = name, UseVisualStyleBackColor = false };
    private static Button Command(string name) => new() { Name = name, Tag = StudioRoles.Button };
    private static ComboBox SelectList(string name) => new StudioComboBox() { Name = name, DropDownStyle = ComboBoxStyle.DropDownList };
    private static Label Caption(string name) => new() { Name = name, UseMnemonic = false };

    private void BuildView()
    {
        surface.Font = bodyFont;
        heading.Font = headingFont;
        Controls.Add(surface);
        surface.Controls.Add(scroll);
        surface.Controls.Add(toolbar);
        toolbar.Controls.AddRange([cancel, full]);
        scroll.Controls.Add(content);
        content.Controls.AddRange([heading, detail, studyLabel, study, splitLabel, split, createLabel, creation,
            record, camera, sound, start, stage, progress, preview, metrics, difference,
            standing, sitting, walking, train, evaluate, approve, retry]);
        foreach (Control item in content.Controls) item.TabIndex = content.Controls.GetChildIndex(item);
        toolbar.TabIndex = 0;
        scroll.TabIndex = 1;
        full.TabIndex = 1;
        study.TextChanged += ScopeChanged;
        split.SelectedIndexChanged += ScopeChanged;
        creation.SelectedIndexChanged += (_, _) => RevokeChoices();
        foreach (var box in choices) box.CheckedChanged += (_, _) =>
        {
            if (!resetting) UpdateActions();
        };
        start.Click += (_, _) => _ = StartAsync();
        approve.Click += (_, _) => _ = ApproveAsync();
        retry.Click += (_, _) => { if (current is { Writing: false }) Reset("retry"); };
        cancel.Click += (_, _) => CancelWizard();
        full.Click += (_, _) => ToggleFullScreen();
        surface.Escape = CancelWizard;
        surface.Toggle = ToggleFullScreen;
        surface.ScrollPage = direction => scroll.AutoScrollPosition = new Point(0,
            Math.Max(0, -scroll.AutoScrollPosition.Y + direction * Math.Max(1, scroll.ClientSize.Height - surface.Font.Height)));
        surface.Resize += (_, _) => Arrange();
        surface.DpiChangedAfterParent += (_, _) => Arrange();
    }

    private void ScopeChanged(object? sender, EventArgs e)
    {
        if (resetting) return;
        resetting = true;
        if (sender == split) SetCreationOptions();
        else creation.SelectedIndex = -1;
        resetting = false;
        RevokeChoices();
    }

    private void RevokeChoices()
    {
        if (resetting) return;
        if (current != null) { Reset("cancelled"); return; }
        foreach (var item in choices) item.Checked = false;
        UpdateActions();
    }

    private void UpdateActions()
    {
        bool setup = EnabledForRound && current == null;
        study.Enabled = split.Enabled = setup;
        creation.Enabled = setup && ValidStudy(study.Text) && split.SelectedIndex >= 0;
        record.Enabled = camera.Enabled = sound.Enabled = creation.Enabled && creation.SelectedIndex >= 0;
        start.Enabled = CanStart;
        cancel.Enabled = active;
        full.Enabled = active;
        retry.Enabled = current is { Writing: false };
        approve.Enabled = CanApprove;
        standing.Enabled = sitting.Enabled = walking.Enabled = train.Enabled = evaluate.Enabled =
            current is { Status.Phase: "review", Writing: false };
    }

    public void ApplySettings(StudioSettings value)
    {
        settings = value;
        var palette = StudioPalette.For(value.Theme);
        surface.BackColor = BackColor = palette.Background;
        surface.ForeColor = ForeColor = palette.Text;
        content.BackColor = toolbar.BackColor = palette.Surface;
        foreach (Control c in content.Controls)
        {
            if (c is TextBox or ComboBox)
            {
                c.BackColor = palette.Background;
                c.ForeColor = palette.Text;
            }
        }
        StudioStyler.Apply(surface, palette);
        heading.ForeColor = palette.Accent;
        cancel.ForeColor = palette.ToneError;
        Localize();
        Render(false);
    }

    private void CancelWizard()
    {
        if (disposed) return;
        Reset("cancelled");
        LeaveFullScreen();
    }

    private void ToggleFullScreen()
    {
        if (!active || disposed) return;
        if (window != null) { LeaveFullScreen(); return; }
        var owner = FindForm();
        if (owner == null || !owner.Visible) return;
        var form = CreateFullScreen(Screen.FromControl(this).Bounds);
        form.Show(owner);
    }

    internal Form CreateFullScreen(Rectangle bounds)
    {
        window = new Form
        {
            FormBorderStyle = FormBorderStyle.None, StartPosition = FormStartPosition.Manual,
            Bounds = bounds, ShowInTaskbar = false, BackColor = BackColor,
            Text = T("Calibration", "Hiệu chuẩn")
        };
        window.FormClosing += (sender, _) =>
        {
            if (sender != window) return;
            window = null;
            Controls.Add(surface);
            Reset("cancelled");
        };
        window.Controls.Add(surface);
        Arrange();
        return window;
    }

    internal void LeaveFullScreen()
    {
        if (window == null) return;
        var previous = window;
        window = null;
        Controls.Add(surface);
        previous.Dispose();
        if (!disposed) Arrange();
    }

    private void Arrange()
    {
        if (arranging || disposed || surface.Width <= 0) return;
        arranging = true;
        content.SuspendLayout();
        try
        {
            int ScalePx(int n) => surface.LogicalToDeviceUnits(n);
            int gap = ScalePx(surface.ClientSize.Height < ScalePx(150) ? 4 : 8);
            int line = surface.Font.Height;
            int actionHeight = line + 2 * gap;
            toolbar.Height = actionHeight + gap;
            int available = surface.ClientSize.Width;
            bool compact = available < ScalePx(420);
            cancel.Text = compact ? T("Cancel", "Hủy") : T("Cancel (Esc)", "Hủy (Esc)");
            full.AccessibleName = window == null ? T("Full screen", "Toàn màn hình") : T("Exit full screen", "Thoát toàn màn hình");
            full.Text = compact ? "F11" : full.AccessibleName + " (F11)";
            int buttonWidth = Math.Min(available / 2 - gap, ScalePx(240));
            cancel.SetBounds(gap / 2, gap / 2, buttonWidth, actionHeight);
            full.SetBounds(available - buttonWidth - gap / 2, gap / 2, buttonWidth, actionHeight);
            int width = Math.Max(ScalePx(116), Math.Min(ScalePx(1040),
                available - SystemInformation.VerticalScrollBarWidth - gap));
            int inner = width - gap * 2;
            bool Fits(Font font) => heading.Text.Split(' ').All(word =>
                TextRenderer.MeasureText(word, font).Width <= inner);
            heading.Font = Fits(headingFont) ? headingFont : Fits(compactHeadingFont) ? compactHeadingFont : surface.Font;
            int y = gap;
            foreach (var c in rows)
            {
                int h;
                if (c is Label or CheckBox or Button)
                {
                    int pad = c is CheckBox ? line + gap : c is Button ? gap * 2 : 0;
                    h = TextRenderer.MeasureText(c.Text, c.Font, new Size(Math.Max(1, inner - pad), int.MaxValue),
                        TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix).Height + 4;
                    if (c is Button) h = Math.Max(actionHeight, h + gap);
                    if (c is CheckBox) h = Math.Max(line + gap, h);
                }
                else if (c == preview) h = Math.Clamp(scroll.Height - ScalePx(330), ScalePx(100), Math.Max(ScalePx(100), inner * 9 / 16));
                else if (c is ProgressBar) h = ScalePx(10);
                else h = c.PreferredSize.Height;
                c.SetBounds(gap, y, inner, h);
                y += c.Height + gap;
            }
            var offset = scroll.AutoScrollPosition;
            content.SetBounds(Math.Max(0, (available - width - SystemInformation.VerticalScrollBarWidth) / 2) + offset.X,
                offset.Y, width, y);
        }
        finally
        {
            content.ResumeLayout();
            arranging = false;
        }
    }
}
