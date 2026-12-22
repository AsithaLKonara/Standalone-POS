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
        ClientSize = new Size(440, 360);
        BackColor = XonitTheme.Background;
        Font = XonitTheme.BodyFont;

        var card = XonitTheme.CreateCard(new Padding(24));
        card.Location = new Point(24, 24);
        card.Size = new Size(392, 312);

        var title = new Label
        {
            Text = "XONIT Retail POS",
            Font = XonitTheme.TitleFont,
            ForeColor = XonitTheme.DarkNavy,
            Location = new Point(24, 22),
            AutoSize = true
        };

        var subtitle = new Label
        {
            Text = "Offline-first supermarket checkout",
            Font = XonitTheme.SmallFont,
            ForeColor = XonitTheme.TextSecondary,
            Location = new Point(24, 54),
            AutoSize = true
        };

        _usernameBox = new TextBox { Location = new Point(24, 108), Size = new Size(344, 28), Text = "admin", Font = XonitTheme.BodyFont };
        _passwordBox = new TextBox { Location = new Point(24, 162), Size = new Size(344, 28), UseSystemPasswordChar = true, Font = XonitTheme.BodyFont };

        _errorLabel = new Label
        {
            ForeColor = XonitTheme.Danger,
            Font = XonitTheme.SmallFont,
            Location = new Point(24, 196),
            Size = new Size(344, 20)
        };

        _loginButton = XonitTheme.CreatePrimaryButton("Sign In", 40);
        _loginButton.Location = new Point(24, 220);
        _loginButton.Size = new Size(344, 40);
        _loginButton.Click += async (_, _) => await SignInAsync();

        var recoverLink = new LinkLabel
        {
            Text = "Forgot password? Use recovery code",
            Location = new Point(24, 272),
            AutoSize = true,
            LinkColor = XonitTheme.Primary,
            Font = XonitTheme.SmallFont
        };
        recoverLink.LinkClicked += async (_, _) => await OpenRecoveryDialogAsync();

        card.Controls.AddRange(new Control[]
        {
            title, subtitle,
            XonitTheme.CreateFieldLabel("USERNAME", 24, 88), _usernameBox,
            XonitTheme.CreateFieldLabel("PASSWORD", 24, 142), _passwordBox,
            _errorLabel,
            _loginButton,
            recoverLink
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

    private async Task OpenRecoveryDialogAsync()
    {
        using var dlg = XonitTheme.CreateModalDialog("Reset Password with Recovery Code", 400, 270);
        var userBox = new TextBox { Location = new Point(20, 42), Width = 356, Text = _usernameBox.Text };
        var codeBox = new TextBox { Location = new Point(20, 96), Width = 356, PlaceholderText = "XXXX-XXXX-XXXX-XXXX" };
        var newPassBox = new TextBox { Location = new Point(20, 150), Width = 356, UseSystemPasswordChar = true };
        var resetBtn = XonitTheme.CreatePrimaryButton("Reset Password", 38);
        resetBtn.Location = new Point(20, 198);
        resetBtn.Width = 356;
        resetBtn.Click += async (_, _) =>
        {
            try
            {
                await _auth.ResetPasswordWithRecoveryCodeAsync(userBox.Text, codeBox.Text, newPassBox.Text);
                MessageBox.Show("Password reset successfully. You can now sign in.", "Password Reset", MessageBoxButtons.OK, MessageBoxIcon.Information);
                dlg.DialogResult = DialogResult.OK;
                dlg.Close();
            }
            catch (Exception ex)
            {
                MessageBox.Show(ex.Message, "Recovery Failed", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        };

        dlg.Controls.AddRange(new Control[]
        {
            XonitTheme.CreateFieldLabel("USERNAME", 20, 22), userBox,
            XonitTheme.CreateFieldLabel("RECOVERY CODE", 20, 76), codeBox,
            XonitTheme.CreateFieldLabel("NEW PASSWORD (MIN 6 CHARS)", 20, 130), newPassBox,
            resetBtn
        });
        dlg.ShowDialog(this);
        await Task.CompletedTask;
    }
}
