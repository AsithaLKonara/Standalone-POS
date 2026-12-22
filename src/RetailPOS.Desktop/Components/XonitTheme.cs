using System.Drawing;

namespace RetailPOS.Desktop.Components;

/// <summary>
/// XONIT Retail POS design system (Minimalism & Swiss Style, light-only, dense dashboard 8/10).
/// Keeps high contrast (>= 4.5:1), clear focus states, and lightweight native WinForms rendering.
/// </summary>
public static class XonitTheme
{
    // Brand & Neutral Palette (Plan.md §11 + ui-ux-pro-max contrast refinements)
    public static readonly Color Primary = ColorTranslator.FromHtml("#155EEF");
    public static readonly Color PrimaryHover = ColorTranslator.FromHtml("#124ECC");
    public static readonly Color PrimarySoft = ColorTranslator.FromHtml("#EFF4FF");
    public static readonly Color DarkNavy = ColorTranslator.FromHtml("#102A56");
    public static readonly Color NavHover = ColorTranslator.FromHtml("#1B3B73");
    public static readonly Color Background = ColorTranslator.FromHtml("#F7F9FC");
    public static readonly Color Surface = ColorTranslator.FromHtml("#FFFFFF");
    public static readonly Color SurfaceMuted = ColorTranslator.FromHtml("#F2F4F7");
    public static readonly Color TextPrimary = ColorTranslator.FromHtml("#172033");
    public static readonly Color TextSecondary = ColorTranslator.FromHtml("#475467"); // Higher contrast than #667085
    public static readonly Color Success = ColorTranslator.FromHtml("#067647");
    public static readonly Color SuccessSoft = ColorTranslator.FromHtml("#ECFDF3");
    public static readonly Color Warning = ColorTranslator.FromHtml("#B54708");
    public static readonly Color WarningSoft = ColorTranslator.FromHtml("#FFFAEB");
    public static readonly Color Danger = ColorTranslator.FromHtml("#B42318");
    public static readonly Color DangerSoft = ColorTranslator.FromHtml("#FEF3F2");
    public static readonly Color Border = ColorTranslator.FromHtml("#E4E7EC");
    public static readonly Color BorderStrong = ColorTranslator.FromHtml("#D0D5DD");

    // Typography hierarchy
    public static readonly Font TitleFont = new("Segoe UI", 16f, FontStyle.Bold);
    public static readonly Font HeadingFont = new("Segoe UI", 13.5f, FontStyle.Bold);
    public static readonly Font SubheadingFont = new("Segoe UI", 10.5f, FontStyle.Bold);
    public static readonly Font BodyFont = new("Segoe UI", 9.5f, FontStyle.Regular);
    public static readonly Font BodyBoldFont = new("Segoe UI", 9.5f, FontStyle.Bold);
    public static readonly Font SmallFont = new("Segoe UI", 8.5f, FontStyle.Regular);
    public static readonly Font SmallBoldFont = new("Segoe UI", 8.5f, FontStyle.Bold);
    public static readonly Font TotalDisplayFont = new("Segoe UI", 24f, FontStyle.Bold);
    public static readonly Font MonoFont = new("Consolas", 9.5f, FontStyle.Regular);

    public static Button CreatePrimaryButton(string text, int height = 36)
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

    public static Button CreateSecondaryButton(string text, int height = 36)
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

    public static Button CreateDangerButton(string text, int height = 36)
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
        btn.FlatAppearance.MouseOverBackColor = ColorTranslator.FromHtml("#FEE4E2");
        return btn;
    }

    public static Panel CreateCard(Padding? padding = null)
    {
        var panel = new Panel
        {
            BackColor = Surface,
            Padding = padding ?? new Padding(16)
        };
        panel.Paint += (_, e) =>
        {
            using var pen = new Pen(Border, 1f);
            e.Graphics.DrawRectangle(pen, 0, 0, panel.Width - 1, panel.Height - 1);
        };
        return panel;
    }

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
            ColumnHeadersBorderStyle = DataGridViewHeaderBorderStyle.None,
            ColumnHeadersHeight = 38,
            RowTemplate = { Height = 36 },
            Font = BodyFont
        };

        grid.ColumnHeadersDefaultCellStyle = new DataGridViewCellStyle
        {
            BackColor = SurfaceMuted,
            ForeColor = TextSecondary,
            Font = SmallBoldFont,
            Alignment = DataGridViewContentAlignment.MiddleLeft,
            Padding = new Padding(8, 0, 8, 0),
            SelectionBackColor = SurfaceMuted,
            SelectionForeColor = TextSecondary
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
            BackColor = ColorTranslator.FromHtml("#FAFBFD"),
            ForeColor = TextPrimary,
            SelectionBackColor = PrimarySoft,
            SelectionForeColor = DarkNavy
        };

        return grid;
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
        card.Paint += (_, e) =>
        {
            using var borderPen = new Pen(Border, 1f);
            e.Graphics.DrawRectangle(borderPen, 0, 0, card.Width - 1, card.Height - 1);
            using var accentBrush = new SolidBrush(accent);
            e.Graphics.FillRectangle(accentBrush, 0, 0, 4, card.Height);
        };

        var badge = new Label
        {
            Text = title.ToUpperInvariant(),
            Location = new Point(14, 12),
            AutoSize = true,
            ForeColor = TextSecondary,
            Font = new Font("Segoe UI", 7.5f, FontStyle.Bold)
        };

        valueLabel.Font = new Font("Segoe UI", 14.5f, FontStyle.Bold);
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
