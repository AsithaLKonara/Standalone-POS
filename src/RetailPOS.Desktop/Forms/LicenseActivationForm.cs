using System.Drawing;
using RetailPOS.Desktop.Components;
using RetailPOS.Infrastructure.Security;

namespace RetailPOS.Desktop.Forms;

public sealed class LicenseActivationForm : Form
{
    private readonly AppServices _services;
    private readonly string _deviceCode;
    private readonly TextBox _codeBox;
    private readonly Label _errorLabel;
    private readonly Button _activateButton;

    public LicensePayload? ActivatedPayload { get; private set; }

    public LicenseActivationForm(AppServices services, string? initialError = null)
    {
        _services = services;
        _deviceCode = services.GetCurrentDeviceCode();

        Text = "XONIT Retail POS — Lifetime License Activation";
        StartPosition = FormStartPosition.CenterScreen;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        ClientSize = new Size(560, 460);
        BackColor = XonitTheme.Background;
        Font = XonitTheme.BodyFont;

        // Navy header banner
        var header = new Panel { Dock = DockStyle.Top, Height = 72, BackColor = XonitTheme.DarkNavy };
        header.Controls.Add(new Label
        {
            Text = "Activate XONIT Retail POS",
            Font = XonitTheme.TitleFont,
            ForeColor = Color.White,
            Location = new Point(24, 14),
            AutoSize = true
        });
        header.Controls.Add(new Label
        {
            Text = "Offline lifetime license · Bound to this computer's hardware",
            Font = XonitTheme.SmallFont,
            ForeColor = Color.FromArgb(190, 210, 240),
            Location = new Point(24, 44),
            AutoSize = true
        });

        var card = XonitTheme.CreateCard(new Padding(22));
        card.Location = new Point(24, 92);
        card.Size = new Size(512, 344);

        var step1 = XonitTheme.CreateFieldLabel("STEP 1 — SEND THIS DEVICE CODE TO XONIT", 20, 18);

        var deviceBox = new TextBox
        {
            Text = _deviceCode,
            ReadOnly = true,
            Font = new Font("Consolas", 13.5f, FontStyle.Bold),
            ForeColor = XonitTheme.Primary,
            BackColor = XonitTheme.PrimarySoft,
            BorderStyle = BorderStyle.FixedSingle,
            Location = new Point(20, 40),
            Size = new Size(346, 32),
            TextAlign = HorizontalAlignment.Center
        };

        var copyBtn = XonitTheme.CreateSecondaryButton("Copy Code", 32);
        copyBtn.Location = new Point(376, 39);
        copyBtn.Size = new Size(116, 32);
        copyBtn.Click += (_, _) =>
        {
            try
            {
                Clipboard.SetText(_deviceCode);
                if (_errorLabel is not null)
                {
                    _errorLabel.ForeColor = XonitTheme.Success;
                    _errorLabel.Text = "Device code copied to clipboard.";
                }
            }
            catch (Exception ex)
            {
                if (_errorLabel is not null)
                {
                    _errorLabel.ForeColor = XonitTheme.Danger;
                    _errorLabel.Text = $"Could not copy to clipboard: {ex.Message}";
                }
            }
        };

        var step2 = XonitTheme.CreateFieldLabel("STEP 2 — ENTER OR PASTE YOUR ACTIVATION CODE", 20, 92);

        _codeBox = new TextBox
        {
            Multiline = true,
            ScrollBars = ScrollBars.Vertical,
            Font = XonitTheme.MonoFont,
            Location = new Point(20, 114),
            Size = new Size(472, 110),
            PlaceholderText = "XONIT1.eyJwcm9kdWN0IjoiWE9OSVQtUkVUQUlMLVBPUyI... (or load a .lic file)"
        };

        _errorLabel = new Label
        {
            Text = initialError ?? string.Empty,
            ForeColor = XonitTheme.Danger,
            Font = XonitTheme.SmallFont,
            Location = new Point(20, 232),
            Size = new Size(472, 38)
        };

        _activateButton = XonitTheme.CreatePrimaryButton("Activate Lifetime License", 40);
        _activateButton.Location = new Point(20, 282);
        _activateButton.Size = new Size(260, 40);
        _activateButton.Click += async (_, _) => await ActivateAsync();

        var loadFileBtn = XonitTheme.CreateSecondaryButton("Load .lic File", 40);
        loadFileBtn.Location = new Point(290, 282);
        loadFileBtn.Size = new Size(110, 40);
        loadFileBtn.Click += async (_, _) => await LoadFileAsync();

        var exitBtn = XonitTheme.CreateSecondaryButton("Exit", 40);
        exitBtn.Location = new Point(408, 282);
        exitBtn.Size = new Size(84, 40);
        exitBtn.DialogResult = DialogResult.Cancel;

        card.Controls.AddRange(new Control[]
        {
            step1, deviceBox, copyBtn,
            step2, _codeBox,
            _errorLabel,
            _activateButton, loadFileBtn, exitBtn
        });

        Controls.Add(card);
        Controls.Add(header);
        CancelButton = exitBtn;
    }

    private async Task LoadFileAsync()
    {
        const long maxLicenseFileBytes = 64 * 1024;
        using var ofd = new OpenFileDialog
        {
            Filter = "License Files (*.lic;*.json;*.txt)|*.lic;*.json;*.txt|All files (*.*)|*.*",
            Title = "Select XONIT License File"
        };
        if (ofd.ShowDialog(this) != DialogResult.OK) return;

        try
        {
            var fileInfo = new FileInfo(ofd.FileName);
            if (!fileInfo.Exists)
            {
                _errorLabel.ForeColor = XonitTheme.Danger;
                _errorLabel.Text = "Selected license file does not exist.";
                return;
            }
            if (fileInfo.Length > maxLicenseFileBytes)
            {
                _errorLabel.ForeColor = XonitTheme.Danger;
                _errorLabel.Text = "License file is too large (maximum allowed size is 64 KB).";
                return;
            }

            _codeBox.Text = await File.ReadAllTextAsync(ofd.FileName);
            _errorLabel.ForeColor = XonitTheme.Danger;
            _errorLabel.Text = string.Empty;
        }
        catch (Exception ex)
        {
            _errorLabel.ForeColor = XonitTheme.Danger;
            _errorLabel.Text = $"Failed to load license file: {ex.Message}";
        }
    }

    private async Task ActivateAsync()
    {
        _errorLabel.ForeColor = XonitTheme.Danger;
        _errorLabel.Text = string.Empty;
        _activateButton.Enabled = false;
        try
        {
            var result = await _services.ActivateLicenseAsync(_codeBox.Text);
            if (!result.IsValid || result.Payload is null)
            {
                _errorLabel.Text = result.Error ?? "Invalid activation code.";
                return;
            }

            ActivatedPayload = result.Payload;
            MessageBox.Show(
                $"License activated successfully!\n\nStore: {result.Payload.CustomerName}\nEdition: {result.Payload.Edition}\nDevice: {result.Payload.InstallationId}\n\nThank you for choosing XONIT Retail POS.",
                "Activation Successful",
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
            _activateButton.Enabled = true;
        }
    }
}
