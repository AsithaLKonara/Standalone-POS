using System.Drawing;
using System.Reflection;

namespace RetailPOS.Desktop.Components;

/// <summary>
/// XONIT POS 2.0 Design System (V2 Plan §6):
/// Primary #171717, Accent #2563EB, Success #16A34A, Danger #DC2626,
/// neutral light workspace, crisp borders, high contrast, and double-buffered native WinForms rendering.
/// </summary>
public static class XonitTheme
{
    // Brand & Semantic Palette (V2 Plan §6.1)
    public static readonly Color Primary = ColorTranslator.FromHtml("#2563EB");       // Accent royal blue for primary actions
    public static readonly Color PrimaryHover = ColorTranslator.FromHtml("#1D4ED8");
    public static readonly Color PrimarySoft = ColorTranslator.FromHtml("#EFF6FF");
    public static readonly Color DarkNavy = ColorTranslator.FromHtml("#171717");      // V2 Primary charcoal sidebar & strong text
    public static readonly Color NavHover = ColorTranslator.FromHtml("#262626");
    public static readonly Color Background = ColorTranslator.FromHtml("#F5F6F8");
    public static readonly Color Surface = ColorTranslator.FromHtml("#FFFFFF");
    public static readonly Color SurfaceMuted = ColorTranslator.FromHtml("#F0F2F5");
    public static readonly Color TextPrimary = ColorTranslator.FromHtml("#171717");
    public static readonly Color TextSecondary = ColorTranslator.FromHtml("#52525B"); // High contrast on white (>= 7:1)
    public static readonly Color Success = ColorTranslator.FromHtml("#16A34A");
    public static readonly Color SuccessText = ColorTranslator.FromHtml("#15803D");
    public static readonly Color SuccessSoft = ColorTranslator.FromHtml("#F0FDF4");
    public static readonly Color Warning = ColorTranslator.FromHtml("#B45309");
    public static readonly Color WarningSoft = ColorTranslator.FromHtml("#FFFBEB");
    public static readonly Color Danger = ColorTranslator.FromHtml("#DC2626");
    public static readonly Color DangerSoft = ColorTranslator.FromHtml("#FEF2F2");
    public static readonly Color Border = ColorTranslator.FromHtml("#E4E4E7");
    public static readonly Color BorderStrong = ColorTranslator.FromHtml("#D4D4D8");

    // Typography hierarchy (Segoe UI, tabular-friendly sizing)
    public static readonly Font TitleFont = new("Segoe UI", 16f, FontStyle.Bold);
    public static readonly Font HeadingFont = new("Segoe UI", 13f, FontStyle.Bold);
    public static readonly Font SubheadingFont = new("Segoe UI", 10.5f, FontStyle.Bold);
    public static readonly Font BodyFont = new("Segoe UI", 9.5f, FontStyle.Regular);
    public static readonly Font BodyBoldFont = new("Segoe UI", 9.5f, FontStyle.Bold);
    public static readonly Font SmallFont = new("Segoe UI", 8.5f, FontStyle.Regular);
    public static readonly Font SmallBoldFont = new("Segoe UI", 8.5f, FontStyle.Bold);
    public static readonly Font TotalDisplayFont = new("Segoe UI", 24f, FontStyle.Bold);
    public static readonly Font MonoFont = new("Consolas", 9.5f, FontStyle.Regular);

    private static readonly PropertyInfo? DoubleBufferedProp =
        typeof(Control).GetProperty("DoubleBuffered", BindingFlags.Instance | BindingFlags.NonPublic);

    private static readonly Lazy<Icon?> CachedAppIcon = new(() =>
    {
        try
        {
            using var stream = typeof(XonitTheme).Assembly.GetManifestResourceStream("RetailPOS.Desktop.Assets.xonit_icon.ico");
            if (stream is not null)
                return new Icon(stream);
        }
        catch { }

        try
        {
            var exePath = Environment.ProcessPath;
            if (!string.IsNullOrWhiteSpace(exePath) && File.Exists(exePath))
                return Icon.ExtractAssociatedIcon(exePath);
        }
        catch { }

        return null;
    });

    private static readonly Lazy<Image?> CachedAppLogo = new(() =>
    {
        try
        {
            using var stream = typeof(XonitTheme).Assembly.GetManifestResourceStream("RetailPOS.Desktop.Assets.xonit_logo.png");
            if (stream is not null)
            {
                using var temp = Image.FromStream(stream);
                return new Bitmap(temp);
            }
        }
        catch { }
        return null;
    });

    public static Icon? AppIcon => CachedAppIcon.Value;
    public static Image? AppLogo => CachedAppLogo.Value;
    public static string AppVersion =>
        typeof(XonitTheme).Assembly.GetName().Version?.ToString(3) ?? "5.1.1";

    public static void ApplyAppIcon(Form form)
    {
        if (AppIcon is not null)
            form.Icon = AppIcon;
    }

    public static void EnableDoubleBuffering(Control control)
    {
        try
        {
            DoubleBufferedProp?.SetValue(control, true);
        }
        catch
        {
            // Safe no-op if platform blocks non-public reflection.
        }
    }

    public static Button CreatePrimaryButton(string text, int height = TouchMetrics.MinTarget)
    {
        var btn = new Button
        {
            Text = text,
            BackColor = Primary,
            ForeColor = Color.White,
            FlatStyle = FlatStyle.Flat,
            Font = BodyBoldFont,
            Height = height,
            Cursor = Cursors.Hand,
            UseVisualStyleBackColor = false
        };
        btn.FlatAppearance.BorderSize = 0;
        btn.FlatAppearance.MouseOverBackColor = PrimaryHover;
        btn.FlatAppearance.MouseDownBackColor = DarkNavy;
        return btn;
    }

    public static Button CreateSecondaryButton(string text, int height = TouchMetrics.MinTarget)
    {
        var btn = new Button
        {
            Text = text,
            BackColor = Surface,
            ForeColor = TextPrimary,
            FlatStyle = FlatStyle.Flat,
            Font = BodyFont,
            Height = height,
            Cursor = Cursors.Hand,
            UseVisualStyleBackColor = false
        };
        btn.FlatAppearance.BorderColor = BorderStrong;
        btn.FlatAppearance.BorderSize = 1;
        btn.FlatAppearance.MouseOverBackColor = SurfaceMuted;
        btn.FlatAppearance.MouseDownBackColor = Border;
        return btn;
    }

    public static Button CreateDangerButton(string text, int height = TouchMetrics.MinTarget)
    {
        var btn = new Button
        {
            Text = text,
            BackColor = DangerSoft,
            ForeColor = Danger,
            FlatStyle = FlatStyle.Flat,
            Font = BodyBoldFont,
            Height = height,
            Cursor = Cursors.Hand,
            UseVisualStyleBackColor = false
        };
        btn.FlatAppearance.BorderColor = Danger;
        btn.FlatAppearance.BorderSize = 1;
        btn.FlatAppearance.MouseOverBackColor = ColorTranslator.FromHtml("#FEE2E2");
        return btn;
    }

    public static Panel CreateCard(Padding? padding = null)
    {
        var panel = new Panel
        {
            BackColor = Surface,
            Padding = padding ?? new Padding(16)
        };
        EnableDoubleBuffering(panel);
        panel.Paint += (_, e) =>
        {
            using var pen = new Pen(Border, 1f);
            e.Graphics.DrawRectangle(pen, 0, 0, panel.Width - 1, panel.Height - 1);
        };
        return panel;
    }

    public static Label CreateStatusBadge(string text, Color foreground, Color background) => new()
    {
        Text = $"  {text}  ",
        ForeColor = foreground,
        BackColor = background,
        Font = SmallBoldFont,
        AutoSize = true,
        Padding = new Padding(4, 3, 4, 3),
        TextAlign = ContentAlignment.MiddleCenter
    };

    public static DataGridView CreateStyledGrid()
    {
        var grid = new DataGridView
        {
            Dock = DockStyle.Fill,
            BackgroundColor = Surface,
            BorderStyle = BorderStyle.None,
            CellBorderStyle = DataGridViewCellBorderStyle.SingleHorizontal,
            GridColor = Border,
            AllowUserToAddRows = false,
            AllowUserToDeleteRows = false,
            AllowUserToResizeRows = false,
            ReadOnly = true,
            SelectionMode = DataGridViewSelectionMode.FullRowSelect,
            MultiSelect = false,
            AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill,
            RowHeadersVisible = false,
            EnableHeadersVisualStyles = false,
            ColumnHeadersBorderStyle = DataGridViewHeaderBorderStyle.Single,
            ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.DisableResizing,
            ColumnHeadersHeight = 38,
            RowTemplate = { Height = 34 },
            Font = new Font("Segoe UI", 9.25f, FontStyle.Regular)
        };
        EnableDoubleBuffering(grid);

        grid.ColumnHeadersDefaultCellStyle = new DataGridViewCellStyle
        {
            BackColor = ColorTranslator.FromHtml("#E5EAF0"),
            ForeColor = DarkNavy,
            Font = new Font("Segoe UI", 9f, FontStyle.Bold),
            Alignment = DataGridViewContentAlignment.MiddleLeft,
            WrapMode = DataGridViewTriState.True,
            Padding = new Padding(6, 4, 6, 4),
            SelectionBackColor = ColorTranslator.FromHtml("#E5EAF0"),
            SelectionForeColor = DarkNavy
        };

        grid.DefaultCellStyle = new DataGridViewCellStyle
        {
            BackColor = Surface,
            ForeColor = TextPrimary,
            SelectionBackColor = PrimarySoft,
            SelectionForeColor = DarkNavy,
            Padding = new Padding(8, 0, 8, 0),
            Font = BodyFont
        };

        grid.AlternatingRowsDefaultCellStyle = new DataGridViewCellStyle
        {
            BackColor = ColorTranslator.FromHtml("#FAFAFB"),
            ForeColor = TextPrimary,
            SelectionBackColor = PrimarySoft,
            SelectionForeColor = DarkNavy
        };

        return grid;
    }

    /// <summary>
    /// Attaches a clean, centered empty-state message overlay that automatically displays when a grid has zero rows.
    /// </summary>
    public static void AttachEmptyState(DataGridView grid, string message)
    {
        var overlay = new Label
        {
            Text = message,
            Font = BodyFont,
            ForeColor = TextSecondary,
            BackColor = Surface,
            TextAlign = ContentAlignment.MiddleCenter,
            Dock = DockStyle.Fill,
            Visible = false,
            Padding = new Padding(24)
        };

        void Sync()
        {
            var isEmpty = grid.Rows.Count == 0;
            overlay.Visible = isEmpty;
            if (isEmpty) overlay.BringToFront();
        }

        grid.ParentChanged += (_, _) =>
        {
            if (grid.Parent is not null && overlay.Parent != grid.Parent)
            {
                grid.Parent.Controls.Add(overlay);
                Sync();
            }
        };
        if (grid.Parent is not null)
        {
            grid.Parent.Controls.Add(overlay);
            Sync();
        }
        grid.RowsAdded += (_, _) => Sync();
        grid.RowsRemoved += (_, _) => Sync();
    }

    /// <summary>
    /// Right-aligns numeric/currency columns for fast desktop visual scanning.
    /// </summary>
    public static void RightAlignColumns(DataGridView grid, params string[] columnNames)
    {
        foreach (var name in columnNames)
        {
            if (grid.Columns[name] is { } col)
            {
                col.DefaultCellStyle.Alignment = DataGridViewContentAlignment.MiddleRight;
                col.HeaderCell.Style.Alignment = DataGridViewContentAlignment.MiddleRight;
            }
        }
    }

    public static Panel CreateKpiCard(string title, Label valueLabel, Color accent, Color softBg, int width = 185, int height = 84)
    {
        var card = new Panel
        {
            Width = width,
            Height = height,
            BackColor = Surface,
            Margin = new Padding(0, 0, 10, 8),
            Padding = new Padding(14, 12, 14, 10)
        };
        EnableDoubleBuffering(card);
        card.Paint += (_, e) =>
        {
            using var borderPen = new Pen(Border, 1f);
            e.Graphics.DrawRectangle(borderPen, 0, 0, card.Width - 1, card.Height - 1);
            using var accentBrush = new SolidBrush(accent);
            e.Graphics.FillRectangle(accentBrush, 0, 0, 3, card.Height);
        };

        var badge = new Label
        {
            Text = title.ToUpperInvariant(),
            Location = new Point(14, 12),
            AutoSize = true,
            ForeColor = TextSecondary,
            Font = new Font("Segoe UI", 8f, FontStyle.Bold)
        };

        valueLabel.Font = new Font("Segoe UI", 14f, FontStyle.Bold);
        valueLabel.ForeColor = accent;
        valueLabel.Location = new Point(14, 36);
        valueLabel.AutoSize = true;
        valueLabel.Text = "-";

        card.Controls.Add(badge);
        card.Controls.Add(valueLabel);
        card.Tag = softBg;
        return card;
    }

    public static Label CreateFieldLabel(string text, int x, int y) => new()
    {
        Text = text,
        Location = new Point(x, y),
        AutoSize = true,
        ForeColor = TextSecondary,
        Font = SmallBoldFont
    };

    public static Form CreateModalDialog(string title, int width, int height) => new()
    {
        Text = title,
        ClientSize = new Size(width, height),
        StartPosition = FormStartPosition.CenterParent,
        FormBorderStyle = FormBorderStyle.FixedDialog,
        MaximizeBox = false,
        MinimizeBox = false,
        BackColor = Background,
        Font = BodyFont
    };
}
