using Microsoft.AspNetCore.Components;
using TheDiscDb.InputModels;

namespace TheDiscDb.Components.Controls;

public partial class DiscDetailsEditor
{
    [Parameter] public string? Name { get; set; }
    [Parameter] public EventCallback<string?> NameChanged { get; set; }
    [Parameter] public string? Format { get; set; }
    [Parameter] public EventCallback<string?> FormatChanged { get; set; }
    [Parameter] public string? ContentHash { get; set; }
    [Parameter] public EventCallback<string?> ContentHashChanged { get; set; }
    [Parameter] public string? OriginalFormat { get; set; }
    [Parameter] public string? GlobalDiscId { get; set; }
    [Parameter] public bool CanAddContentHash { get; set; }
    [Parameter] public bool ContentHashInputInvalid { get; set; }

    private string FormatOptionValue(string format) =>
        OriginalFormat != null &&
        (string.Equals(OriginalFormat, format, StringComparison.OrdinalIgnoreCase) ||
         (format == DiscFormatConstants.Uhd && string.Equals(OriginalFormat, DiscFormatConstants.FourK, StringComparison.OrdinalIgnoreCase)))
            ? OriginalFormat : format;
}
