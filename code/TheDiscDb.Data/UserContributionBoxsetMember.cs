namespace TheDiscDb.Web.Data;

using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations.Schema;
using System.Text.Json.Serialization;
using HotChocolate;
using Microsoft.EntityFrameworkCore;
using TheDiscDb.InputModels;

public class UserContributionBoxsetMember
{
    public int Id { get; set; }
    public UserContributionBoxset Boxset { get; set; } = default!;
    public UserContributionDisc? Disc { get; set; }
    public int SortOrder { get; set; }

    public string? ExistingDiscPath { get; set; }
    public string? ExistingDiscName { get; set; }
    public string? ExistingDiscFormat { get; set; }
}
