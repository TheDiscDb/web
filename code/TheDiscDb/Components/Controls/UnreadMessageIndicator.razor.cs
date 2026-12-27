using Microsoft.AspNetCore.Components;

namespace TheDiscDb.Components.Controls;

public partial class UnreadMessageIndicator
{
    [Parameter] public bool HasUnreadMessages { get; set; }
    [Parameter] public string HistoryUrl { get; set; } = "";
}
