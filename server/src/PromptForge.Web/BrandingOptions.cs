namespace PromptForge.Web;

/// <summary>
/// Display branding for the web UI. Change <c>Branding:AppName</c> in appsettings.json (or the
/// <c>Branding__AppName</c> environment variable) to rename the product without touching code.
/// </summary>
public sealed class BrandingOptions
{
    /// <summary>Configuration section name.</summary>
    public const string SectionName = "Branding";

    /// <summary>Product name shown in the header, page titles and exports.</summary>
    public string AppName { get; set; } = "PromptForge";

    /// <summary>Developer or owner credited in the footer.</summary>
    public string Developer { get; set; } = "Tyran Meyer";
}
