namespace TheDiscDb.Web.Data;

using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations.Schema;
using System.Text.Json.Serialization;
using HotChocolate;
using Microsoft.EntityFrameworkCore;
using TheDiscDb.InputModels;

public class UserContributionBoxset : IHasId
{
    [JsonIgnore]
    public int Id { get; set; }
    [NotMapped]
    [GraphQLIgnore]
    public string EncodedId { get; set; } = default!;
    [JsonIgnore]
    public string UserId { get; set; } = default!;

    public DateTimeOffset Created { get; set; }
    public UserContributionStatus Status { get; set; } = UserContributionStatus.Pending;

    public string Title { get; set; } = string.Empty;
    public string? SortTitle { get; set; }
    public string Slug { get; set; } = string.Empty;
    public string? FrontImageUrl { get; set; }
    public string? BackImageUrl { get; set; }
    public string? Asin { get; set; }
    public string? Upc { get; set; }
    public DateTimeOffset? ReleaseDate { get; set; }
    public string? Locale { get; set; }
    public string? RegionCode { get; set; }

    public ICollection<UserContributionBoxsetMember> Members { get; set; } = new HashSet<UserContributionBoxsetMember>();
}
