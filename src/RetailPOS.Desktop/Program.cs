namespace RetailPOS.Desktop;

internal static class Program
{
    [STAThread]
    private static void Main()
    {
        ApplicationConfiguration.Initialize();
        Application.Run(new Form
        {
            Text = "XONIT Retail POS",
            Width = 1024,
            Height = 680,
            StartPosition = FormStartPosition.CenterScreen
        });
    }
}
