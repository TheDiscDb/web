namespace TheDiscDb.Web.Data;

using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations.Schema;
using System.Text.Json.Serialization;
using HotChocolate;
using Microsoft.EntityFrameworkCore;
using TheDiscDb.InputModels;

public class EngramDisc
{
    public int Id { get; set; }
    public int? EngramReleaseId { get; set; }
    public EngramRelease? EngramRelease { get; set; }
    public string ContentHash { get; set; } = string.Empty;
    public string VolumeLabel { get; set; } = string.Empty;
    public string ContentType { get; set; } = string.Empty;
    public int? DiscNumber { get; set; }
    public int? TmdbId { get; set; }
    public string? DetectedTitle { get; set; }
    public int? DetectedSeason { get; set; }
    public string? ClassificationSource { get; set; }
    public double? ClassificationConfidence { get; set; }
    public string? Upc { get; set; }
    public string? ScanLogPath { get; set; }
    public string EngramVersion { get; set; } = string.Empty;
    public string ExportVersion { get; set; } = string.Empty;
    public int ContributionTier { get; set; }
    public DateTimeOffset ReceivedAt { get; set; }
    public DateTimeOffset? UpdatedAt { get; set; }
    public ICollection<EngramTitle> Titles { get; set; } = new List<EngramTitle>();
}
