using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.Configuration;

namespace TheDiscDb.Client.Pages.Contribute;

public partial class Index : ComponentBase
{
    [Inject]
    IConfiguration Configuration { get; set; } = default!;

    private bool DiscFirstFlow => this.Configuration.GetValue<bool>("Contributions:DiscFirstFlow");

}