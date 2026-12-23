namespace Csi.Research.Studio.Datasets;

public sealed partial class DatasetsPage
{
    private readonly Button load = Command("load"), cancel = Command("cancel"),
        applySearch = Command("search"), prevPage = Command("previous"), nextPage = Command("next"),
        closeDetails = Command("clear"), compare = Command("compare"), openExport = Command("openExport"),
        openWithdraw = Command("openWithdraw"), exportNow = Command("exportNow"),
        withdrawNow = Command("withdrawNow"), dismiss = Command("dismiss");
    private readonly Label message = new() { Name = "status" }, summary = new() { Name = "summary" };
    private readonly CheckBox exportableBox = new() { Name = "exportable" },
        exportConfirm = new() { Name = "exportConfirm" }, withdrawConfirm = new() { Name = "withdrawConfirm" };
    private readonly ComboBox stateFilterBox = new StudioComboBox() { Name = "filter", DropDownStyle = ComboBoxStyle.DropDownList };
    private readonly TextBox searchBox = new() { Name = "query", MaxLength = 64 },
        metadata = Readout("metadata"), comparison = Readout("comparison"), scope = Readout("scope");
    private readonly LabelDistributionChart chart = new() { Name = "distribution", TabStop = true };
    private readonly ListView studies = new()
    {
        Name = "studies", View = System.Windows.Forms.View.Details, MultiSelect = false,
        FullRowSelect = true, HideSelection = false, HeaderStyle = ColumnHeaderStyle.Nonclickable
    };

    private static Button Command(string name) => new() { Name = name, Tag = StudioRoles.Button };
    private static TextBox Readout(string name) => new()
    {
        Name = name, Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, WordWrap = true
    };

    private readonly ComboBox analysisSplit = new StudioComboBox()
    {
        Name = "analysisSplit", DropDownStyle = ComboBoxStyle.DropDownList
    };
    private readonly Button evaluate = Command("evaluate"), replay = Command("replay");
    internal event Action<DatasetInfo, string, bool>? OpenAnalysis;

    private sealed record Option(string Split, string Caption)
    {
        public override string ToString() => Caption;
    }

    private void ShowSplits(IReadOnlyDictionary<string, string> names)
    {
        analysisSplit.Items.Clear();
        analysisSplit.AccessibleName = T("Split", "Tập dữ liệu");
        evaluate.Text = T("Evaluate", "Đánh giá");
        replay.Text = T("Replay", "Phát lại");
        if (VerifiedSelection is not { } item) return;
        foreach (var row in item.Sessions)
            analysisSplit.Items.Add(new Option(row.Split, names[row.Split]));
    }

    private void OpenSplit(bool playback)
    {
        if (VerifiedSelection is not { } item || analysisSplit.SelectedItem is not Option choice ||
            work != null || openPanel != ConfirmPanel.None || !playback && choice.Split == "train") return;
        OpenAnalysis?.Invoke(item, choice.Split, playback);
    }

    private void InitializeLayout()
    {
        AutoScroll = true;
        analysisSplit.SelectedIndexChanged += (_, _) => RefreshCommands();
        evaluate.Click += (_, _) => OpenSplit(false);
        replay.Click += (_, _) => OpenSplit(true);
        Tag = StudioRoles.Background;
        Controls.AddRange([load, cancel, message, searchBox, applySearch, stateFilterBox, exportableBox,
            summary, studies, prevPage, nextPage, metadata, chart, analysisSplit, evaluate, replay, compare, comparison, closeDetails,
            openExport, openWithdraw, scope, exportConfirm, withdrawConfirm, exportNow, withdrawNow, dismiss]);
        foreach (Control child in Controls)
        {
            child.TabIndex = Controls.IndexOf(child);
            if (child is TextBox or ListView or ComboBox) child.Tag = StudioRoles.Surface;
            child.Enter += (_, _) => ScrollControlIntoView(child);
        }
        chart.KeyDown += (_, e) =>
        {
            if (e.KeyCode is not (Keys.Up or Keys.Down or Keys.PageUp or Keys.PageDown)) return;
            int step = e.KeyCode is Keys.Up or Keys.Down ? Font.Height : Math.Max(1, ClientSize.Height - Font.Height);
            if (e.KeyCode is Keys.Up or Keys.PageUp) step = -step;
            AutoScrollPosition = new Point(0, Math.Max(0, -AutoScrollPosition.Y + step));
            e.Handled = true;
        };

        FontChanged += (_, _) => { RenderDetails(); Arrange(); };
    }

    protected override void OnLayout(LayoutEventArgs e)
    {
        base.OnLayout(e);
        if (AutoScroll && DisplayRectangle.Height < AutoScrollMinSize.Height)
            AdjustFormScrollbars(true);
    }

    protected override void OnSizeChanged(EventArgs e)
    {
        base.OnSizeChanged(e);
        // Resize can provisionally install a horizontal bar for the old widths.
        // Reflow after WinForms has finished computing the new scroll ranges.
        if (Controls.Count == 0) return;
        Arrange();
        if (!IsHandleCreated || resizePending || arranging) return;
        resizePending = true;
        BeginInvoke(() =>
        {
            resizePending = false;
            Arrange();
            PerformLayout();
        });
    }

    private bool arranging, resizePending;
    private void Arrange()
    {
        if (arranging || IsDisposed || Disposing) return;
        arranging = true;
        SuspendLayout();
        try
        {
            // Reserve the vertical scrollbar before it appears to avoid a second horizontal bar.
            int gap = LogicalToDeviceUnits(6);
            int width = Math.Max(1, ClientSize.Width - gap * 2 -
                (VerticalScroll.Visible ? 0 : SystemInformation.VerticalScrollBarWidth));
            int y = gap;
            int row = Math.Max(LogicalToDeviceUnits(32), Font.Height + 12);
            int viewport = Math.Max(row * 2, ClientSize.Height - gap * 2);
            void Place(Control c, int x, int w, int h) =>
                c.SetBounds(x + gap, y + AutoScrollPosition.Y, w, h);
            void Line(Control c, int h)
            {
                Place(c, 0, width, h);
                y += h + gap;
            }
            void Bar(params Control[] items)
            {
                int x = 0;
                foreach (var item in items)
                {
                    int w = Math.Min(width, Math.Max(row * 2, TextRenderer.MeasureText(item.Text, Font).Width + 24));
                    if (x > 0 && x + w > width) { y += row + gap; x = 0; }
                    Place(item, x, w, row);
                    x += w + gap;
                }
                y += row + gap;
            }
            void Caption(Control c)
            {
                int reserve = c is CheckBox ? LogicalToDeviceUnits(28) : 0;
                var size = TextRenderer.MeasureText(c.Text, Font, new Size(Math.Max(1, width - reserve), 0),
                    TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix);
                Line(c, Math.Max(Font.Height + 8, size.Height + 8));
            }

            Bar(load, cancel);
            Caption(message);
            if (width >= LogicalToDeviceUnits(640))
            {
                int filter = LogicalToDeviceUnits(160);
                int button = LogicalToDeviceUnits(96);
                int query = width - filter * 2 - button - 3 * gap;
                Place(searchBox, 0, query, searchBox.PreferredHeight);
                Place(applySearch, query + gap, button, row);
                Place(stateFilterBox, query + button + 2 * gap, filter, stateFilterBox.PreferredHeight);
                Place(exportableBox, width - filter, filter, row);
                y += row + gap;
            }
            else
            {
                Line(searchBox, searchBox.PreferredHeight);
                Bar(applySearch);
                Line(stateFilterBox, stateFilterBox.PreferredHeight);
                Caption(exportableBox);
            }
            Caption(summary);
            Line(studies, Math.Min(viewport, 10 * (Font.Height + 6)));
            FitColumns();
            Bar(prevPage, nextPage);
            if (details != null) Line(metadata, Math.Min(viewport, Font.Height * 10 + 12));
            if (VerifiedSelection != null)
            {
                chart.Width = width;
                Line(chart, chart.Height);
            }
            if (OpenAnalysis != null && VerifiedSelection != null)
            {
                Line(analysisSplit, analysisSplit.PreferredHeight);
                Bar(evaluate, replay);
            }
            if (VerifiedSelection != null || baseline != null) Bar(compare);
            if (baseline != null) Line(comparison, Math.Min(viewport, Font.Height * 9 + 12));
            if (details != null) Bar(closeDetails, openExport, openWithdraw);
            if (openPanel != ConfirmPanel.None)
            {
                Line(scope, Math.Min(viewport, Font.Height * 8 + 12));
                bool export = openPanel == ConfirmPanel.Export;
                Caption(export ? exportConfirm : withdrawConfirm);
                Bar(export ? exportNow : withdrawNow, dismiss);
            }
            AutoScrollMinSize = new Size(0, y);
        }
        finally
        {
            ResumeLayout(true);
            arranging = false;
        }
    }

    private void FitColumns()
    {
        if (studies.Columns.Count != 4) return;
        int w = studies.ClientSize.Width - SystemInformation.VerticalScrollBarWidth - 4;
        int state = w >= LogicalToDeviceUnits(262) ? LogicalToDeviceUnits(132) : 0;
        int count = w >= LogicalToDeviceUnits(500) ? LogicalToDeviceUnits(96) : 0;
        int days = count;
        int[] widths = [Math.Max(1, w - state - count - days), state, count, days];
        for (int i = 0; i < widths.Length; i++)
            if (studies.Columns[i].Width != widths[i]) studies.Columns[i].Width = widths[i];
    }

    private void RefreshTable()
    {
        updatingTable = true;
        studies.BeginUpdate();
        try
        {
            studies.Items.Clear();
            var rows = VisibleStudies();
            foreach (var item in rows.Skip(viewPage * ListLimit).Take(ListLimit))
            {
                var entry = new ListViewItem([item.Selection.Id, State(item.State), item.Total.ToString(Culture),
                    item.DaysLeft?.ToString(Culture) ?? "—"]) { Tag = item };
                studies.Items.Add(entry);
                entry.Selected = selected == item.Selection;
                if (entry.Selected) entry.EnsureVisible();
            }
            summary.Text = $"{rows.Count} / {catalog.Count} {T("studies", "nghiên cứu")}   ·   " +
                $"{T("Page", "Trang")} {viewPage + 1}/{LastViewPage() + 1}";
        }
        finally
        {
            studies.EndUpdate();
            updatingTable = false;
        }
    }

    private void RefreshState()
    {
        message.Text = adapter == null && status != "uncertain" ? T("Offline session required.", "Cần phiên ngoại tuyến.") : StatusText();
        bool export = openPanel == ConfirmPanel.Export;
        bool withdraw = openPanel == ConfirmPanel.Withdraw;
        metadata.Visible = details != null;
        chart.Visible = VerifiedSelection != null;
        analysisSplit.Visible = evaluate.Visible = replay.Visible = OpenAnalysis != null && VerifiedSelection != null;
        compare.Visible = VerifiedSelection != null || baseline != null;
        comparison.Visible = baseline != null;
        closeDetails.Visible = openExport.Visible = openWithdraw.Visible = details != null;
        scope.Visible = dismiss.Visible = export || withdraw;
        exportConfirm.Visible = exportNow.Visible = export;
        withdrawConfirm.Visible = withdrawNow.Visible = withdraw;
        scope.Text = (export || withdraw) && details != null ? Identity(details) + Environment.NewLine +
            (export ? T("Export reviewed counts only to summary-v1.json inside this study.",
                        "Chỉ xuất số liệu đã duyệt vào summary-v1.json trong nghiên cứu này.")
                    : T("Permanently delete this entire study, including its local summary. Replay will stop.",
                        "Xóa vĩnh viễn toàn bộ nghiên cứu này, kể cả bản tóm tắt cục bộ. Phát lại sẽ dừng.")) : "";
        message.ForeColor = status switch
        {
            "uncertain" or "failed" or "invalid" or "revoked" or "denied" => StudioPalette.For(settings.Theme).ToneError,
            _ => ForeColor
        };
        RefreshCommands();
        Arrange();
    }

    private void RefreshCommands()
    {
        analysisSplit.Enabled = VerifiedSelection != null && work == null && openPanel == ConfirmPanel.None;
        replay.Enabled = analysisSplit.Enabled && analysisSplit.SelectedItem is Option;
        evaluate.Enabled = replay.Enabled && analysisSplit.SelectedItem is Option { Split: not "train" };
        load.Enabled = Available && work == null;
        cancel.Enabled = active && (busyWriting || work != null);
        searchBox.Enabled = applySearch.Enabled = stateFilterBox.Enabled = exportableBox.Enabled =
            studies.Enabled = Available && catalogLoaded;
        prevPage.Enabled = Available && viewPage > 0;
        nextPage.Enabled = Available && viewPage < LastViewPage();
        openExport.Enabled = VerifiedSelection is { Export: true };
        openWithdraw.Enabled = Available && details != null;
        exportNow.Enabled = openPanel == ConfirmPanel.Export && exportConfirm.Checked && openExport.Enabled;
        withdrawNow.Enabled = openPanel == ConfirmPanel.Withdraw && withdrawConfirm.Checked && openWithdraw.Enabled;
        compare.Enabled = VerifiedSelection != null || baseline != null;
        compare.Text = baseline == null ? T("Compare", "So sánh") : T("End comparison", "Dừng so sánh");
    }
}
