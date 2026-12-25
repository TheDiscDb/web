using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Forms;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using TheDiscDb.Client;
using TheDiscDb.Components.Pages.Contribute;
using TheDiscDb.Data.Import;
using TheDiscDb.InputModels;
using TheDiscDb.Services;
using TheDiscDb.Services.Server;
using TheDiscDb.Validation;
using TheDiscDb.Web.Data;

namespace TheDiscDb.Components.Pages.Admin;

public class EditContributionRequest
{
    [Required]
    public DateTimeOffset ReleaseDate { get; set; }
    [RequiredUnless(nameof(AsinNotAvailable), ErrorMessage = "ASIN is required")]
    [Asin]
    public string Asin { get; set; } = string.Empty;
    public bool AsinNotAvailable { get; set; }
    [Required]
    [Upc]
    public string Upc { get; set; } = string.Empty;
    public string ReleaseTitle { get; set; } = string.Empty;
    [Required]
    public string ReleaseSlug { get; set; } = string.Empty;
    [Required]
    public string RegionCode { get; set; } = string.Empty;
    [Required]
    public string Locale { get; set; } = string.Empty;
    public UserContributionStatus Status { get; set; } = UserContributionStatus.Pending;
}
