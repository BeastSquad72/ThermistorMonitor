using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;

namespace ThermistorMonitor.App;

/// <summary>Pop-up form for the Google Sheets settings. OK is enabled only when the form is complete.</summary>
public partial class GoogleSheetsDialog : Window
{
    /// <summary>What the user typed in the link box (kept so the form can be re-opened pre-filled).</summary>
    public string SheetLink { get; private set; } = "";
    /// <summary>Just the spreadsheet ID, extracted from the link.</summary>
    public string SheetId { get; private set; } = "";
    public string ApiKey { get; private set; } = "";
    public string SheetRange { get; private set; } = "Sheet1!A2:B";

    public string ExecUrl { get; private set; } = string.Empty;

    public GoogleSheetsDialog(string sheetLink = "", string apiKey = "", string sheetRange = "Sheet1!A2:B", string execUrl ="")
    {
        InitializeComponent();
        ExecUrlBox.Text = execUrl;
        SheetLinkBox.Text = sheetLink;
        ApiKeyBox.Password = apiKey;
        RangeBox.Text = string.IsNullOrWhiteSpace(sheetRange) ? "Sheet1!A2:B" : sheetRange;

        Loaded += (_, _) => SheetLinkBox.Focus();
        UpdateOkButton();
    }

    // One handler for all three fields (TextChanged and PasswordChanged both pass RoutedEventArgs-based args).
    private void Field_Changed(object sender, RoutedEventArgs e) => UpdateOkButton();

    private void UpdateOkButton()
    {
        if (OkButton == null) return;   // events can fire while the form is still being built
        OkButton.IsEnabled = SheetLinkBox.Text.Trim().Length > 0
                          && ApiKeyBox.Password.Trim().Length > 0
                          && RangeBox.Text.Trim().Length > 0;
    }

    private void Ok_Click(object sender, RoutedEventArgs e)
    {
        SheetLink = SheetLinkBox.Text.Trim();
        SheetId = ExtractSpreadsheetId(SheetLink);
        ApiKey = ApiKeyBox.Password.Trim();
        SheetRange = RangeBox.Text.Trim();

        string exec = ExecUrlBox.Text.Trim();
        if (exec.Length > 0 && !(Uri.TryCreate(exec, UriKind.Absolute, out var u) &&
                                 u.Scheme == Uri.UriSchemeHttps && u.Host == "script.google.com"))
        {
            MessageBox.Show(this, "The upload URL should be the Apps Script link (https://script.google.com/.../exec).",
                            "Google Sheets settings");
            return;
        }
        ExecUrl = exec;

        DialogResult = true;   // closes the window and returns true to the caller
    }

    /// <summary>Accepts a full sheet URL or a bare ID and returns just the ID.</summary>
    public static string ExtractSpreadsheetId(string input)
    {
        input = input.Trim();
        var m = Regex.Match(input, @"/d/([a-zA-Z0-9-_]+)");
        return m.Success ? m.Groups[1].Value : input;
    }
}
