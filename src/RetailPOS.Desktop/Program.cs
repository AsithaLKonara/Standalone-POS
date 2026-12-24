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
            services.InitializeAsync().GetAwaiter().GetResult();

            if (services.Auth.RequiresInitialSetupAsync().GetAwaiter().GetResult())
            {
                using var setupForm = new SetupAdminForm(services.Auth);
                if (setupForm.ShowDialog() != DialogResult.OK)
                    return;
            }

            using var loginForm = new LoginForm(services.Auth);
            if (loginForm.ShowDialog() != DialogResult.OK || loginForm.AuthenticatedUser is null)
                return;

            System.Windows.Forms.Application.Run(new MainForm(services, loginForm.AuthenticatedUser, kioskMode));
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
