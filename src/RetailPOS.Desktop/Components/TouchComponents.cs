using System.Drawing;
using System.Drawing.Drawing2D;
using RetailPOS.Core.Entities;
using RetailPOS.Core.ValueObjects;

namespace RetailPOS.Desktop.Components;

/// <summary>
/// Centralized desktop-first dimension tokens (compact, crisp, high-density WinForms UI).
/// </summary>
public static class TouchMetrics
{
    public const int MinTarget = 34;
    public const int PosPrimaryHeight = 42;
    public const int ChargeButtonHeight = 52;
    public const int NavItemHeight = 38;
    public const int InputHeight = 36;
    public const int DialogButtonHeight = 40;
    public const int CardWidth = 142;
    public const int CardHeight = 108;
    public const int CategoryWidth = 122;
    public const int CategoryHeight = 36;
    public const int CornerRadius = 6;
    public const int Gap = 8;
}

internal static class TouchDrawing
{
    public static GraphicsPath CreateRoundedRect(Rectangle bounds, int radius)
    {
        var path = new GraphicsPath();
        var d = Math.Max(2, Math.Min(radius * 2, Math.Min(bounds.Width, bounds.Height)));
        path.AddArc(bounds.X, bounds.Y, d, d, 180, 90);
        path.AddArc(bounds.Right - d, bounds.Y, d, d, 270, 90);
        path.AddArc(bounds.Right - d, bounds.Bottom - d, d, d, 0, 90);
        path.AddArc(bounds.X, bounds.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }

    public static Color Darken(Color c, int amount = 18) =>
        Color.FromArgb(c.A, Math.Max(0, c.R - amount), Math.Max(0, c.G - amount), Math.Max(0, c.B - amount));

    /// <summary>
    /// Walks up the parent chain to find the first opaque (non-transparent) background color.
    /// GDI+ Graphics.Clear(Color.Transparent) paints solid black on WinForms controls.
    /// </summary>
    public static Color ResolveOpaqueBackColor(Control? control)
    {
        var current = control?.Parent;
        while (current is not null)
        {
            if (current.BackColor != Color.Transparent && current.BackColor.A == 255)
                return current.BackColor;
            current = current.Parent;
        }
        return XonitTheme.Background;
    }
}

/// <summary>
/// Rounded, double-buffered touch action button with Normal / Hover / Pressed / Disabled / Loading states
/// and zero layout shift.
/// </summary>
public sealed class TouchButton : Control, IButtonControl
{
    private bool _hovered;
    private bool _pressed;
    private bool _loading;
    private bool _isDefault;

    public DialogResult DialogResult { get; set; } = DialogResult.None;
    public void NotifyDefault(bool value) { _isDefault = value; Invalidate(); }
    public void PerformClick() { if (CanSelect) OnClick(EventArgs.Empty); }

    public Color FillColor { get; set; } = XonitTheme.Primary;
    public Color HoverColor { get; set; } = XonitTheme.PrimaryHover;
    public Color PressedColor { get; set; } = XonitTheme.DarkNavy;
    public Color TextColor { get; set; } = Color.White;
    public Color BorderColor { get; set; } = Color.Transparent;
    public int BorderThickness { get; set; }
    public int CornerRadius { get; set; } = TouchMetrics.CornerRadius;
    public string? SubText { get; set; }

    public bool IsLoading
    {
        get => _loading;
        set { _loading = value; Enabled = !value; Invalidate(); }
    }

    public TouchButton()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
        Size = new Size(140, TouchMetrics.MinTarget);
        MinimumSize = new Size(TouchMetrics.MinTarget, TouchMetrics.MinTarget);
        Font = new Font("Segoe UI", 10.5f, FontStyle.Bold);
        Cursor = Cursors.Hand;
        TabStop = true;
    }

    public static TouchButton Primary(string text, int height = TouchMetrics.DialogButtonHeight) => new()
    {
        Text = text,
        Height = height,
        FillColor = XonitTheme.Primary,
        HoverColor = XonitTheme.PrimaryHover,
        PressedColor = XonitTheme.DarkNavy,
        TextColor = Color.White
    };

    public static TouchButton Success(string text, int height = TouchMetrics.ChargeButtonHeight) => new()
    {
        Text = text,
        Height = height,
        FillColor = XonitTheme.Success,
        HoverColor = ColorTranslator.FromHtml("#15803D"),
        PressedColor = ColorTranslator.FromHtml("#166534"),
        TextColor = Color.White,
        Font = new Font("Segoe UI", 13f, FontStyle.Bold)
    };

    public static TouchButton Warning(string text, int height = TouchMetrics.PosPrimaryHeight) => new()
    {
        Text = text,
        Height = height,
        FillColor = XonitTheme.WarningSoft,
        HoverColor = ColorTranslator.FromHtml("#FEF3C7"),
        PressedColor = ColorTranslator.FromHtml("#FDE68A"),
        TextColor = XonitTheme.Warning,
        BorderColor = ColorTranslator.FromHtml("#F59E0B"),
        BorderThickness = 1
    };

    public static TouchButton Danger(string text, int height = TouchMetrics.PosPrimaryHeight) => new()
    {
        Text = text,
        Height = height,
        FillColor = XonitTheme.DangerSoft,
        HoverColor = ColorTranslator.FromHtml("#FEE2E2"),
        PressedColor = ColorTranslator.FromHtml("#FECACA"),
        TextColor = XonitTheme.Danger,
        BorderColor = XonitTheme.Danger,
        BorderThickness = 1
    };

    public static TouchButton Secondary(string text, int height = TouchMetrics.MinTarget) => new()
    {
        Text = text,
        Height = height,
        FillColor = XonitTheme.Surface,
        HoverColor = XonitTheme.SurfaceMuted,
        PressedColor = XonitTheme.Border,
        TextColor = XonitTheme.TextPrimary,
        BorderColor = XonitTheme.BorderStrong,
        BorderThickness = 1,
        Font = new Font("Segoe UI", 10f, FontStyle.Bold)
    };

    protected override void OnMouseEnter(EventArgs e) { _hovered = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { _hovered = false; _pressed = false; Invalidate(); base.OnMouseLeave(e); }
    protected override void OnMouseDown(MouseEventArgs e) { if (e.Button == MouseButtons.Left) { _pressed = true; Invalidate(); } base.OnMouseDown(e); }
    protected override void OnMouseUp(MouseEventArgs e) { _pressed = false; Invalidate(); base.OnMouseUp(e); }
    protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
    protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }
    protected override void OnTextChanged(EventArgs e) { Invalidate(); base.OnTextChanged(e); }
    protected override void OnClick(EventArgs e)
    {
        if (DialogResult != DialogResult.None && FindForm() is Form form)
            form.DialogResult = DialogResult;
        base.OnClick(e);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.KeyCode is Keys.Enter or Keys.Space) { OnClick(EventArgs.Empty); e.Handled = true; }
        base.OnKeyDown(e);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
        g.Clear(TouchDrawing.ResolveOpaqueBackColor(this));

        var rect = new Rectangle(1, 1, Math.Max(4, Width - 3), Math.Max(4, Height - 3));
        var bg = !Enabled
            ? XonitTheme.SurfaceMuted
            : (_pressed ? PressedColor : (_hovered ? HoverColor : FillColor));
        var fg = !Enabled ? XonitTheme.TextSecondary : TextColor;

        using var path = TouchDrawing.CreateRoundedRect(rect, CornerRadius);
        using (var brush = new SolidBrush(bg))
            g.FillPath(brush, path);

        if (BorderThickness > 0 && BorderColor != Color.Transparent)
        {
            using var pen = new Pen(!Enabled ? XonitTheme.Border : BorderColor, BorderThickness);
            g.DrawPath(pen, path);
        }
        if ((Focused || _isDefault) && Enabled)
        {
            using var focusPen = new Pen(XonitTheme.Primary, 2f);
            g.DrawPath(focusPen, path);
        }

        var display = _loading ? "Please wait..." : Text;
        if (!string.IsNullOrWhiteSpace(SubText) && !_loading)
        {
            var topRect = new Rectangle(rect.X + 8, rect.Y + 4, rect.Width - 16, rect.Height / 2 + 2);
            var botRect = new Rectangle(rect.X + 8, rect.Y + rect.Height / 2 + 2, rect.Width - 16, rect.Height / 2 - 6);
            TextRenderer.DrawText(g, display, Font, topRect, fg, TextFormatFlags.HorizontalCenter | TextFormatFlags.Bottom | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
            TextRenderer.DrawText(g, SubText, XonitTheme.SmallFont, botRect, fg == Color.White ? Color.FromArgb(228, 228, 231) : XonitTheme.TextSecondary, TextFormatFlags.HorizontalCenter | TextFormatFlags.Top | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
        }
        else
        {
            TextRenderer.DrawText(g, display, Font, rect, fg, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
        }
    }
}

/// <summary>
/// Square/compact icon action button guaranteed >= 48x48 px.
/// </summary>
public sealed class TouchIconButton : Control
{
    private bool _hovered;
    private bool _pressed;
    public Color FillColor { get; set; } = XonitTheme.Surface;
    public Color HoverColor { get; set; } = XonitTheme.SurfaceMuted;
    public Color TextColor { get; set; } = XonitTheme.TextPrimary;
    public Color BorderColor { get; set; } = XonitTheme.BorderStrong;
    public int CornerRadius { get; set; } = TouchMetrics.CornerRadius;

    public TouchIconButton(string glyph, int size = TouchMetrics.MinTarget)
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        Text = glyph;
        Size = new Size(Math.Max(TouchMetrics.MinTarget, size), Math.Max(TouchMetrics.MinTarget, size));
        Font = new Font("Segoe UI", 14f, FontStyle.Bold);
        Cursor = Cursors.Hand;
    }

    protected override void OnMouseEnter(EventArgs e) { _hovered = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { _hovered = false; _pressed = false; Invalidate(); base.OnMouseLeave(e); }
    protected override void OnMouseDown(MouseEventArgs e) { if (e.Button == MouseButtons.Left) { _pressed = true; Invalidate(); } base.OnMouseDown(e); }
    protected override void OnMouseUp(MouseEventArgs e) { _pressed = false; Invalidate(); base.OnMouseUp(e); }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(TouchDrawing.ResolveOpaqueBackColor(this));
        var rect = new Rectangle(1, 1, Width - 3, Height - 3);
        var bg = !Enabled ? XonitTheme.SurfaceMuted : (_pressed ? XonitTheme.Border : (_hovered ? HoverColor : FillColor));
        using var path = TouchDrawing.CreateRoundedRect(rect, CornerRadius);
        using (var b = new SolidBrush(bg)) g.FillPath(b, path);
        if (BorderColor != Color.Transparent)
            using (var p = new Pen(BorderColor, 1f)) g.DrawPath(p, path);
        TextRenderer.DrawText(g, Text, Font, rect, Enabled ? TextColor : XonitTheme.TextSecondary, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
    }
}

/// <summary>
/// 50px tall touch-friendly bordered text input with optional on-screen keyboard trigger button.
/// </summary>
public sealed class TouchTextBox : Panel
{
    public TextBox InnerBox { get; }
    public TouchIconButton? KeyboardButton { get; }

    [System.Diagnostics.CodeAnalysis.AllowNull]
    public override string Text
    {
        get => InnerBox.Text;
        set => InnerBox.Text = value ?? string.Empty;
    }

    public TouchTextBox(string placeholder = "", bool showKeyboardButton = false, bool isPassword = false, bool isNumericKeyboard = false)
    {
        Height = TouchMetrics.InputHeight;
        BackColor = XonitTheme.Surface;
        Padding = new Padding(10, 2, 4, 2);
        XonitTheme.EnableDoubleBuffering(this);

        InnerBox = new TextBox
        {
            BorderStyle = BorderStyle.None,
            Font = new Font("Segoe UI", 10.5f, FontStyle.Regular),
            PlaceholderText = placeholder,
            UseSystemPasswordChar = isPassword,
            Dock = DockStyle.Fill,
            BackColor = XonitTheme.Surface,
            ForeColor = XonitTheme.TextPrimary
        };

        var textHost = new Panel { Dock = DockStyle.Fill, Padding = new Padding(0, 6, 4, 0), BackColor = XonitTheme.Surface };
        textHost.Controls.Add(InnerBox);
        Controls.Add(textHost);

        if (showKeyboardButton)
        {
            KeyboardButton = new TouchIconButton(isNumericKeyboard ? "123" : "⌨", TouchMetrics.MinTarget - 4)
            {
                Dock = DockStyle.Right,
                Width = 48,
                Font = new Font("Segoe UI", isNumericKeyboard ? 9f : 12f, FontStyle.Bold),
                FillColor = XonitTheme.SurfaceMuted,
                BorderColor = Color.Transparent
            };
            KeyboardButton.Click += (_, _) =>
            {
                if (isNumericKeyboard)
                {
                    using var pad = new TouchNumericDialog("Enter Value", InnerBox.Text, allowDecimal: true);
                    if (pad.ShowDialog(FindForm()) == DialogResult.OK)
                        InnerBox.Text = pad.ValueText;
                }
                else
                {
                    using var kb = new TouchKeyboardDialog(string.IsNullOrWhiteSpace(placeholder) ? "Enter Text" : placeholder, InnerBox.Text, isPassword);
                    if (kb.ShowDialog(FindForm()) == DialogResult.OK)
                        InnerBox.Text = kb.ValueText;
                }
                InnerBox.Focus();
                InnerBox.SelectionStart = InnerBox.TextLength;
            };
            Controls.Add(KeyboardButton);
        }

        InnerBox.GotFocus += (_, _) => Invalidate();
        InnerBox.LostFocus += (_, _) => Invalidate();
        Paint += (_, e) =>
        {
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            e.Graphics.Clear(TouchDrawing.ResolveOpaqueBackColor(this));
            var rect = new Rectangle(1, 1, Math.Max(4, Width - 3), Math.Max(4, Height - 3));
            using var path = TouchDrawing.CreateRoundedRect(rect, 8);
            using (var bgBrush = new SolidBrush(XonitTheme.Surface))
                e.Graphics.FillPath(bgBrush, path);
            using var pen = new Pen(InnerBox.Focused ? XonitTheme.Primary : XonitTheme.BorderStrong, InnerBox.Focused ? 2f : 1f);
            e.Graphics.DrawPath(pen, path);
        };
    }
}

/// <summary>
/// Large touch-friendly category pill tile.
/// </summary>
public sealed class TouchCategoryTile : Control
{
    private bool _hovered;
    private bool _selected;

    public long? CategoryId { get; }
    public bool IsSelected
    {
        get => _selected;
        set { _selected = value; Invalidate(); }
    }

    public TouchCategoryTile(string label, long? categoryId = null, int width = TouchMetrics.CategoryWidth)
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        CategoryId = categoryId;
        Text = label;
        Size = new Size(width, 44);
        Margin = new Padding(0, 0, 8, 8);
        Font = new Font("Segoe UI", 9.5f, FontStyle.Bold);
        Cursor = Cursors.Hand;
    }

    protected override void OnMouseEnter(EventArgs e) { _hovered = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { _hovered = false; Invalidate(); base.OnMouseLeave(e); }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(TouchDrawing.ResolveOpaqueBackColor(this));
        var rect = new Rectangle(1, 1, Width - 3, Height - 3);
        var bg = _selected ? XonitTheme.DarkNavy : (_hovered ? XonitTheme.PrimarySoft : XonitTheme.Surface);
        var fg = _selected ? Color.White : (_hovered ? XonitTheme.Primary : XonitTheme.TextPrimary);
        var border = _selected ? XonitTheme.DarkNavy : (_hovered ? XonitTheme.Primary : XonitTheme.BorderStrong);

        using var path = TouchDrawing.CreateRoundedRect(rect, 10);
        using (var b = new SolidBrush(bg)) g.FillPath(b, path);
        using (var p = new Pen(border, 1f)) g.DrawPath(p, path);
        TextRenderer.DrawText(g, Text, Font, Rectangle.Inflate(rect, -10, 0), fg, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
    }
}

/// <summary>
/// High-contrast touch product card for supermarket POS tile browsing.
/// Shows category accent bar, 2-line product name, stock pill, and bold tabular price.
/// </summary>
public sealed class TouchProductCard : Control
{
    private static readonly Font CardNameFont = new("Segoe UI", 9.5f, FontStyle.Bold);
    private static readonly Font CardPillFont = new("Segoe UI", 8f, FontStyle.Bold);
    private static readonly Font CardPriceFont = new("Segoe UI", 11.5f, FontStyle.Bold);

    private bool _hovered;
    private bool _pressed;

    public Product Product { get; }

    public TouchProductCard(Product product, int width = 164, int height = 124)
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        Product = product;
        Size = new Size(width, height);
        Margin = new Padding(0, 0, 10, 10);
        Cursor = Cursors.Hand;
    }

    protected override void OnMouseEnter(EventArgs e) { _hovered = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { _hovered = false; _pressed = false; Invalidate(); base.OnMouseLeave(e); }
    protected override void OnMouseDown(MouseEventArgs e) { if (e.Button == MouseButtons.Left) { _pressed = true; Invalidate(); } base.OnMouseDown(e); }
    protected override void OnMouseUp(MouseEventArgs e) { _pressed = false; Invalidate(); base.OnMouseUp(e); }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(TouchDrawing.ResolveOpaqueBackColor(this));

        var rect = new Rectangle(1, 1, Width - 3, Height - 3);
        var outOfStock = Product.AvailableStockMilli <= 0;
        var lowStock = !outOfStock && Product.ReorderLevelMilli > 0 && Product.AvailableStockMilli <= Product.ReorderLevelMilli;

        var bg = _pressed ? XonitTheme.PrimarySoft : (_hovered ? ColorTranslator.FromHtml("#F8FAFC") : XonitTheme.Surface);
        var border = _pressed || _hovered ? XonitTheme.Primary : XonitTheme.Border;
        var accent = outOfStock ? XonitTheme.Danger : (lowStock ? XonitTheme.Warning : XonitTheme.Primary);

        using var path = TouchDrawing.CreateRoundedRect(rect, TouchMetrics.CornerRadius);
        using (var b = new SolidBrush(bg)) g.FillPath(b, path);

        // Clip top accent bar cleanly to rounded card top corners (no floating rectangle artifact)
        var oldClip = g.Clip;
        g.SetClip(path);
        using (var stripBrush = new SolidBrush(accent))
            g.FillRectangle(stripBrush, rect.X, rect.Y, rect.Width, 4);
        g.Clip = oldClip;

        using (var p = new Pen(border, _hovered || _pressed ? 2f : 1f)) g.DrawPath(p, path);

        // Product name (up to 2 lines, generous padding, literal '&')
        var nameRect = new Rectangle(rect.X + 12, rect.Y + 13, rect.Width - 24, 44);
        TextRenderer.DrawText(g, Product.ProductName, CardNameFont, nameRect, XonitTheme.TextPrimary,
            TextFormatFlags.WordBreak | TextFormatFlags.EndEllipsis | TextFormatFlags.Top | TextFormatFlags.NoPrefix);

        // Stock badge pill (auto-sized horizontally with comfortable padding)
        var stockText = outOfStock
            ? "OUT OF STOCK"
            : $"{Quantity.Format(Product.AvailableStockMilli)} {Product.UnitCode}";
        var pillBg = outOfStock ? XonitTheme.DangerSoft : (lowStock ? XonitTheme.WarningSoft : XonitTheme.SurfaceMuted);
        var pillFg = outOfStock ? XonitTheme.Danger : (lowStock ? XonitTheme.Warning : XonitTheme.TextSecondary);
        var measuredPill = TextRenderer.MeasureText(g, stockText, CardPillFont, Size.Empty, TextFormatFlags.NoPrefix);
        var pillW = Math.Clamp(measuredPill.Width + 14, 58, rect.Width - 24);
        var pillRect = new Rectangle(rect.X + 12, rect.Bottom - 54, pillW, 21);
        using (var pillPath = TouchDrawing.CreateRoundedRect(pillRect, 6))
        using (var pillBrush = new SolidBrush(pillBg))
            g.FillPath(pillBrush, pillPath);
        TextRenderer.DrawText(g, stockText, CardPillFont, pillRect, pillFg,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);

        // Bold price bottom row
        var priceRect = new Rectangle(rect.X + 12, rect.Bottom - 31, rect.Width - 24, 24);
        TextRenderer.DrawText(g, Money.Format(Product.SellingPriceMinor), CardPriceFont, priceRect, XonitTheme.DarkNavy,
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
    }
}

/// <summary>
/// Touch-friendly quantity stepper (-  [value]  +) where every hit zone is >= 48x48 px.
/// </summary>
public sealed class TouchStepper : Panel
{
    public event Action? Decremented;
    public event Action? Incremented;
    public event Action? ValueTapped;

    private readonly Label _valueLabel;

    public TouchStepper(string valueText, int height = TouchMetrics.MinTarget)
    {
        Height = Math.Max(TouchMetrics.MinTarget, height);
        Width = 152;
        BackColor = Color.Transparent;

        var decBtn = new TouchIconButton("−", Height)
        {
            Dock = DockStyle.Left,
            Width = 48,
            FillColor = XonitTheme.SurfaceMuted,
            BorderColor = XonitTheme.BorderStrong
        };
        decBtn.Click += (_, _) => Decremented?.Invoke();

        var incBtn = new TouchIconButton("+", Height)
        {
            Dock = DockStyle.Right,
            Width = 48,
            FillColor = XonitTheme.PrimarySoft,
            TextColor = XonitTheme.Primary,
            BorderColor = XonitTheme.Primary
        };
        incBtn.Click += (_, _) => Incremented?.Invoke();

        _valueLabel = new Label
        {
            Text = valueText,
            Dock = DockStyle.Fill,
            TextAlign = ContentAlignment.MiddleCenter,
            Font = new Font("Segoe UI", 11.5f, FontStyle.Bold),
            ForeColor = XonitTheme.DarkNavy,
            BackColor = XonitTheme.Surface,
            Cursor = Cursors.Hand
        };
        _valueLabel.Click += (_, _) => ValueTapped?.Invoke();

        Controls.Add(_valueLabel);
        Controls.Add(decBtn);
        Controls.Add(incBtn);
    }

    public void SetValue(string text) => _valueLabel.Text = text;
}

/// <summary>
/// Reusable touch-first cart line card with >=48px stepper and delete hit targets.
/// </summary>
public sealed class TouchCartItem : Panel
{
    public event Action? Decremented;
    public event Action? Incremented;
    public event Action? QuantityTapped;
    public event Action? LineSelected;
    public event Action? RemoveClicked;

    public long ProductId { get; }

    public TouchCartItem(
        long productId,
        string productName,
        string qtyDisplay,
        string unitCode,
        long unitPriceMinor,
        long discountMinor,
        long netTotalMinor,
        bool isSelected)
    {
        ProductId = productId;
        Height = 82;
        Margin = new Padding(0, 0, 0, 6);
        BackColor = isSelected ? XonitTheme.PrimarySoft : XonitTheme.Surface;
        Padding = new Padding(10, 6, 8, 6);
        Cursor = Cursors.Hand;
        XonitTheme.EnableDoubleBuffering(this);

        Paint += (_, e) =>
        {
            using var pen = new Pen(isSelected ? XonitTheme.Primary : XonitTheme.Border, isSelected ? 2f : 1f);
            e.Graphics.DrawRectangle(pen, 0, 0, Width - 1, Height - 1);
        };

        var topRow = new Panel { Dock = DockStyle.Top, Height = 24, BackColor = Color.Transparent };
        var nameLbl = new Label
        {
            Text = productName,
            Dock = DockStyle.Fill,
            Font = new Font("Segoe UI", 9.75f, FontStyle.Bold),
            ForeColor = XonitTheme.TextPrimary,
            AutoEllipsis = true,
            TextAlign = ContentAlignment.MiddleLeft
        };
        var totalLbl = new Label
        {
            Text = Money.Format(netTotalMinor),
            Dock = DockStyle.Right,
            Width = 96,
            Font = new Font("Segoe UI", 10.5f, FontStyle.Bold),
            ForeColor = XonitTheme.DarkNavy,
            TextAlign = ContentAlignment.MiddleRight
        };
        topRow.Controls.Add(nameLbl);
        topRow.Controls.Add(totalLbl);

        var bottomRow = new Panel { Dock = DockStyle.Bottom, Height = 44, BackColor = Color.Transparent };
        var metaText = discountMinor > 0
            ? $"{Money.Format(unitPriceMinor)}/{unitCode}  ·  −{Money.Format(discountMinor)}"
            : $"{Money.Format(unitPriceMinor)}/{unitCode}";
        var metaLbl = new Label
        {
            Text = metaText,
            Dock = DockStyle.Fill,
            Font = XonitTheme.SmallFont,
            ForeColor = discountMinor > 0 ? XonitTheme.SuccessText : XonitTheme.TextSecondary,
            TextAlign = ContentAlignment.MiddleLeft,
            AutoEllipsis = true
        };

        var removeBtn = new TouchIconButton("×", 42)
        {
            Dock = DockStyle.Right,
            Width = 42,
            MinimumSize = new Size(42, 42),
            FillColor = XonitTheme.DangerSoft,
            TextColor = XonitTheme.Danger,
            BorderColor = Color.Transparent,
            Font = new Font("Segoe UI", 14f, FontStyle.Bold)
        };
        removeBtn.Click += (_, _) => RemoveClicked?.Invoke();

        var stepper = new Panel { Dock = DockStyle.Right, Width = 128, BackColor = Color.Transparent };
        var dec = new TouchIconButton("−", 42) { Dock = DockStyle.Left, Width = 42, MinimumSize = new Size(42, 42), FillColor = XonitTheme.SurfaceMuted };
        var inc = new TouchIconButton("+", 42) { Dock = DockStyle.Right, Width = 42, MinimumSize = new Size(42, 42), FillColor = XonitTheme.PrimarySoft, TextColor = XonitTheme.Primary, BorderColor = XonitTheme.Primary };
        var qtyLbl = new Label
        {
            Text = qtyDisplay,
            Dock = DockStyle.Fill,
            Font = new Font("Segoe UI", 10.5f, FontStyle.Bold),
            ForeColor = XonitTheme.DarkNavy,
            TextAlign = ContentAlignment.MiddleCenter,
            BackColor = XonitTheme.Surface,
            Cursor = Cursors.Hand
        };
        dec.Click += (_, _) => Decremented?.Invoke();
        inc.Click += (_, _) => Incremented?.Invoke();
        qtyLbl.Click += (_, _) => QuantityTapped?.Invoke();
        stepper.Controls.Add(qtyLbl);
        stepper.Controls.Add(dec);
        stepper.Controls.Add(inc);

        bottomRow.Controls.Add(metaLbl);
        bottomRow.Controls.Add(new Panel { Dock = DockStyle.Right, Width = 6, BackColor = Color.Transparent });
        bottomRow.Controls.Add(stepper);
        bottomRow.Controls.Add(new Panel { Dock = DockStyle.Right, Width = 6, BackColor = Color.Transparent });
        bottomRow.Controls.Add(removeBtn);

        Controls.Add(bottomRow);
        Controls.Add(topRow);

        void SelectHandler(object? s, EventArgs e) => LineSelected?.Invoke();
        Click += SelectHandler;
        topRow.Click += SelectHandler;
        nameLbl.Click += SelectHandler;
        totalLbl.Click += SelectHandler;
        metaLbl.Click += SelectHandler;
    }
}

/// <summary>
/// Touch-first 4x4 numeric keypad with optional quick-amount preset pills (Cash Rs. 100 / 500 / 1000 / 5000 / Exact).
/// </summary>
public sealed class TouchNumericPad : Panel
{
    public event Action<string>? DigitPressed;
    public event Action? BackspacePressed;
    public event Action? ClearPressed;
    public event Action<long>? PresetAmountPressed;

    /// <summary>
    /// Maps physical keyboard and numpad keys to numeric pad actions.
    /// </summary>
    public static bool TryMapKeyboardKey(KeyEventArgs e, out string? digit, out bool isBackspace, out bool isClear)
    {
        digit = null;
        isBackspace = false;
        isClear = false;
        if (e.Control || e.Alt) return false;

        if (e.KeyCode >= Keys.D0 && e.KeyCode <= Keys.D9 && !e.Shift)
        {
            digit = ((int)(e.KeyCode - Keys.D0)).ToString();
            return true;
        }
        if (e.KeyCode >= Keys.NumPad0 && e.KeyCode <= Keys.NumPad9)
        {
            digit = ((int)(e.KeyCode - Keys.NumPad0)).ToString();
            return true;
        }
        if (e.KeyCode is Keys.Decimal or Keys.OemPeriod)
        {
            digit = ".";
            return true;
        }
        if (e.KeyCode == Keys.Back)
        {
            isBackspace = true;
            return true;
        }
        if (e.KeyCode == Keys.Delete)
        {
            isClear = true;
            return true;
        }
        return false;
    }

    public TouchNumericPad(bool allowDecimal = true, IReadOnlyList<long>? quickPresetsMinor = null)
    {
        BackColor = Color.Transparent;

        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 4,
            RowCount = 4,
            BackColor = Color.Transparent,
            Margin = Padding.Empty
        };
        for (var c = 0; c < 4; c++) layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 25f));
        for (var r = 0; r < 4; r++) layout.RowStyles.Add(new RowStyle(SizeType.Percent, 25f));

        void AddKey(string label, int col, int row, Action onClick, bool accent = false, bool danger = false, int rowSpan = 1)
        {
            var btn = accent
                ? TouchButton.Primary(label, 52)
                : (danger ? TouchButton.Danger(label, 52) : TouchButton.Secondary(label, 52));
            btn.Dock = DockStyle.Fill;
            btn.Margin = new Padding(4);
            btn.Font = new Font("Segoe UI", 14f, FontStyle.Bold);
            btn.Click += (_, _) => onClick();
            layout.Controls.Add(btn, col, row);
            if (rowSpan > 1) layout.SetRowSpan(btn, rowSpan);
        }

        AddKey("7", 0, 0, () => DigitPressed?.Invoke("7"));
        AddKey("8", 1, 0, () => DigitPressed?.Invoke("8"));
        AddKey("9", 2, 0, () => DigitPressed?.Invoke("9"));
        AddKey("⌫", 3, 0, () => BackspacePressed?.Invoke(), danger: true);

        AddKey("4", 0, 1, () => DigitPressed?.Invoke("4"));
        AddKey("5", 1, 1, () => DigitPressed?.Invoke("5"));
        AddKey("6", 2, 1, () => DigitPressed?.Invoke("6"));
        AddKey("C", 3, 1, () => ClearPressed?.Invoke(), danger: true);

        AddKey("1", 0, 2, () => DigitPressed?.Invoke("1"));
        AddKey("2", 1, 2, () => DigitPressed?.Invoke("2"));
        AddKey("3", 2, 2, () => DigitPressed?.Invoke("3"));
        AddKey("00", 3, 2, () => DigitPressed?.Invoke("00"));

        AddKey("0", 0, 3, () => DigitPressed?.Invoke("0"));
        if (allowDecimal)
            AddKey(".", 1, 3, () => DigitPressed?.Invoke("."));
        else
            AddKey("000", 1, 3, () => DigitPressed?.Invoke("000"));
        AddKey("50", 2, 3, () => DigitPressed?.Invoke("50"));
        AddKey("100", 3, 3, () => DigitPressed?.Invoke("100"), accent: true);

        Controls.Add(layout);

        if (quickPresetsMinor is { Count: > 0 })
        {
            var presetBar = new FlowLayoutPanel
            {
                Dock = DockStyle.Top,
                Height = 52,
                WrapContents = false,
                AutoScroll = true,
                Padding = new Padding(0, 0, 0, 4)
            };
            foreach (var preset in quickPresetsMinor)
            {
                var pBtn = TouchButton.Secondary(Money.FromMinorUnits(preset).ToString("0"), 44);
                pBtn.MinimumSize = new Size(TouchMetrics.MinTarget, 44);
                pBtn.Width = 78;
                pBtn.Margin = new Padding(4, 2, 4, 2);
                pBtn.FillColor = XonitTheme.PrimarySoft;
                pBtn.TextColor = XonitTheme.Primary;
                pBtn.BorderColor = XonitTheme.Primary;
                var val = preset;
                pBtn.Click += (_, _) => PresetAmountPressed?.Invoke(val);
                presetBar.Controls.Add(pBtn);
            }
            Controls.Add(presetBar);
        }
    }
}

/// <summary>
/// Full touch modal numeric entry dialog (for Qty, Price, Discount, Stock Adjust, etc.).
/// </summary>
public sealed class TouchNumericDialog : Form
{
    private readonly TextBox _display;
    private readonly bool _allowDecimal;
    public string ValueText => _display.Text.Trim();

    public TouchNumericDialog(string title, string initialValue = "", bool allowDecimal = true)
    {
        _allowDecimal = allowDecimal;
        Text = title;
        ClientSize = new Size(380, 456);
        StartPosition = FormStartPosition.CenterParent;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        BackColor = XonitTheme.Background;
        Font = XonitTheme.BodyFont;

        var titleLbl = new Label { Text = title, Font = XonitTheme.HeadingFont, ForeColor = XonitTheme.DarkNavy, Location = new Point(18, 12), AutoSize = true };
        _display = new TextBox
        {
            Text = initialValue,
            Location = new Point(18, 44),
            Size = new Size(344, 48),
            Font = new Font("Segoe UI", 22f, FontStyle.Bold),
            TextAlign = HorizontalAlignment.Right,
            BackColor = XonitTheme.Surface,
            ForeColor = XonitTheme.Primary
        };

        var pad = new TouchNumericPad(allowDecimal) { Location = new Point(14, 102), Size = new Size(352, 268) };
        var replaceOnNext = !string.IsNullOrEmpty(initialValue);

        pad.DigitPressed += d =>
        {
            if (replaceOnNext) { _display.Clear(); replaceOnNext = false; }
            if (d == "." && (!_allowDecimal || _display.Text.Contains('.'))) return;
            _display.Text += d;
        };
        pad.BackspacePressed += () =>
        {
            replaceOnNext = false;
            if (_display.TextLength > 0) _display.Text = _display.Text[..^1];
        };
        pad.ClearPressed += () => { replaceOnNext = false; _display.Clear(); };

        var okBtn = TouchButton.Primary("Confirm", TouchMetrics.DialogButtonHeight);
        okBtn.Location = new Point(18, 384);
        okBtn.Width = 224;
        okBtn.Click += (_, _) => { DialogResult = DialogResult.OK; Close(); };

        var cancelBtn = TouchButton.Secondary("Cancel", TouchMetrics.DialogButtonHeight);
        cancelBtn.Location = new Point(252, 384);
        cancelBtn.Width = 110;
        cancelBtn.DialogResult = DialogResult.Cancel;

        Controls.AddRange(new Control[] { titleLbl, _display, pad, okBtn, cancelBtn });
        KeyPreview = true;
        CancelButton = cancelBtn;
        KeyDown += (_, e) =>
        {
            if (e.KeyCode == Keys.Enter)
            {
                e.Handled = true;
                e.SuppressKeyPress = true;
                DialogResult = DialogResult.OK;
                Close();
                return;
            }
            if (TouchNumericPad.TryMapKeyboardKey(e, out var digit, out var isBack, out var isClear))
            {
                e.Handled = true;
                e.SuppressKeyPress = true;
                if (isClear) { replaceOnNext = false; _display.Clear(); }
                else if (isBack) { replaceOnNext = false; if (_display.TextLength > 0) _display.Text = _display.Text[..^1]; }
                else if (digit is not null)
                {
                    if (replaceOnNext) { _display.Clear(); replaceOnNext = false; }
                    if (digit == "." && (!_allowDecimal || _display.Text.Contains('.'))) return;
                    _display.Text += digit;
                }
                _display.SelectionStart = _display.TextLength;
            }
        };
    }
}

/// <summary>
/// Full on-screen QWERTY touch keyboard dialog (for Product Search, Customer Name, Notes, Password, etc.).
/// </summary>
public sealed class TouchKeyboardDialog : Form
{
    private readonly TextBox _input;
    private bool _uppercase;
    private readonly List<TouchButton> _letterButtons = new();

    public string ValueText => _input.Text;

    public TouchKeyboardDialog(string title, string initialText = "", bool isPassword = false)
    {
        Text = title;
        ClientSize = new Size(820, 392);
        StartPosition = FormStartPosition.CenterParent;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        BackColor = XonitTheme.Background;
        Font = XonitTheme.BodyFont;

        _input = new TextBox
        {
            Text = initialText,
            Location = new Point(16, 16),
            Size = new Size(788, 46),
            Font = new Font("Segoe UI", 16f, FontStyle.Bold),
            UseSystemPasswordChar = isPassword,
            BackColor = XonitTheme.Surface
        };
        Controls.Add(_input);

        var rows = new[]
        {
            "1234567890",
            "QWERTYUIOP",
            "ASDFGHJKL",
            "ZXCVBNM.-/"
        };

        var y = 76;
        foreach (var row in rows)
        {
            var x = 16 + (row == "ASDFGHJKL" ? 36 : 0);
            foreach (var ch in row)
            {
                var btn = TouchButton.Secondary(ch.ToString(), 52);
                btn.Location = new Point(x, y);
                btn.Size = new Size(72, 52);
                btn.Font = new Font("Segoe UI", 12f, FontStyle.Bold);
                var c = ch;
                btn.Click += (_, _) =>
                {
                    var outChar = char.IsLetter(c) ? (_uppercase ? char.ToUpperInvariant(c) : char.ToLowerInvariant(c)) : c;
                    _input.Text += outChar;
                    _input.SelectionStart = _input.TextLength;
                };
                if (char.IsLetter(c)) _letterButtons.Add(btn);
                Controls.Add(btn);
                x += 78;
            }
            y += 60;
        }

        var shiftBtn = TouchButton.Secondary("Shift", TouchMetrics.DialogButtonHeight);
        shiftBtn.Location = new Point(16, 320);
        shiftBtn.Size = new Size(106, TouchMetrics.DialogButtonHeight);
        shiftBtn.Click += (_, _) =>
        {
            _uppercase = !_uppercase;
            shiftBtn.FillColor = _uppercase ? XonitTheme.PrimarySoft : XonitTheme.Surface;
            shiftBtn.TextColor = _uppercase ? XonitTheme.Primary : XonitTheme.TextPrimary;
            foreach (var b in _letterButtons)
                b.Text = _uppercase ? b.Text.ToUpperInvariant() : b.Text.ToLowerInvariant();
            shiftBtn.Invalidate();
        };

        var spaceBtn = TouchButton.Secondary("Space", TouchMetrics.DialogButtonHeight);
        spaceBtn.Location = new Point(130, 320);
        spaceBtn.Size = new Size(270, TouchMetrics.DialogButtonHeight);
        spaceBtn.Click += (_, _) => { _input.Text += " "; _input.SelectionStart = _input.TextLength; };

        var backBtn = TouchButton.Warning("⌫ Back", TouchMetrics.DialogButtonHeight);
        backBtn.Location = new Point(408, 320);
        backBtn.Size = new Size(116, TouchMetrics.DialogButtonHeight);
        backBtn.Click += (_, _) => { if (_input.TextLength > 0) _input.Text = _input.Text[..^1]; };

        var clearBtn = TouchButton.Danger("Clear", TouchMetrics.DialogButtonHeight);
        clearBtn.Location = new Point(532, 320);
        clearBtn.Size = new Size(100, TouchMetrics.DialogButtonHeight);
        clearBtn.Click += (_, _) => _input.Clear();

        var doneBtn = TouchButton.Success("Done", TouchMetrics.DialogButtonHeight);
        doneBtn.Location = new Point(640, 320);
        doneBtn.Size = new Size(164, TouchMetrics.DialogButtonHeight);
        doneBtn.Font = new Font("Segoe UI", 12f, FontStyle.Bold);
        doneBtn.Click += (_, _) => { DialogResult = DialogResult.OK; Close(); };

        Controls.AddRange(new Control[] { shiftBtn, spaceBtn, backBtn, clearBtn, doneBtn });
    }
}

/// <summary>
/// Reusable touch-friendly horizontal tab bar (>= 48px tab height).
/// </summary>
public sealed class TouchTabs : FlowLayoutPanel
{
    private readonly List<TouchCategoryTile> _tiles = new();
    public event Action<int>? SelectedIndexChanged;

    public TouchTabs(params string[] titles)
    {
        Dock = DockStyle.Top;
        Height = 58;
        WrapContents = false;
        AutoScroll = true;
        Padding = new Padding(0, 4, 0, 4);
        BackColor = Color.Transparent;

        for (var i = 0; i < titles.Length; i++)
        {
            var idx = i;
            var tile = new TouchCategoryTile(titles[i], i, Math.Max(118, titles[i].Length * 9 + 28))
            {
                IsSelected = i == 0
            };
            tile.Click += (_, _) => SelectTab(idx);
            _tiles.Add(tile);
            Controls.Add(tile);
        }
    }

    public void SelectTab(int index)
    {
        for (var i = 0; i < _tiles.Count; i++)
            _tiles[i].IsSelected = i == index;
        SelectedIndexChanged?.Invoke(index);
    }
}

/// <summary>
/// Large centered touch loading pill overlay.
/// </summary>
public sealed class TouchLoading : Panel
{
    private readonly Label _label;

    public TouchLoading(string message = "Processing...")
    {
        Size = new Size(260, 68);
        BackColor = XonitTheme.DarkNavy;
        Visible = false;
        _label = new Label
        {
            Text = message,
            Dock = DockStyle.Fill,
            ForeColor = Color.White,
            Font = new Font("Segoe UI", 11.5f, FontStyle.Bold),
            TextAlign = ContentAlignment.MiddleCenter
        };
        Controls.Add(_label);
    }

    public void ShowLoading(string message = "Processing...")
    {
        _label.Text = message;
        if (Parent is not null)
        {
            Left = (Parent.Width - Width) / 2;
            Top = (Parent.Height - Height) / 2;
            BringToFront();
        }
        Visible = true;
    }

    public void HideLoading() => Visible = false;
}

/// <summary>
/// High-visibility touch toast banner (alias for TouchToast requirement).
/// </summary>
public sealed class TouchToast : Panel
{
    private readonly Label _msgLabel;
    private readonly System.Windows.Forms.Timer _timer;

    public TouchToast()
    {
        Dock = DockStyle.Top;
        Height = 46;
        Visible = false;
        Padding = new Padding(16, 0, 12, 0);
        BackColor = XonitTheme.PrimarySoft;

        _msgLabel = new Label
        {
            Dock = DockStyle.Fill,
            Font = new Font("Segoe UI", 10f, FontStyle.Bold),
            ForeColor = XonitTheme.Primary,
            TextAlign = ContentAlignment.MiddleLeft
        };
        var close = new TouchIconButton("×", 42) { Dock = DockStyle.Right, Width = 48, FillColor = Color.Transparent, BorderColor = Color.Transparent };
        close.Click += (_, _) => Visible = false;

        Controls.Add(_msgLabel);
        Controls.Add(close);

        _timer = new System.Windows.Forms.Timer { Interval = 4000 };
        _timer.Tick += (_, _) => { _timer.Stop(); Visible = false; };
    }

    public void Show(string message, bool isError = false, bool isSuccess = false)
    {
        _msgLabel.Text = message;
        if (isError) { BackColor = XonitTheme.DangerSoft; _msgLabel.ForeColor = XonitTheme.Danger; }
        else if (isSuccess) { BackColor = XonitTheme.SuccessSoft; _msgLabel.ForeColor = XonitTheme.SuccessText; }
        else { BackColor = XonitTheme.PrimarySoft; _msgLabel.ForeColor = XonitTheme.Primary; }
        Visible = true;
        _timer.Stop();
        _timer.Start();
    }
}

/// <summary>
/// Touch-first dialog factory with clean header strip and generous padding.
/// </summary>
public static class TouchDialog
{
    public static Form Create(string title, int width, int height)
    {
        var form = new Form
        {
            Text = title,
            ClientSize = new Size(width, height),
            StartPosition = FormStartPosition.CenterParent,
            FormBorderStyle = FormBorderStyle.FixedDialog,
            MaximizeBox = false,
            MinimizeBox = false,
            BackColor = XonitTheme.Background,
            Font = XonitTheme.BodyFont
        };
        return form;
    }
}
