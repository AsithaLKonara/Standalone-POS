using System.Drawing;
using RetailPOS.Application.Services;
using RetailPOS.Core.Entities;
using RetailPOS.Desktop.Components;

namespace RetailPOS.Desktop.Forms;

public sealed class LoginForm : Form
{
    private readonly AuthService _auth;
    private readonly TextBox _usernameBox;
    private readonly TextBox _passwordBox;
    private readonly Label _errorLabel;
    private readonly Button _loginButton;

    public User? AuthenticatedUser { get; private set; }

    public LoginForm(AuthService auth)
    {
        _auth = auth;

        Text = "XONIT Retail POS — Sign In";
        StartPosition = FormStartPosition.CenterScreen;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        ClientSize = new Size(420, 320);
        BackColor = XonitTheme.Background;
        Font = XonitTheme.BodyFont;

        var card = new Panel
        {
            BackColor = XonitTheme.Surface,
            Location = new Point(24, 24),
            Size = new Size(372, 272),
            BorderStyle = BorderStyle.FixedSingle
        };

        var title = new Label
        {
            Text = "XONIT Retail POS",
            Font = XonitTheme.HeadingFont,
            ForeColor = XonitTheme.DarkNavy,
            Location = new Point(24, 22),
            AutoSize = true
        };

        var subtitle = new Label
        {
            Text = "Offline-first supermarket checkout",
            Font = XonitTheme.SmallFont,
            ForeColor = XonitTheme.TextSecondary,
            Location = new Point(24, 52),
            AutoSize = true
        };

        _usernameBox = new TextBox { Location = new Point(24, 104), Size = new Size(324, 26), Text = "admin" };
        _passwordBox = new TextBox { Location = new Point(24, 158), Size = new Size(324, 26), UseSystemPasswordChar = true };

        _errorLabel = new Label
        {
            ForeColor = XonitTheme.Danger,
            Font = XonitTheme.SmallFont,
            Location = new Point(24, 190),
            Size = new Size(324, 20)
        };

        _loginButton = XonitTheme.CreatePrimaryButton("Sign In");
        _loginButton.Location = new Point(24, 214);
        _loginButton.Size = new Size(324, 38);
        _loginButton.Click += async (_, _) => await SignInAsync();

        card.Controls.AddRange(new Control[]
        {
            title, subtitle,
            new Label { Text = "Username", Location = new Point(24, 84), AutoSize = true, Font = XonitTheme.SmallFont, ForeColor = XonitTheme.TextPrimary },
            _usernameBox,
            new Label { Text = "Password", Location = new Point(24, 138), AutoSize = true, Font = XonitTheme.SmallFont, ForeColor = XonitTheme.TextPrimary },
            _passwordBox,
            _errorLabel,
            _loginButton
        });

        Controls.Add(card);
        AcceptButton = _loginButton;
    }

    private async Task SignInAsync()
    {
        _errorLabel.Text = string.Empty;
        _loginButton.Enabled = false;
        try
        {
            AuthenticatedUser = await _auth.LoginAsync(_usernameBox.Text, _passwordBox.Text);
            DialogResult = DialogResult.OK;
            Close();
        }
        catch (Exception ex)
        {
            _errorLabel.Text = ex.Message;
            _passwordBox.SelectAll();
            _passwordBox.Focus();
        }
        finally
        {
            _loginButton.Enabled = true;
        }
    }
}
