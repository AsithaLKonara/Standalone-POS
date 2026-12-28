using RetailPOS.Desktop.Forms;
using RetailPOS.Infrastructure.Database;

namespace RetailPOS.Desktop;

internal static class Program
{
    private const string SingleInstanceMutexName = @"Global\XONIT_RetailPOS";

    [STAThread]
    private static void Main(string[] args)
    {
        using var mutex = new Mutex(true, SingleInstanceMutexName, out var isNewInstance);
        if (!isNewInstance)
        {
            MessageBox.Show(
                "XONIT Retail POS is already running on this workstation.",
                "Already Running",
                MessageBoxButtons.OK,
                MessageBoxIcon.Information);
            return;
        }

        var kioskMode = args.Any(a => string.Equals(a, "--kiosk", StringComparison.OrdinalIgnoreCase));
        ApplicationConfiguration.Initialize();

        using var services = new AppServices(new AppDataPaths());
        try
        {
            services.EnsureDatabaseReadyAsync().GetAwaiter().GetResult();

            // Hardware-bound offline lifetime license gate (prevents copying software/DB to another PC)
            var licenseStatus = services.ValidateStoredLicenseAsync().GetAwaiter().GetResult();
            while (!licenseStatus.IsValid)
            {
                using var activationForm = new LicenseActivationForm(services, licenseStatus.Error);
                if (activationForm.ShowDialog() != DialogResult.OK)
                    return;

                licenseStatus = services.ValidateStoredLicenseAsync().GetAwaiter().GetResult();
            }

            services.InitializePostLicenseAsync().GetAwaiter().GetResult();

            if (services.Auth.RequiresInitialSetupAsync().GetAwaiter().GetResult())
            {
                using var setupForm = new SetupAdminForm(services.Auth);
                if (setupForm.ShowDialog() != DialogResult.OK)
                    return;
            }

            while (true)
            {
                using var loginForm = new LoginForm(services.Auth);
                if (loginForm.ShowDialog() != DialogResult.OK || loginForm.AuthenticatedUser is null)
                    return;

                // Mandatory morning Shift Opening gate before entering the POS dashboard
                var shiftReady = ShiftWorkflow.EnsureShiftOpenAsync(services, loginForm.AuthenticatedUser).GetAwaiter().GetResult();
                if (!shiftReady)
                    continue;

                System.Windows.Forms.Application.Run(new MainForm(services, loginForm.AuthenticatedUser, kioskMode));
                break;
            }
        }
        catch (Exception ex)
        {
            services.Logger.Fatal(ex, "Fatal error starting XONIT Retail POS.");
            MessageBox.Show(
                $"Unable to start XONIT Retail POS:\n\n{ex.Message}",
                "Startup Error",
                MessageBoxButtons.OK,
                MessageBoxIcon.Error);
        }
    }
}
