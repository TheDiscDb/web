namespace TheDiscDb.Web.Data;

using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations.Schema;
using System.Text.Json.Serialization;
using HotChocolate;
using Microsoft.EntityFrameworkCore;
using TheDiscDb.InputModels;

public class EngramRelease
{
    public int Id { get; set; }
    public string ReleaseId { get; set; } = string.Empty;
    public string? FrontImageUrl { get; set; }
    public string? BackImageUrl { get; set; }
    public DateTimeOffset ReceivedAt { get; set; }
    public DateTimeOffset? UpdatedAt { get; set; }
    public int? UserContributionId { get; set; }
    public UserContribution? UserContribution { get; set; }
    public ICollection<EngramDisc> Discs { get; set; } = new List<EngramDisc>();
}
