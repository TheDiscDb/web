namespace TheDiscDb.Web.Data;

using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations.Schema;
using System.Text.Json.Serialization;
using HotChocolate;
using Microsoft.EntityFrameworkCore;
using TheDiscDb.InputModels;

public class EngramTitle
{
    public int Id { get; set; }
    public int EngramDiscId { get; set; }
    public int TitleIndex { get; set; }
    public string? SourceFilename { get; set; }
    public int? DurationSeconds { get; set; }
    public long? SizeBytes { get; set; }
    public int? ChapterCount { get; set; }
    public int? SegmentCount { get; set; }
    public string? SegmentMap { get; set; }
    public string? TitleType { get; set; }
    public string? Season { get; set; }
    public string? Episode { get; set; }
    public double? MatchConfidence { get; set; }
    public string? MatchSource { get; set; }
    public string? Edition { get; set; }
    public EngramDisc Disc { get; set; } = null!;
}
