using System.Drawing;

namespace RetailPOS.Desktop.Components;

/// <summary>
/// XONIT Retail POS light-only design system palette and helper factories.
/// </summary>
public static class XonitTheme
{
    public static readonly Color Primary = ColorTranslator.FromHtml("#155EEF");
    public static readonly Color DarkNavy = ColorTranslator.FromHtml("#102A56");
    public static readonly Color Background = ColorTranslator.FromHtml("#F7F9FC");
    public static readonly Color Surface = ColorTranslator.FromHtml("#FFFFFF");
    public static readonly Color TextPrimary = ColorTranslator.FromHtml("#172033");
    public static readonly Color TextSecondary = ColorTranslator.FromHtml("#667085");
    public static readonly Color Success = ColorTranslator.FromHtml("#12B76A");
    public static readonly Color Warning = ColorTranslator.FromHtml("#F79009");
    public static readonly Color Danger = ColorTranslator.FromHtml("#D92D20");
    public static readonly Color Border = ColorTranslator.FromHtml("#E4E7EC");

    public static readonly Font HeadingFont = new("Segoe UI", 14f, FontStyle.Bold);
    public static readonly Font SubheadingFont = new("Segoe UI", 11f, FontStyle.Bold);
    public static readonly Font BodyFont = new("Segoe UI", 9.5f, FontStyle.Regular);
    public static readonly Font SmallFont = new("Segoe UI", 8.5f, FontStyle.Regular);

    public static Button CreatePrimaryButton(string text, int height = 36)
    {
        var btn = new Button
        {
            Text = text,
            BackColor = Primary,
            ForeColor = Color.White,
            FlatStyle = FlatStyle.Flat,
            Font = BodyFont,
            Height = height,
            Cursor = Cursors.Hand
        };
        btn.FlatAppearance.BorderSize = 0;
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
            Cursor = Cursors.Hand
        };
        btn.FlatAppearance.BorderColor = Border;
        btn.FlatAppearance.BorderSize = 1;
        return btn;
    }
}
