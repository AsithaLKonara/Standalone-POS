using System.Drawing;
using RetailPOS.Application.Services;
using RetailPOS.Desktop.Components;

namespace RetailPOS.Desktop.Forms;

public sealed class SetupAdminForm : Form
{
    private readonly AuthService _auth;
    private readonly TextBox _usernameBox;
    private readonly TextBox _displayNameBox;
    private readonly TextBox _passwordBox;
    private readonly TextBox _confirmBox;
    private readonly Label _errorLabel;
    private readonly Button _createButton;

    public SetupAdminForm(AuthService auth)
    {
        _auth = auth;

        Text = "XONIT Retail POS — First-Time Administrator Setup";
        XonitTheme.ApplyAppIcon(this);
        StartPosition = FormStartPosition.CenterScreen;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        ClientSize = new Size(440, 400);
        BackColor = XonitTheme.Background;
        Font = XonitTheme.BodyFont;

        var card = new Panel
        {
            BackColor = XonitTheme.Surface,
            Location = new Point(24, 24),
            Size = new Size(392, 352),
            BorderStyle = BorderStyle.FixedSingle
        };

        var title = new Label
        {
            Text = "Create Administrator Account",
            Font = XonitTheme.HeadingFont,
            ForeColor = XonitTheme.DarkNavy,
            Location = new Point(20, 18),
            AutoSize = true
        };

        var subtitle = new Label
        {
            Text = "Configure the single administrator login for this POS terminal.",
            Font = XonitTheme.SmallFont,
            ForeColor = XonitTheme.TextSecondary,
            Location = new Point(20, 48),
            Size = new Size(350, 20)
        };

        _usernameBox = new TextBox { Location = new Point(20, 96), Size = new Size(350, 26), Text = "admin" };
        _displayNameBox = new TextBox { Location = new Point(20, 148), Size = new Size(350, 26), Text = "Store Administrator" };
        _passwordBox = new TextBox { Location = new Point(20, 200), Size = new Size(350, 26), UseSystemPasswordChar = true };
        _confirmBox = new TextBox { Location = new Point(20, 252), Size = new Size(350, 26), UseSystemPasswordChar = true };

        _errorLabel = new Label
        {
            ForeColor = XonitTheme.Danger,
            Font = XonitTheme.SmallFont,
            Location = new Point(20, 282),
            Size = new Size(350, 20)
        };

        _createButton = XonitTheme.CreatePrimaryButton("Create Account");
        _createButton.Location = new Point(20, 304);
        _createButton.Size = new Size(350, 36);
        _createButton.Click += async (_, _) => await CreateAdminAsync();

        card.Controls.AddRange(new Control[]
        {
            title, subtitle,
            MakeLabel("Username", 76), _usernameBox,
            MakeLabel("Display Name", 128), _displayNameBox,
            MakeLabel("Password (min 6 chars)", 180), _passwordBox,
            MakeLabel("Confirm Password", 232), _confirmBox,
            _errorLabel,
            _createButton
        });

        Controls.Add(card);
        AcceptButton = _createButton;
    }

    private static Label MakeLabel(string text, int y) => new()
    {
        Text = text,
        Location = new Point(20, y),
        AutoSize = true,
        ForeColor = XonitTheme.TextPrimary,
        Font = XonitTheme.SmallFont
    };

    private async Task CreateAdminAsync()
    {
        _errorLabel.Text = string.Empty;
        if (_passwordBox.Text != _confirmBox.Text)
        {
            _errorLabel.Text = "Passwords do not match.";
            return;
        }

        _createButton.Enabled = false;
        try
        {
            var result = await _auth.CreateInitialAdminAsync(_usernameBox.Text, _displayNameBox.Text, _passwordBox.Text);
            MessageBox.Show(
                $"Administrator account created.\n\nSave this ONE-TIME recovery code safely:\n\n{result.RecoveryCode}\n\nYou will need it if you ever forget your password.",
                "Save Your Recovery Code",
                MessageBoxButtons.OK,
                MessageBoxIcon.Information);
            DialogResult = DialogResult.OK;
            Close();
        }
        catch (Exception ex)
        {
            _errorLabel.Text = ex.Message;
        }
        finally
        {
            _createButton.Enabled = true;
        }
    }
}
