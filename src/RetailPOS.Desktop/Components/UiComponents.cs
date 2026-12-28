using System.Drawing;

namespace RetailPOS.Desktop.Components;

public sealed record NavItem(string Key, string Label, string ShortIcon, string Group = "GENERAL");

/// <summary>
/// Collapsible V2 sidebar supporting all 12 modules (expanded 228px / compact 64px).
/// </summary>
public sealed class AppSidebar : Panel
{
    private const int ExpandedWidth = 216;
    private const int CompactWidth = 64;

    private readonly PictureBox _brandLogo;
    private readonly Label _brandTitle;
    private readonly Label _brandSub;
    private readonly Button _toggleBtn;
    private readonly Button _lockBtn;
    private readonly FlowLayoutPanel _navPanel;
    private readonly Dictionary<string, (Button Button, NavItem Item)> _buttons = new();
    private readonly List<(string Group, Label Header)> _groupHeaders = new();
    private bool _isCompact;
    private string _activeKey = "dashboard";

    public event Action<string, string>? NavigationRequested;
    public event Action? LockRequested;

    public AppSidebar(IReadOnlyList<NavItem> items)
    {
        Dock = DockStyle.Left;
        Width = ExpandedWidth;
        BackColor = XonitTheme.DarkNavy;
        XonitTheme.EnableDoubleBuffering(this);

        // Fixed top brand header
        var brandHeader = new Panel
        {
            Dock = DockStyle.Top,
            Height = 60,
            BackColor = XonitTheme.DarkNavy
        };

        _brandLogo = new PictureBox
        {
            Image = XonitTheme.AppLogo,
            SizeMode = PictureBoxSizeMode.Zoom,
            Location = new Point(12, 14),
            Size = new Size(32, 32),
            BackColor = Color.Transparent
        };

        _brandTitle = new Label
        {
            Text = "XONIT POS",
            ForeColor = Color.White,
            Font = new Font("Segoe UI", 11.5f, FontStyle.Bold),
            Location = new Point(50, 12),
            AutoSize = true
        };
        _brandSub = new Label
        {
            Text = $"Desktop · v{XonitTheme.AppVersion}",
            ForeColor = Color.FromArgb(161, 161, 170),
            Font = XonitTheme.SmallFont,
            Location = new Point(50, 33),
            AutoSize = true
        };

        _toggleBtn = new Button
        {
            Text = "«",
            Size = new Size(34, 34),
            Location = new Point(ExpandedWidth - 42, 13),
            FlatStyle = FlatStyle.Flat,
            ForeColor = Color.FromArgb(212, 212, 216),
            BackColor = XonitTheme.NavHover,
            Cursor = Cursors.Hand,
            Font = new Font("Segoe UI", 11f, FontStyle.Bold),
            AccessibleName = "Toggle sidebar width"
        };
        _toggleBtn.FlatAppearance.BorderSize = 0;
        _toggleBtn.Click += (_, _) => ToggleCompact();

        brandHeader.Controls.Add(_brandLogo);
        brandHeader.Controls.Add(_brandTitle);
        brandHeader.Controls.Add(_brandSub);
        brandHeader.Controls.Add(_toggleBtn);

        // Dock-Fill vertically scrollable nav container (never overlaps Lock button!)
        _navPanel = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.TopDown,
            WrapContents = false,
            AutoScroll = true,
            Padding = new Padding(8, 4, 8, 8),
            BackColor = XonitTheme.DarkNavy
        };
        XonitTheme.EnableDoubleBuffering(_navPanel);
        _navPanel.SizeChanged += (_, _) => UpdateNavButtonWidths();
        _navPanel.MouseEnter += (_, _) => { if (!_navPanel.Focused) _navPanel.Focus(); };

        var toolTip = new ToolTip();
        string? lastGroup = null;
        foreach (var item in items)
        {
            if (!string.Equals(lastGroup, item.Group, StringComparison.Ordinal))
            {
                lastGroup = item.Group;
                var groupHeader = new Label
                {
                    Text = item.Group.ToUpperInvariant(),
                    ForeColor = Color.FromArgb(113, 113, 122),
                    Font = new Font("Segoe UI", 7.75f, FontStyle.Bold),
                    Size = new Size(ExpandedWidth - 16, 22),
                    Padding = new Padding(10, 8, 0, 0),
                    Margin = new Padding(0, _groupHeaders.Count == 0 ? 2 : 6, 0, 2),
                    BackColor = XonitTheme.DarkNavy
                };
                _navPanel.Controls.Add(groupHeader);
                _groupHeaders.Add((item.Group, groupHeader));
            }

            var btn = new Button
            {
                Text = string.Empty,
                Tag = item.Key,
                Size = new Size(ExpandedWidth - 16, TouchMetrics.NavItemHeight),
                Margin = new Padding(0, 0, 0, 2),
                FlatStyle = FlatStyle.Flat,
                ForeColor = Color.FromArgb(244, 244, 245),
                BackColor = XonitTheme.DarkNavy,
                Font = new Font("Segoe UI", 10.25f, FontStyle.Regular),
                Cursor = Cursors.Hand
            };
            btn.FlatAppearance.BorderSize = 0;
            btn.FlatAppearance.MouseOverBackColor = XonitTheme.NavHover;
            var capturedItem = item;
            btn.Paint += (s, pe) =>
            {
                if (s is not Button b) return;
                pe.Graphics.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
                var fg = b.ForeColor;
                if (_isCompact)
                {
                    TextRenderer.DrawText(pe.Graphics, capturedItem.ShortIcon, new Font("Segoe UI Symbol", 12f, FontStyle.Regular),
                        b.ClientRectangle, fg, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
                }
                else
                {
                    var iconRect = new Rectangle(12, 0, 28, b.Height);
                    var labelRect = new Rectangle(46, 0, b.Width - 54, b.Height);
                    TextRenderer.DrawText(pe.Graphics, capturedItem.ShortIcon, new Font("Segoe UI Symbol", 11f, FontStyle.Regular),
                        iconRect, fg, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
                    TextRenderer.DrawText(pe.Graphics, capturedItem.Label, b.Font,
                        labelRect, fg, TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
                }
            };
            btn.Click += (_, _) => NavigationRequested?.Invoke(item.Key, item.Label);
            toolTip.SetToolTip(btn, item.Label);
            _navPanel.Controls.Add(btn);
            _buttons[item.Key] = (btn, item);
        }

        _lockBtn = new Button
        {
            Text = "⊗  Lock Terminal",
            Dock = DockStyle.Bottom,
            Height = 42,
            FlatStyle = FlatStyle.Flat,
            BackColor = XonitTheme.NavHover,
            ForeColor = Color.White,
            Font = new Font("Segoe UI", 9.5f, FontStyle.Bold),
            Cursor = Cursors.Hand,
            AccessibleName = "Lock Terminal"
        };
        _lockBtn.FlatAppearance.BorderSize = 0;
        _lockBtn.Click += (_, _) => LockRequested?.Invoke();

        // WinForms dock order: last added docks FIRST
        Controls.Add(_navPanel);
        Controls.Add(brandHeader);
        Controls.Add(_lockBtn);
    }

    private void UpdateNavButtonWidths()
    {
        var btnWidth = Math.Max(48, _navPanel.ClientSize.Width - _navPanel.Padding.Horizontal);
        foreach (var (_, entry) in _buttons)
        {
            if (entry.Button.Width != btnWidth)
                entry.Button.Width = btnWidth;
        }
    }

    /// <summary>
    /// Restricts visible sidebar navigation items for RBAC (pass null to allow all items).
    /// Automatically hides group headers when all items in a group are hidden.
    /// </summary>
    public void ApplyAllowedKeys(ISet<string>? allowedKeys)
    {
        _navPanel.SuspendLayout();
        foreach (var (k, entry) in _buttons)
            entry.Button.Visible = allowedKeys is null || allowedKeys.Contains(k);
        foreach (var (group, header) in _groupHeaders)
        {
            header.Visible = !_isCompact && _buttons.Values.Any(v =>
                string.Equals(v.Item.Group, group, StringComparison.Ordinal) && v.Button.Visible);
        }
        _navPanel.ResumeLayout();
    }

    public void SetActive(string key)
    {
        _activeKey = key;
        foreach (var (k, entry) in _buttons)
        {
            var active = k == key;
            entry.Button.BackColor = active ? XonitTheme.Primary : XonitTheme.DarkNavy;
            entry.Button.Font = active ? XonitTheme.BodyBoldFont : XonitTheme.BodyFont;
        }
    }

    private void ToggleCompact()
    {
        _isCompact = !_isCompact;
        SuspendLayout();
        Width = _isCompact ? CompactWidth : ExpandedWidth;
        _brandLogo.Visible = !_isCompact;
        _brandTitle.Visible = !_isCompact;
        _brandSub.Visible = !_isCompact;
        foreach (var (group, header) in _groupHeaders)
        {
            header.Visible = !_isCompact && _buttons.Values.Any(v =>
                string.Equals(v.Item.Group, group, StringComparison.Ordinal) && v.Button.Visible);
        }
        _toggleBtn.Text = _isCompact ? "»" : "«";
        _toggleBtn.Location = new Point(_isCompact ? 16 : ExpandedWidth - 52, 14);
        _lockBtn.Text = _isCompact ? "⊗" : "⊗  Lock Terminal";

        UpdateNavButtonWidths();
        foreach (var (_, entry) in _buttons)
        {
            entry.Button.Height = TouchMetrics.NavItemHeight;
            entry.Button.Invalidate();
        }
        SetActive(_activeKey);
        ResumeLayout();
    }
}

/// <summary>
/// Non-blocking dismissible notification banner with auto-hide timer.
/// </summary>
public sealed class ToastNotification : Panel
{
    private readonly Label _messageLabel;
    private readonly System.Windows.Forms.Timer _hideTimer;

    public ToastNotification()
    {
        Dock = DockStyle.Top;
        Height = 46;
        Visible = false;
        Padding = new Padding(16, 0, 12, 0);
        BackColor = XonitTheme.PrimarySoft;

        _messageLabel = new Label
        {
            Dock = DockStyle.Fill,
            Font = new Font("Segoe UI", 10f, FontStyle.Bold),
            ForeColor = XonitTheme.Primary,
            TextAlign = ContentAlignment.MiddleLeft
        };

        var closeBtn = new Button
        {
            Text = "×",
            Dock = DockStyle.Right,
            Width = 48,
            FlatStyle = FlatStyle.Flat,
            Font = new Font("Segoe UI", 14f, FontStyle.Bold),
            ForeColor = XonitTheme.TextSecondary,
            Cursor = Cursors.Hand
        };
        closeBtn.FlatAppearance.BorderSize = 0;
        closeBtn.Click += (_, _) => Visible = false;

        Controls.Add(_messageLabel);
        Controls.Add(closeBtn);

        _hideTimer = new System.Windows.Forms.Timer { Interval = 4000 };
        _hideTimer.Tick += (_, _) =>
        {
            _hideTimer.Stop();
            Visible = false;
        };
    }

    public void ShowMessage(string message, bool isError = false, bool isSuccess = false)
    {
        _messageLabel.Text = message;
        if (isError)
        {
            BackColor = XonitTheme.DangerSoft;
            _messageLabel.ForeColor = XonitTheme.Danger;
        }
        else if (isSuccess)
        {
            BackColor = XonitTheme.SuccessSoft;
            _messageLabel.ForeColor = XonitTheme.SuccessText;
        }
        else
        {
            BackColor = XonitTheme.PrimarySoft;
            _messageLabel.ForeColor = XonitTheme.Primary;
        }
        Visible = true;
        _hideTimer.Stop();
        _hideTimer.Start();
    }
}

/// <summary>
/// Clean centered empty / roadmap state card used for unpopulated lists or upcoming V2 modules.
/// </summary>
public sealed class EmptyState : Panel
{
    public EmptyState(string title, string description, string? actionText = null, Action? onAction = null)
    {
        Dock = DockStyle.Fill;
        BackColor = XonitTheme.Background;

        var card = XonitTheme.CreateCard(new Padding(32));
        card.Size = new Size(480, 210);

        var titleLbl = new Label
        {
            Text = title,
            Font = XonitTheme.HeadingFont,
            ForeColor = XonitTheme.TextPrimary,
            Location = new Point(28, 28),
            Size = new Size(424, 28)
        };
        var descLbl = new Label
        {
            Text = description,
            Font = XonitTheme.BodyFont,
            ForeColor = XonitTheme.TextSecondary,
            Location = new Point(28, 66),
            Size = new Size(424, 68)
        };

        card.Controls.Add(titleLbl);
        card.Controls.Add(descLbl);

        if (!string.IsNullOrWhiteSpace(actionText) && onAction is not null)
        {
            var btn = XonitTheme.CreatePrimaryButton(actionText, 36);
            btn.Location = new Point(28, 146);
            btn.Width = 210;
            btn.Click += (_, _) => onAction();
            card.Controls.Add(btn);
        }

        Controls.Add(card);
        Resize += (_, _) => CenterCard(card);
        LoadCenter(card);
    }

    private void LoadCenter(Panel card) => CenterCard(card);
    private void CenterCard(Panel card)
    {
        card.Left = Math.Max(12, (Width - card.Width) / 2);
        card.Top = Math.Max(12, (Height - card.Height) / 2);
    }
}

/// <summary>
/// Reusable date-range preset bar (Today, Yesterday, This Week, This Month, Custom).
/// </summary>
public sealed class DateRangePresetBar : Panel
{
    private readonly ComboBox _presetCombo;
    private readonly DateTimePicker _fromPicker;
    private readonly DateTimePicker _toPicker;
    private bool _suppressEvent;

    public DateTime FromDate => _fromPicker.Value.Date;
    public DateTime ToDate => _toPicker.Value.Date;

    public event Action<DateTime, DateTime>? RangeChanged;

    public DateRangePresetBar(int initialPresetIndex = 0)
    {
        Dock = DockStyle.Top;
        Height = 52;
        BackColor = XonitTheme.Surface;
        Padding = new Padding(12, 10, 12, 10);
        XonitTheme.EnableDoubleBuffering(this);
        Paint += (_, e) =>
        {
            using var pen = new Pen(XonitTheme.Border, 1f);
            e.Graphics.DrawRectangle(pen, 0, 0, Width - 1, Height - 1);
        };

        _presetCombo = new ComboBox { Location = new Point(14, 13), Width = 140, DropDownStyle = ComboBoxStyle.DropDownList };
        _presetCombo.Items.AddRange(new object[] { "Today", "Yesterday", "This Week", "This Month", "Custom Range" });
        _fromPicker = new DateTimePicker { Location = new Point(214, 13), Width = 132, Format = DateTimePickerFormat.Short, Value = DateTime.Today };
        _toPicker = new DateTimePicker { Location = new Point(386, 13), Width = 132, Format = DateTimePickerFormat.Short, Value = DateTime.Today };

        var applyBtn = XonitTheme.CreatePrimaryButton("Apply", 28);
        applyBtn.Location = new Point(530, 11);
        applyBtn.Width = 86;
        applyBtn.Click += (_, _) => RaiseChanged();

        _presetCombo.SelectedIndexChanged += (_, _) =>
        {
            if (_suppressEvent) return;
            ApplyPreset(_presetCombo.SelectedIndex);
            RaiseChanged();
        };

        Controls.AddRange(new Control[]
        {
            _presetCombo,
            XonitTheme.CreateFieldLabel("FROM", 168, 17), _fromPicker,
            XonitTheme.CreateFieldLabel("TO", 358, 17), _toPicker,
            applyBtn
        });

        _suppressEvent = true;
        _presetCombo.SelectedIndex = initialPresetIndex;
        ApplyPreset(initialPresetIndex);
        _suppressEvent = false;
    }

    private void ApplyPreset(int idx)
    {
        var today = DateTime.Today;
        switch (idx)
        {
            case 0: // Today
                _fromPicker.Value = today;
                _toPicker.Value = today;
                break;
            case 1: // Yesterday
                _fromPicker.Value = today.AddDays(-1);
                _toPicker.Value = today.AddDays(-1);
                break;
            case 2: // This Week (Monday start)
                var diff = (7 + (today.DayOfWeek - DayOfWeek.Monday)) % 7;
                _fromPicker.Value = today.AddDays(-diff);
                _toPicker.Value = today;
                break;
            case 3: // This Month
                _fromPicker.Value = new DateTime(today.Year, today.Month, 1);
                _toPicker.Value = today;
                break;
        }
    }

    private void RaiseChanged() => RangeChanged?.Invoke(FromDate, ToDate);
}

/// <summary>
/// Reusable pagination footer for large catalogs & tables.
/// </summary>
public sealed class PaginationControl : Panel
{
    private readonly Button _prevBtn;
    private readonly Button _nextBtn;
    private readonly Label _infoLabel;

    public event Action? PreviousClicked;
    public event Action? NextClicked;

    public PaginationControl()
    {
        Dock = DockStyle.Bottom;
        Height = 56;
        BackColor = XonitTheme.Surface;
        Padding = new Padding(12, 6, 12, 6);
        Paint += (_, e) =>
        {
            using var pen = new Pen(XonitTheme.Border, 1f);
            e.Graphics.DrawRectangle(pen, 0, 0, Width - 1, Height - 1);
        };

        _prevBtn = XonitTheme.CreateSecondaryButton("‹ Previous", 42);
        _prevBtn.Location = new Point(12, 7);
        _prevBtn.Width = 124;
        _prevBtn.Click += (_, _) => PreviousClicked?.Invoke();

        _infoLabel = new Label
        {
            Text = "Page 1 of 1",
            Location = new Point(148, 18),
            AutoSize = true,
            ForeColor = XonitTheme.TextSecondary,
            Font = XonitTheme.BodyBoldFont
        };

        _nextBtn = XonitTheme.CreateSecondaryButton("Next ›", 42);
        _nextBtn.Location = new Point(386, 7);
        _nextBtn.Width = 116;
        _nextBtn.Click += (_, _) => NextClicked?.Invoke();

        Controls.AddRange(new Control[] { _prevBtn, _infoLabel, _nextBtn });
    }

    public void UpdateState(int page, int totalPages, int totalCount, string noun = "items")
    {
        _infoLabel.Text = $"Page {page} of {Math.Max(1, totalPages)} ({totalCount:N0} {noun})";
        _prevBtn.Enabled = page > 1;
        _nextBtn.Enabled = page < Math.Max(1, totalPages);
    }
}

/// <summary>
/// Lightweight native GDI+ bar chart for daily sales trends (zero external chart dependencies).
/// </summary>
public sealed class SalesTrendChart : Control
{
    private IReadOnlyList<(string Label, long ValueMinor)> _points = Array.Empty<(string, long)>();

    public SalesTrendChart()
    {
        DoubleBuffered = true;
        BackColor = XonitTheme.Surface;
        Font = XonitTheme.SmallFont;
        ResizeRedraw = true;
    }

    public void SetData(IReadOnlyList<(string Label, long ValueMinor)> points)
    {
        _points = points;
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        var g = e.Graphics;
        g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        g.Clear(BackColor);

        if (_points.Count == 0)
        {
            using var brush = new SolidBrush(XonitTheme.TextSecondary);
            var msg = "No sales data for the selected date range.";
            var size = g.MeasureString(msg, Font);
            g.DrawString(msg, Font, brush, (Width - size.Width) / 2f, (Height - size.Height) / 2f);
            return;
        }

        const int padLeft = 18;
        const int padRight = 18;
        const int padTop = 26;
        const int padBottom = 30;
        var plotW = Math.Max(10, Width - padLeft - padRight);
        var plotH = Math.Max(10, Height - padTop - padBottom);
        var maxVal = Math.Max(1L, _points.Max(p => Math.Max(0L, p.ValueMinor)));

        using var axisPen = new Pen(XonitTheme.Border, 1f);
        g.DrawLine(axisPen, padLeft, padTop + plotH, padLeft + plotW, padTop + plotH);

        var slotW = (float)plotW / _points.Count;
        var barW = Math.Clamp(slotW * 0.62f, 6f, 44f);
        using var barBrush = new SolidBrush(XonitTheme.Primary);
        using var textBrush = new SolidBrush(XonitTheme.TextSecondary);
        using var valBrush = new SolidBrush(XonitTheme.TextPrimary);

        for (var i = 0; i < _points.Count; i++)
        {
            var (label, val) = _points[i];
            var h = (float)Math.Max(0L, val) / maxVal * plotH;
            var x = padLeft + i * slotW + (slotW - barW) / 2f;
            var y = padTop + plotH - h;

            g.FillRectangle(barBrush, x, y, barW, Math.Max(2f, h));

            // Show date label cleanly without clutter
            var showEvery = _points.Count > 14 ? (int)Math.Ceiling(_points.Count / 10.0) : 1;
            if (i % showEvery == 0 || i == _points.Count - 1)
            {
                var shortLabel = label.Length >= 10 ? label[5..] : label;
                var lw = g.MeasureString(shortLabel, Font).Width;
                g.DrawString(shortLabel, Font, textBrush, x + (barW - lw) / 2f, padTop + plotH + 6);
            }

            if (_points.Count <= 10 && val > 0)
            {
                var vText = (val / 100m).ToString("N0");
                var vw = g.MeasureString(vText, Font).Width;
                g.DrawString(vText, Font, valBrush, x + (barW - vw) / 2f, Math.Max(4, y - 16));
            }
        }
    }
}
