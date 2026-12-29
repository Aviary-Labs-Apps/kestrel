namespace Kestrel.Views;

using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Wpf.Ui.Controls;

/// <summary>
/// Interaction logic for AboutDialog.xaml
/// </summary>
public partial class AboutDialog : FluentWindow
{
    public const string KestrelRepositoryUrl = "https://github.com/Aviary-Labs-Apps/kestrel";
    public const string AviaryLabsRepositoryUrl = "https://github.com/Aviary-Labs-Apps";

    public AboutDialog()
    {
        InitializeComponent();
    }

    /// <summary>
    /// Validates that a URL is one of the allowed HTTPS GitHub links before launching a browser.
    /// </summary>
    public static bool IsAllowedAboutUrl(string? url)
    {
        if (string.IsNullOrWhiteSpace(url) || !Uri.TryCreate(url, UriKind.Absolute, out Uri? uri))
        {
            return false;
        }

        if (!string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase) ||
            !string.Equals(uri.Host, "github.com", StringComparison.OrdinalIgnoreCase) ||
            !uri.IsDefaultPort)
        {
            return false;
        }

        string normalized = uri.GetLeftPart(UriPartial.Path).TrimEnd('/');
        return string.Equals(normalized, KestrelRepositoryUrl, StringComparison.OrdinalIgnoreCase) ||
               string.Equals(normalized, AviaryLabsRepositoryUrl, StringComparison.OrdinalIgnoreCase);
    }

    private void OnRepositoryLinkMouseUp(object sender, MouseButtonEventArgs e)
    {
        if (sender is System.Windows.Controls.TextBlock { Tag: string url })
        {
            TryOpenAllowedUrl(url);
        }
    }

    private void Close_Click(object sender, RoutedEventArgs e)
    {
        Close();
    }

    private static void TryOpenAllowedUrl(string url)
    {
        if (!IsAllowedAboutUrl(url))
        {
            return;
        }

        try
        {
            Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
        }
        catch
        {
            // Shell launch failed; ignore gracefully rather than crashing the modal.
        }
    }
}
