using System.Drawing;
using RetailPOS.Application.Services;
using RetailPOS.Core.Entities;
using RetailPOS.Desktop.Components;

namespace RetailPOS.Desktop.Forms;

public sealed class LoginForm : Form
{
    private readonly AuthService _auth;
    private readonly TouchTextBox _usernameBox;
    private readonly TouchTextBox _passwordBox;
    private readonly Label _errorLabel;
    private readonly TouchButton _loginButton;

    public User? AuthenticatedUser { get; private set; }

    public LoginForm(AuthService auth)
    {
        _auth = auth;

        Text = "XONIT Retail POS — Sign In";
        XonitTheme.ApplyAppIcon(this);
        StartPosition = FormStartPosition.CenterScreen;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        ClientSize = new Size(496, 444);
        BackColor = XonitTheme.Background;
        Font = XonitTheme.BodyFont;

        var card = XonitTheme.CreateCard(new Padding(28));
        card.Location = new Point(24, 24);
        card.Size = new Size(448, 396);

        var title = new Label
        {
            Text = "XONIT Retail POS",
            Font = new Font("Segoe UI", 20f, FontStyle.Bold),
            ForeColor = XonitTheme.DarkNavy,
            Location = new Point(28, 22),
            AutoSize = true
        };

        var subtitle = new Label
        {
            Text = "Enter credentials or press Enter to sign in · Offline-first desktop terminal",
            Font = XonitTheme.SmallFont,
            ForeColor = XonitTheme.TextSecondary,
            Location = new Point(28, 60),
            AutoSize = true
        };

        _usernameBox = new TouchTextBox("Enter username", showKeyboardButton: false)
        {
            Location = new Point(28, 114),
            Width = 392,
            TabIndex = 0,
            AccessibleName = "Username"
        };
        _usernameBox.Text = "admin";
        _usernameBox.InnerBox.KeyDown += async (_, e) =>
        {
            if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; await SignInAsync(); }
        };

        _passwordBox = new TouchTextBox("Enter password", showKeyboardButton: false, isPassword: true)
        {
            Location = new Point(28, 194),
            Width = 392,
            TabIndex = 1,
            AccessibleName = "Password"
        };
        _passwordBox.InnerBox.KeyDown += async (_, e) =>
        {
            if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; await SignInAsync(); }
        };

        _errorLabel = new Label
        {
            ForeColor = XonitTheme.Danger,
            Font = XonitTheme.SmallBoldFont,
            Location = new Point(28, 250),
            Size = new Size(392, 22)
        };

        _loginButton = TouchButton.Primary("SIGN IN", TouchMetrics.DialogButtonHeight);
        _loginButton.Location = new Point(28, 276);
        _loginButton.Size = new Size(392, TouchMetrics.DialogButtonHeight);
        _loginButton.Font = new Font("Segoe UI", 12f, FontStyle.Bold);
        _loginButton.Click += async (_, _) => await SignInAsync();

        var recoverBtn = TouchButton.Secondary("Forgot Password? Recovery Code", 44);
        recoverBtn.Location = new Point(28, 340);
        recoverBtn.Size = new Size(392, 44);
        recoverBtn.BorderColor = Color.Transparent;
        recoverBtn.FillColor = Color.Transparent;
        recoverBtn.TextColor = XonitTheme.Primary;
        recoverBtn.Click += async (_, _) => await OpenRecoveryDialogAsync();

        card.Controls.AddRange(new Control[]
        {
            title, subtitle,
            XonitTheme.CreateFieldLabel("USERNAME", 28, 92), _usernameBox,
            XonitTheme.CreateFieldLabel("PASSWORD", 28, 172), _passwordBox,
            _errorLabel,
            _loginButton,
            recoverBtn
        });

        Controls.Add(card);
    }

    private async Task SignInAsync()
    {
        _errorLabel.Text = string.Empty;
        _loginButton.IsLoading = true;
        try
        {
            AuthenticatedUser = await _auth.LoginAsync(_usernameBox.Text, _passwordBox.Text);
            DialogResult = DialogResult.OK;
            Close();
        }
        catch (Exception ex)
        {
            _errorLabel.Text = ex.Message;
            _passwordBox.InnerBox.SelectAll();
            _passwordBox.InnerBox.Focus();
        }
        finally
        {
            _loginButton.IsLoading = false;
        }
    }

    private async Task OpenRecoveryDialogAsync()
    {
        using var dlg = TouchDialog.Create("Reset Password with Recovery Code", 460, 392);
        var userBox = new TouchTextBox("Username", showKeyboardButton: true) { Location = new Point(24, 44), Width = 412, Text = _usernameBox.Text };
        var codeBox = new TouchTextBox("XXXX-XXXX-XXXX-XXXX", showKeyboardButton: true) { Location = new Point(24, 124), Width = 412 };
        var newPassBox = new TouchTextBox("New password (min 6 chars)", showKeyboardButton: true, isPassword: true) { Location = new Point(24, 204), Width = 412 };

        var resetBtn = TouchButton.Primary("RESET PASSWORD", TouchMetrics.DialogButtonHeight);
        resetBtn.Location = new Point(24, 276);
        resetBtn.Width = 264;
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

        var cancelBtn = TouchButton.Secondary("Cancel", TouchMetrics.DialogButtonHeight);
        cancelBtn.Location = new Point(300, 276);
        cancelBtn.Width = 136;
        cancelBtn.DialogResult = DialogResult.Cancel;

        dlg.Controls.AddRange(new Control[]
        {
            XonitTheme.CreateFieldLabel("USERNAME", 24, 22), userBox,
            XonitTheme.CreateFieldLabel("RECOVERY CODE", 24, 102), codeBox,
            XonitTheme.CreateFieldLabel("NEW PASSWORD (MIN 6 CHARS)", 24, 182), newPassBox,
            resetBtn, cancelBtn
        });
        dlg.ShowDialog(this);
        await Task.CompletedTask;
    }
}
