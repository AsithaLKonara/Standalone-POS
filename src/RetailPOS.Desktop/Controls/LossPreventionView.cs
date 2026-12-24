using System.Drawing;
using RetailPOS.Core.Entities;
using RetailPOS.Core.Enums;
using RetailPOS.Core.ValueObjects;
using RetailPOS.Desktop.Components;

namespace RetailPOS.Desktop.Controls;

/// <summary>
/// V4 Module E — Loss Prevention & Operational Exception Review Workspace.
/// Uses neutral operational review workflow: New -> UnderReview -> Resolved / Escalated / Dismissed.
/// </summary>
public sealed class LossPreventionView : UserControl
{
    private readonly AppServices _services;
    private readonly User _currentUser;
    private readonly ComboBox _statusCombo;
    private readonly ComboBox _severityCombo;
    private readonly DataGridView _grid;
    private IReadOnlyList<SecurityEvent> _events = Array.Empty<SecurityEvent>();

    public LossPreventionView(AppServices services, User currentUser)
    {
        _services = services;
        _currentUser = currentUser;
        Dock = DockStyle.Fill;
        BackColor = XonitTheme.Background;
        Font = XonitTheme.BodyFont;

        var bar = XonitTheme.CreateCard(new Padding(10));
        bar.Dock = DockStyle.Top;
        bar.Height = 54;

        _statusCombo = new ComboBox { Location = new Point(62, 14), Width = 140, DropDownStyle = ComboBoxStyle.DropDownList };
        _statusCombo.Items.AddRange(new object[] { "All Statuses", "New", "Under Review", "Resolved", "Escalated", "Dismissed" });
        _statusCombo.SelectedIndex = 0;
        _statusCombo.SelectedIndexChanged += async (_, _) => await LoadAsync();

        _severityCombo = new ComboBox { Location = new Point(276, 14), Width = 126, DropDownStyle = ComboBoxStyle.DropDownList };
        _severityCombo.Items.AddRange(new object[] { "All Severities", "Low", "Medium", "High" });
        _severityCombo.SelectedIndex = 0;
        _severityCombo.SelectedIndexChanged += async (_, _) => await LoadAsync();

        var reviewBtn = XonitTheme.CreatePrimaryButton("Review Selected Event", 30);
        reviewBtn.Location = new Point(416, 11);
        reviewBtn.Width = 172;
        reviewBtn.Click += async (_, _) => await OpenReviewDialogAsync();

        var refreshBtn = XonitTheme.CreateSecondaryButton("Refresh", 30);
        refreshBtn.Location = new Point(598, 11);
        refreshBtn.Width = 84;
        refreshBtn.Click += async (_, _) => await LoadAsync();

        bar.Controls.AddRange(new Control[]
        {
            XonitTheme.CreateFieldLabel("STATUS", 12, 18), _statusCombo,
            XonitTheme.CreateFieldLabel("SEVERITY", 214, 18), _severityCombo,
            reviewBtn, refreshBtn
        });

        var card = XonitTheme.CreateCard(new Padding(1));
        card.Dock = DockStyle.Fill;
        _grid = XonitTheme.CreateStyledGrid();
        _grid.Columns.Add("Time", "TIME (LOCAL)");
        _grid.Columns.Add("Event", "EVENT TYPE");
        _grid.Columns.Add("Severity", "SEVERITY");
        _grid.Columns.Add("User", "USER");
        _grid.Columns.Add("Terminal", "TERMINAL");
        _grid.Columns.Add("Amount", "AMOUNT");
        _grid.Columns.Add("Status", "REVIEW STATUS");
        _grid.Columns.Add("Reason", "NOTES / REASON");
        card.Controls.Add(_grid);

        Controls.Add(card);
        Controls.Add(new Panel { Dock = DockStyle.Top, Height = 8 });
        Controls.Add(bar);

        Load += async (_, _) => await LoadAsync();
    }

    private async Task LoadAsync()
    {
        SecurityReviewStatus? statusFilter = _statusCombo.SelectedIndex > 0 ? (SecurityReviewStatus)_statusCombo.SelectedIndex : null;
        SecurityEventSeverity? sevFilter = _severityCombo.SelectedIndex > 0 ? (SecurityEventSeverity)_severityCombo.SelectedIndex : null;

        _events = await _services.LossPrevention.GetEventsAsync(statusFilter, sevFilter);
        _grid.SuspendLayout();
        _grid.Rows.Clear();
        foreach (var e in _events)
        {
            var idx = _grid.Rows.Add(
                e.OccurredAtUtc.ToLocalTime().ToString("yyyy-MM-dd HH:mm"),
                e.EventType,
                e.Severity.ToString(),
                e.UserName ?? e.UserId?.ToString() ?? "-",
                e.TerminalId,
                e.AmountMinor.HasValue ? Money.Format(e.AmountMinor.Value) : "-",
                e.ReviewStatus.ToString(),
                e.Reason ?? "-");
            if (e.Severity == SecurityEventSeverity.High)
                _grid.Rows[idx].Cells["Severity"].Style.ForeColor = XonitTheme.Danger;
        }
        _grid.ResumeLayout();
    }

    private async Task OpenReviewDialogAsync()
    {
        if (_grid.SelectedRows.Count == 0) return;
        var idx = _grid.SelectedRows[0].Index;
        if (idx < 0 || idx >= _events.Count) return;
        var evt = _events[idx];

        using var dlg = XonitTheme.CreateModalDialog($"Review Exception #{evt.SecurityEventId} — {evt.EventType}", 440, 260);
        var statusCombo = new ComboBox { Location = new Point(20, 44), Width = 396, DropDownStyle = ComboBoxStyle.DropDownList };
        statusCombo.Items.AddRange(new object[] { "Under Review", "Resolved", "Escalated", "Dismissed" });
        statusCombo.SelectedIndex = 1;
        var notesBox = new TextBox { Location = new Point(20, 98), Width = 396, Height = 64, Multiline = true, PlaceholderText = "Enter objective review notes..." };
        var saveBtn = XonitTheme.CreatePrimaryButton("Save Review Decision", 36);
        saveBtn.Location = new Point(20, 180);
        saveBtn.Width = 396;
        saveBtn.Click += async (_, _) =>
        {
            try
            {
                var nextStatus = (SecurityReviewStatus)(statusCombo.SelectedIndex + 2);
                await _services.LossPrevention.ReviewEventAsync(evt.SecurityEventId, nextStatus, _currentUser.UserId, notesBox.Text.Trim());
                dlg.DialogResult = DialogResult.OK;
                dlg.Close();
            }
            catch (Exception ex) { MessageBox.Show(ex.Message, "Review Error", MessageBoxButtons.OK, MessageBoxIcon.Warning); }
        };

        dlg.Controls.AddRange(new Control[]
        {
            XonitTheme.CreateFieldLabel("REVIEW STATUS", 20, 22), statusCombo,
            XonitTheme.CreateFieldLabel("REVIEW NOTES", 20, 76), notesBox,
            saveBtn
        });
        if (dlg.ShowDialog(this) == DialogResult.OK) await LoadAsync();
    }
}
