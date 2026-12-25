using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Http;
using TheDiscDb.Client;
using TheDiscDb.InputModels;

namespace TheDiscDb.Components.Pages;

public sealed record DiscNavigation(string? PreviousUrl, string? NextUrl);
