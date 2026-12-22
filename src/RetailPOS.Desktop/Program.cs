using RetailPOS.Desktop.Forms;
using RetailPOS.Infrastructure.Database;

namespace RetailPOS.Desktop;

internal static class Program
{
    [STAThread]
    private static void Main()
    {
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

            System.Windows.Forms.Application.Run(new MainForm(services, loginForm.AuthenticatedUser));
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
