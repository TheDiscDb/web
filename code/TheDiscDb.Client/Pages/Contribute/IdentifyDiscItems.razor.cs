using System.Globalization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.QuickGrid;
using StrawberryShake;
using Syncfusion.Blazor.Inputs;
using Syncfusion.Blazor.Notifications;
using Syncfusion.Blazor.SplitButtons;
using TheDiscDb.Client.Contributions;
using TheDiscDb.Chapters;

namespace TheDiscDb.Client.Pages.Contribute;

[Authorize]
public partial class IdentifyDiscItems : CancellableComponentBase
{
    [Parameter]
    public string? ContributionId { get; set; }

    [Parameter]
    public string? DiscId { get; set; }

    [Inject]
    private NavigationManager NavigationManager { get; set; } = null!;

    [Inject]
    public IContributionClient ContributionClient { get; set; } = default!;

    [Inject]
    public GetDiscDetailByContentHashQuery? ContentHashQuery { get; set; }

    [Inject]
    private IClipboardService ClipboardService { get; set; } = null!;

    private string? mediaType = null;
    private IQueryable<IGetDiscLogs_DiscLogs_DiscLogs_Info_Titles>? filteredTitles = null;
    private IQueryable<IGetDiscLogs_DiscLogs_DiscLogs_Info_Titles>? allTitles = null;
    private IGetDiscLogs_DiscLogs_DiscLogs_Disc? disc = null;
    private IGetDiscDetailByContentHash_MediaItems_Nodes? readOnlyItem = null;
    private IGetDiscDetailByContentHash_MediaItems_Nodes_Releases? readOnlyRelease = null;
    private IGetDiscDetailByContentHash_MediaItems_Nodes_Releases_Discs? readOnlyDisc = null;
    private IQueryable<IGetDiscDetailByContentHash_MediaItems_Nodes_Releases_Discs_Titles>? readOnlyTitles = null;
    private readonly Dictionary<IGetDiscLogs_DiscLogs_DiscLogs_Info_Titles, ItemIdentification> identifiedTitles = new Dictionary<IGetDiscLogs_DiscLogs_DiscLogs_Info_Titles, ItemIdentification>();
#pragma warning disable IDE0044 // Add readonly modifier
    private IGetEpisodeNames_EpisodeNames? episodeNames;
#pragma warning restore IDE0044 // Add readonly modifier
    private IGetExternalDataForContribution_ExternalDataForContribution_ExternalMetadata? ExternalMetadata = null;
    private IGetDiscLogs_DiscLogs_DiscLogs_Contribution? contribution;
    private bool markedIncomplete;
    private bool incompleteStatusBusy;
    private bool IsDoneButtonDisabled => callInProgress || incompleteStatusBusy || (identifiedTitles.Count == 0 && !markedIncomplete);

    private void OnMarkedIncompleteChanged(bool value) => markedIncomplete = value;
    private void OnIncompleteStatusBusyChanged(bool value) => incompleteStatusBusy = value;

    // A hacky way to prevent multiple network calls at once
    private bool callInProgress = false;

    private bool commentColumnVisible = false;
    private string? loadError;

    bool showEpisodeDialog = false;
    IdentifyItemDialog? episodeDialog;

    bool showItemDialog = false;
    IdentifyItemDialog? itemDialog;

    bool showChapterDialog = false;
    IdentifyChapterDialog? chapterDialog;
    bool clipboardHasChapters = false;
    List<string>? clipboardChapterNames;
    string? clipboardWarning;
    List<string?>? chapterTitlesSnapshot;

    bool showAudioTrackDialog = false;
    IdentifyTrackDialog? audioTrackDialog;
    bool showSubtitleTrackDialog = false;
    IdentifyTrackDialog? subtitleTrackDialog;

    SfToast? toast;
    string? toastContent;
    ItemIdentification? currentItem;

    private int[] sortedUniqueLengths = [];
    private int[] lengthRange = [0, 0];
    private string searchText = string.Empty;
    private int quickGridVersion = 0;
    private bool hasCustomSort = false;
    private readonly GridSort<IGetDiscLogs_DiscLogs_DiscLogs_Info_Titles> SortSegmentNumber = GridSort<IGetDiscLogs_DiscLogs_DiscLogs_Info_Titles>.ByAscending(t => ParseSegmentNumber(t.SegmentMap));
    private readonly GridSort<IGetDiscLogs_DiscLogs_DiscLogs_Info_Titles> SortPlaylistNumber = GridSort<IGetDiscLogs_DiscLogs_DiscLogs_Info_Titles>.ByAscending(t => ParsePlaylistNumber(t.Playlist));
    private readonly GridSort<IGetDiscLogs_DiscLogs_DiscLogs_Info_Titles> SortDuration = GridSort<IGetDiscLogs_DiscLogs_DiscLogs_Info_Titles>.ByAscending(t => ParseLengthToSeconds(t.Length));
    private readonly GridSort<IGetDiscLogs_DiscLogs_DiscLogs_Info_Titles> SortDisplaySize = GridSort<IGetDiscLogs_DiscLogs_DiscLogs_Info_Titles>.ByAscending(t => ParseDisplaySizeToBytes(t.DisplaySize));
    private GridSort<IGetDiscLogs_DiscLogs_DiscLogs_Info_Titles> SortName => GridSort<IGetDiscLogs_DiscLogs_DiscLogs_Info_Titles>.ByAscending(t => GetTitle(t));
    private GridSort<IGetDiscLogs_DiscLogs_DiscLogs_Info_Titles> SortType => GridSort<IGetDiscLogs_DiscLogs_DiscLogs_Info_Titles>.ByAscending(t => GetIdentifyButtonText(t));
    
    protected override async Task OnInitializedAsync()
    {
        var input = new DiscLogsInput
        {
            ContributionId = this.ContributionId!,
            DiscId = this.DiscId!
        };
        var response = await this.ContributionClient.GetDiscLogs.ExecuteAsync(input, this.CancellationToken);
        if (response?.Data != null && response.IsSuccessResult())
        {
            var discLogs = response.Data.DiscLogs.DiscLogs;
            if (discLogs == null)
            {
                this.loadError = "This disc does not have uploaded logs yet, so it cannot be identified here.";
                return;
            }

            this.disc = discLogs.Disc;
            this.contribution = discLogs.Contribution;
            this.markedIncomplete = disc?.IsPartial == true;

            if (discLogs.Info != null)
            {
                this.allTitles = discLogs.Info.Titles.AsQueryable();
                this.filteredTitles = allTitles;
                InitializeLengthFilter();

                this.commentColumnVisible = MakeMkv.IdentifyTitlePresentation.HasCommentColumn(this.allTitles.Select(t => t.JavaComment));

                if (allTitles != null && disc?.Items != null)
                {
                    var matchedTitles = new HashSet<IGetDiscLogs_DiscLogs_DiscLogs_Info_Titles>();
                    foreach (IGetDiscLogs_DiscLogs_DiscLogs_Disc_Items item in disc.Items)
                    {
                        IGetDiscLogs_DiscLogs_DiscLogs_Info_Titles? title = ContributionDiscTitleMatcher.FindMatch(
                            this.allTitles,
                            matchedTitles,
                            item.Source,
                            item.SegmentMap,
                            item.ChapterCount,
                            item.Size,
                            t => t.Playlist,
                            t => t.SegmentMap,
                            t => t.ChapterCount,
                            t => t.DisplaySize);
                        if (title != null)
                        {
                            matchedTitles.Add(title);
                            var existingItem = new ItemIdentification
                            {
                                DatabaseId = item.EncodedId,
                                Title = title,
                                Type = item.Type,
                                ItemTitle = item.Name,
                                Description = item.Description
                            };

                            if (!string.IsNullOrEmpty(item.Season))
                            {
                                existingItem.Episode = new EpisodeIdentification
                                {
                                    Season = item.Season,
                                    Episode = item.Episode
                                };
                            }

                            InitializeChapters(item, existingItem);
                            InitializeAudioTracks(item, existingItem, title);
                            InitializeSubtitleTracks(item, existingItem, title);

                            identifiedTitles.Add(title, existingItem);
                        }
                    }
                }

                if (discLogs.Contribution != null)
                {
                    var contribution = discLogs.Contribution;
                    if (!string.IsNullOrEmpty(contribution.MediaType))
                    {
                        this.mediaType = contribution.MediaType;
                    }
                }
            }
            else if (this.disc != null && !string.IsNullOrEmpty(this.disc.ContentHash))
            {
                if (!await LoadReadOnlyDiscAsync(this.disc.ContentHash))
                {
                    this.loadError = "This disc does not have uploaded logs yet, so it cannot be identified here.";
                }
            }
        }
        else
        {
            this.loadError = "This disc does not have uploaded logs yet, so it cannot be identified here.";
        }

        if (!string.IsNullOrEmpty(this.mediaType) && this.mediaType.Equals("series", StringComparison.OrdinalIgnoreCase))
        {
            var episodeResults = await ContributionClient.GetEpisodeNames.ExecuteAsync(new EpisodeNamesInput
            {
                ContributionId = this.ContributionId!
            }, this.CancellationToken);
            if (episodeResults?.Data != null && episodeResults.IsSuccessResult())
            {
                this.episodeNames = episodeResults.Data.EpisodeNames;
            }
        }

        var externalMetadataResponse = await ContributionClient.GetExternalDataForContribution.ExecuteAsync(new ExternalDataForContributionInput
        {
            ContributionId = this.ContributionId!
        }, this.CancellationToken);

        if (externalMetadataResponse?.Data != null && externalMetadataResponse.IsSuccessResult())
        {
            this.ExternalMetadata = externalMetadataResponse.Data.ExternalDataForContribution.ExternalMetadata;
        }
        else if (externalMetadataResponse?.Errors != null)
        {
            foreach (var error in externalMetadataResponse.Errors)
            {
                toastContent = "Error retrieving external metadata: " + error.Message;
                await toast!.ShowAsync();
            }
        }
    }

    private async Task<bool> LoadReadOnlyDiscAsync(string contentHash)
    {
        if (this.ContentHashQuery == null)
        {
            return false;
        }

        var result = await this.ContentHashQuery.ExecuteAsync(contentHash, templates: null, cancellationToken: this.CancellationToken);
        if (!result.IsSuccessResult())
        {
            return false;
        }

        foreach (var item in result.Data?.MediaItems?.Nodes ?? [])
        {
            foreach (var release in item.Releases ?? [])
            {
                var matchingDisc = release.Discs?.FirstOrDefault(candidate =>
                    string.Equals(candidate.ContentHash, contentHash, StringComparison.OrdinalIgnoreCase));
                if (matchingDisc != null)
                {
                    this.readOnlyItem = item;
                    this.readOnlyRelease = release;
                    this.readOnlyDisc = matchingDisc;
                    this.readOnlyTitles = matchingDisc.Titles?.AsQueryable();
                    return true;
                }
            }
        }

        return false;
    }

    private string? ReadOnlyDiscUrl =>
        readOnlyItem?.Type != null && !string.IsNullOrEmpty(readOnlyItem.Slug) &&
        !string.IsNullOrEmpty(readOnlyRelease?.Slug) && readOnlyDisc != null
            ? $"/{readOnlyItem.Type.ToLowerInvariant()}/{readOnlyItem.Slug}/releases/{readOnlyRelease.Slug}/discs/{SlugOrIndex.Create(readOnlyDisc.Slug, readOnlyDisc.Index).UrlValue}"
            : null;

    private string? GetReadOnlyTitleEditUrl(IGetDiscDetailByContentHash_MediaItems_Nodes_Releases_Discs_Titles title)
    {
        if (ReadOnlyDiscUrl is not { } discUrl || string.IsNullOrEmpty(title.SourceFile))
        {
            return null;
        }
        var extension = NavigationExtensions.GetExtension(title.SourceFile);
        return $"{discUrl}/{NavigationExtensions.GetFile(title.SourceFile)}/{(string.IsNullOrEmpty(extension) ? "-" : extension)}/edit";
    }

    private static void InitializeAudioTracks(IGetDiscLogs_DiscLogs_DiscLogs_Disc_Items item, ItemIdentification existingItem, IGetDiscLogs_DiscLogs_DiscLogs_Info_Titles title)
        => existingItem.AudioTracks.AddRange(TrackLabels.FromSegments<AudioTrackItem>(title, AudioTrackItem.SegmentType, i => item.AudioTracks?.FirstOrDefault(t => t.Index == i)?.Title));

    private static void InitializeSubtitleTracks(IGetDiscLogs_DiscLogs_DiscLogs_Disc_Items item, ItemIdentification existingItem, IGetDiscLogs_DiscLogs_DiscLogs_Info_Titles title)
        => existingItem.SubtitleTracks.AddRange(TrackLabels.FromSegments<SubtitleTrackItem>(title, SubtitleTrackItem.SegmentType, i => item.SubtitleTracks?.FirstOrDefault(t => t.Index == i)?.Title));

    private static void InitializeChapters(IGetDiscLogs_DiscLogs_DiscLogs_Disc_Items item, ItemIdentification existingItem)
    {
        if (item.Chapters != null && item.Chapters.Count > 0)
        {
            int chapterIndex = 1;
            foreach (var chapter in item.Chapters)
            {
                existingItem.Chapters.Add(new ChapterItem
                {
                    Index = chapter.Index,
                    Title = chapter.Title
                });
                ++chapterIndex;
            }

            // Add empty chapters if needed
            for (int i = chapterIndex; i <= item.ChapterCount; i++)
            {
                existingItem.Chapters.Add(new ChapterItem
                {
                    Index = i,
                    Title = ""
                });
            }
        }
        else if (item.ChapterCount > 0)
        {
            for (int i = 0; i < item.ChapterCount; i++)
            {
                existingItem.Chapters.Add(new ChapterItem
                {
                    Index = i + 1,
                    Title = ""
                });
            }
        }
    }

    bool IsIdentified(IGetDiscLogs_DiscLogs_DiscLogs_Info_Titles title)
    {
        return identifiedTitles.ContainsKey(title);
    }

    string GetIdentifyButtonText(IGetDiscLogs_DiscLogs_DiscLogs_Info_Titles title)
    {
        if (identifiedTitles.TryGetValue(title, out var item))
        {
            return item.Type;
        }

        return "Identify";
    }

    string GetTitle(IGetDiscLogs_DiscLogs_DiscLogs_Info_Titles title)
    {
        if (identifiedTitles.TryGetValue(title, out var item))
        {
            return item.ItemTitle;
        }

        return "";
    }

    string GetSeason(IGetDiscLogs_DiscLogs_DiscLogs_Info_Titles title)
    {
        if (identifiedTitles.TryGetValue(title, out var item))
        {
            return item?.Episode?.Season ?? "";
        }

        return "";
    }

    string GetEpisode(IGetDiscLogs_DiscLogs_DiscLogs_Info_Titles title)
    {
        if (identifiedTitles.TryGetValue(title, out var item))
        {
            return item?.Episode?.Episode ?? "";
        }

        return "";
    }

    void NameAudioTracks(IGetDiscLogs_DiscLogs_DiscLogs_Info_Titles title)
    {
        if (identifiedTitles.TryGetValue(title, out var item))
        {
            this.currentItem = item;
            if (item.AudioTracks.Count == 0)
            {
                item.AudioTracks.AddRange(TrackLabels.FromSegments<AudioTrackItem>(title, AudioTrackItem.SegmentType));
            }
            this.showAudioTrackDialog = true;
        }
    }

    string GetChapterIconCss(IGetDiscLogs_DiscLogs_DiscLogs_Info_Titles title)
    {
        string css = "e-icons e-changes-track";
        
        if (identifiedTitles.TryGetValue(title, out var item))
        {
            if (item.Chapters != null && item.Chapters.Any(c => !string.IsNullOrEmpty(c.Title)))
            {
                return css + " iconIndicator";
            }
        }

        return css;
    }

    string GetChapterButtonToolTip(IGetDiscLogs_DiscLogs_DiscLogs_Info_Titles title)
    {
        if (identifiedTitles.TryGetValue(title, out var item))
        {
            if (item.Chapters != null && item.Chapters.Any(c => !string.IsNullOrEmpty(c.Title)))
            {
                return "Edit Chapter Labels";
            }
        }

        return "Label Chapters";
    }

    bool HasAudioSegments(IGetDiscLogs_DiscLogs_DiscLogs_Info_Titles title) => title.Segments.Any(s => MakeMkv.IdentifyTitlePresentation.IsAudio(s.Type));

    bool HasAudioTracks(IGetDiscLogs_DiscLogs_DiscLogs_Info_Titles title) => identifiedTitles.TryGetValue(title, out var item) && item.AudioTracks != null && item.AudioTracks.Any(c => !string.IsNullOrEmpty(c.Title));

    string GetAudioIconCss(IGetDiscLogs_DiscLogs_DiscLogs_Info_Titles title)
    {
        string css = "e-icons e-audio";

        if (HasAudioTracks(title))
        {
            return css + " iconIndicator";
        }

        return css;
    }

    string GetAudioButtonToolTip(IGetDiscLogs_DiscLogs_DiscLogs_Info_Titles title)
    {
        if (HasAudioTracks(title))
        {
            return "Edit Audio Track Labels";
        }

        return "Label Audio Tracks";
    }

    void NameSubtitleTracks(IGetDiscLogs_DiscLogs_DiscLogs_Info_Titles title)
    {
        if (identifiedTitles.TryGetValue(title, out var item))
        {
            this.currentItem = item;
            if (item.SubtitleTracks.Count == 0)
            {
                item.SubtitleTracks.AddRange(TrackLabels.FromSegments<SubtitleTrackItem>(title, SubtitleTrackItem.SegmentType));
            }
            this.showSubtitleTrackDialog = true;
        }
    }

    bool HasSubtitleSegments(IGetDiscLogs_DiscLogs_DiscLogs_Info_Titles title) => title.Segments.Any(s => MakeMkv.IdentifyTitlePresentation.IsSubtitle(s.Type));

    bool HasSubtitleTracks(IGetDiscLogs_DiscLogs_DiscLogs_Info_Titles title) => identifiedTitles.TryGetValue(title, out var item) && item.SubtitleTracks != null && item.SubtitleTracks.Any(c => !string.IsNullOrEmpty(c.Title));

    string GetSubtitleIconCss(IGetDiscLogs_DiscLogs_DiscLogs_Info_Titles title)
    {
        string css = "e-icons e-translate";

        if (HasSubtitleTracks(title))
        {
            return css + " iconIndicator";
        }

        return css;
    }

    string GetSubtitleButtonToolTip(IGetDiscLogs_DiscLogs_DiscLogs_Info_Titles title)
    {
        if (HasSubtitleTracks(title))
        {
            return "Edit Subtitle Track Labels";
        }

        return "Label Subtitle Tracks";
    }

    async Task InputChapters(IGetDiscLogs_DiscLogs_DiscLogs_Info_Titles title)
    {
        if (identifiedTitles.TryGetValue(title, out var item))
        {
            this.currentItem = item;
            if (item.Chapters.Count == 0)
            {
                for (int i = 0; i < title.ChapterCount; i++)
                {
                    item.Chapters.Add(new ChapterItem
                    {
                        Index = i + 1,
                        Title = ""
                    });
                }
            }

            // search for chapters on other discs in the same contribution
            if (this.disc != null)
            {
                foreach (IGetDiscLogs_DiscLogs_DiscLogs_Contribution_Discs disc in this.contribution!.Discs)
                {
                    if (disc.EncodedId != this.disc.EncodedId)
                    {
                        IEnumerable<IGetDiscLogs_DiscLogs_DiscLogs_Contribution_Discs_Items> matchingItems = disc.Items.Where(it => it.Chapters.Count == item.Chapters.Count);
                        if (matchingItems.Any())
                        {
                            item.ChapterMatches[disc] = matchingItems;
                        }
                    }
                }
            }

            await CheckClipboardForChapters();

            this.chapterTitlesSnapshot = item.Chapters.Select(c => c.Title).ToList();
            this.showChapterDialog = true;
        }
    }

    Task EditTitle(IGetDiscLogs_DiscLogs_DiscLogs_Info_Titles title)
    {
        if (identifiedTitles.TryGetValue(title, out var item))
        {
            this.currentItem = item;

            if (item.Type.Equals("Episode", StringComparison.OrdinalIgnoreCase))
            {
                this.showEpisodeDialog = true;
            }
            else
            {
                // Pop up dialog to ask for the title and description
                this.showItemDialog = true;
            }

        }

        return Task.CompletedTask;
    }

    async Task RemoveIdentification(IGetDiscLogs_DiscLogs_DiscLogs_Info_Titles title)
    {
        if (identifiedTitles.TryGetValue(title, out var item))
        {
            var result = await this.ContributionClient.DeleteItemFromDisc.ExecuteAsync(new DeleteItemFromDiscInput
            {
                ContributionId = this.ContributionId!,
                DiscId = this.DiscId!,
                ItemId = item.DatabaseId!
            });

            if (result.IsSuccessResult())
            {
                identifiedTitles.Remove(title);
                this.StateHasChanged();
            }
            else
            {
                toastContent = "Error removing identified item";
                await toast!.ShowAsync();
            }
        }
    }

    private Task ItemSelected(IGetDiscLogs_DiscLogs_DiscLogs_Info_Titles title, MenuEventArgs args)
    {
        string type = args.Item.HtmlAttributes["data-type"].ToString() ?? "Unknown";

        this.currentItem = new ItemIdentification
        {
            Title = title,
            Type = type,
            ItemTitle = ""
        };

        if (type.Equals("Episode", StringComparison.OrdinalIgnoreCase))
        {
            // Pop up dialog to ask for the season and the episode number
            this.currentItem.Episode = new EpisodeIdentification();
            this.showEpisodeDialog = true;
        }
        else
        {
            if (type.Equals("MainMovie", StringComparison.OrdinalIgnoreCase) && this.ExternalMetadata != null)
            {
                this.currentItem.ItemTitle = this.ExternalMetadata.Title;
                // TODO: Should there be a year on the current item?
            }

            // Pop up dialog to ask for the title and description
            this.showItemDialog = true;
        }

        return Task.CompletedTask;
    }

    public async Task HandleValidChapterSubmit()
    {
        if (await SaveLabelsAsync(this.currentItem?.Chapters, c => c.Title, async (item, c) => await this.ContributionClient.AddChapterToItem.ExecuteAsync(new AddChapterToItemInput
        {
            ContributionId = this.ContributionId!,
            DiscId = this.DiscId!,
            ItemId = item.DatabaseId!,
            ChapterIndex = c.Index,
            ChapterName = c.Title!
        }), "Error adding chapter"))
        {
            await this.chapterDialog!.HideAsync();
        }
    }

    public async Task HandleValidAudioTrackSubmit()
    {
        if (await SaveLabelsAsync(this.currentItem?.AudioTracks, t => t.Title, async (item, t) => await this.ContributionClient.AddAudioTrackToItem.ExecuteAsync(new AddAudioTrackToItemInput
        {
            ContributionId = this.ContributionId!,
            DiscId = this.DiscId!,
            ItemId = item.DatabaseId!,
            TrackIndex = t.Index,
            TrackName = t.Title!
        }), "Error naming audio track"))
        {
            await this.audioTrackDialog!.HideAsync();
        }
    }

    public async Task HandleValidSubtitleTrackSubmit()
    {
        if (await SaveLabelsAsync(this.currentItem?.SubtitleTracks, t => t.Title, async (item, t) => await this.ContributionClient.AddSubtitleTrackToItem.ExecuteAsync(new AddSubtitleTrackToItemInput
        {
            ContributionId = this.ContributionId!,
            DiscId = this.DiscId!,
            ItemId = item.DatabaseId!,
            TrackIndex = t.Index,
            TrackName = t.Title!
        }), "Error naming subtitle track"))
        {
            await this.subtitleTrackDialog!.HideAsync();
        }
    }

    /// <summary>
    /// Saves every label that has a title, showing <paramref name="errorMessage"/> for each failure and continuing.
    /// Returns false when nothing was attempted because there is no current item or another call is in progress.
    /// </summary>
    private async Task<bool> SaveLabelsAsync<T>(IEnumerable<T>? labels, Func<T, string?> getTitle, Func<ItemIdentification, T, Task<IOperationResult>> save, string errorMessage)
    {
        if (this.currentItem is not { } item || labels == null || this.callInProgress)
        {
            return false;
        }

        foreach (var label in labels.Where(l => !string.IsNullOrEmpty(getTitle(l))))
        {
            IOperationResult response;
            this.callInProgress = true;
            try
            {
                response = await save(item, label);
            }
            finally
            {
                this.callInProgress = false;
            }

            if (!response.IsSuccessResult())
            {
                await ShowToastAsync(errorMessage);
            }
        }

        return true;
    }

    private enum ItemSaveOutcome
    {
        Skipped,
        Saved,
        EditFailed,
        AddFailed
    }

    /// <summary>
    /// Adds or updates the current item on the disc and records it as identified on success.
    /// <paramref name="noun"/> ("item" or "episode") is used in the error toast.
    /// </summary>
    private async Task<ItemSaveOutcome> SaveCurrentItemAsync(string noun)
    {
        if (this.currentItem is not { } item || this.callInProgress)
        {
            return ItemSaveOutcome.Skipped;
        }

        bool isEdit = IdentifiedItemSubmission.GetSubmissionKind(item.DatabaseId) == ItemSubmissionKind.Edit;
        this.callInProgress = true;
        try
        {
            if (isEdit)
            {
                var updateResponse = await this.ContributionClient.EditItemOnDisc.ExecuteAsync(item.ToEditInput(this.ContributionId!, this.DiscId!));
                if (!updateResponse.IsSuccessResult())
                {
                    await ShowToastAsync($"Error updating identified {noun}");
                    return ItemSaveOutcome.EditFailed;
                }
            }
            else
            {
                var response = await this.ContributionClient.AddItemToDisc.ExecuteAsync(item.ToAddInput(this.ContributionId!, this.DiscId!));
                if (response?.Data?.AddItemToDisc == null || !response.IsSuccessResult())
                {
                    await ShowToastAsync($"Error adding identified {noun}");
                    return ItemSaveOutcome.AddFailed;
                }

                item.DatabaseId = response.Data.AddItemToDisc.UserContributionDiscItem!.EncodedId;
            }
        }
        finally
        {
            this.callInProgress = false;
        }

        this.identifiedTitles[item.Title] = item;
        this.StateHasChanged();
        return ItemSaveOutcome.Saved;
    }

    private async Task ShowToastAsync(string message)
    {
        this.toastContent = message;
        await this.toast!.ShowAsync();
    }

    public async Task HandleValidItemSubmit()
    {
        var outcome = await SaveCurrentItemAsync("item");
        // A failed edit keeps the dialog open so the user can retry.
        if (outcome is ItemSaveOutcome.Skipped or ItemSaveOutcome.EditFailed)
        {
            return;
        }

        await this.itemDialog!.HideAsync();
    }

    public async Task HandleValidEpisodeSubmit()
    {
        if (await SaveCurrentItemAsync("episode") == ItemSaveOutcome.Skipped)
        {
            return;
        }

        await this.episodeDialog!.HideAsync();
    }

    private async Task ItemDialogCancelClicked()
    {
        if (this.currentItem == null)
        {
            return;
        }

        bool isEdit = this.currentItem.DatabaseId != null;
        if (!isEdit)
        {
            this.identifiedTitles.Remove(this.currentItem!.Title!);
        }
        await this.itemDialog!.HideAsync();
    }

    private async Task ChapterDialogCancelClicked()
    {
        if (this.currentItem == null)
        {
            return;
        }

        bool isEdit = this.currentItem.DatabaseId != null;
        if (!isEdit)
        {
            this.currentItem!.Chapters.Clear();
        }
        else if (this.chapterTitlesSnapshot != null)
        {
            for (int i = 0; i < this.currentItem.Chapters.Count && i < this.chapterTitlesSnapshot.Count; i++)
            {
                this.currentItem.Chapters[i].Title = this.chapterTitlesSnapshot[i];
            }
        }

        this.clipboardWarning = null;
        await this.chapterDialog!.HideAsync();
    }

    private async Task AudioTrackDialogCancelClicked()
    {
        if (this.currentItem == null)
        {
            return;
        }

        bool isEdit = this.currentItem.DatabaseId != null;
        if (!isEdit)
        {
            this.currentItem!.AudioTracks.Clear();
        }

        await this.audioTrackDialog!.HideAsync();
    }

    private async Task SubtitleTrackDialogCancelClicked()
    {
        if (this.currentItem == null)
        {
            return;
        }

        bool isEdit = this.currentItem.DatabaseId != null;
        if (!isEdit)
        {
            this.currentItem!.SubtitleTracks.Clear();
        }

        await this.subtitleTrackDialog!.HideAsync();
    }

    private async Task EpisodeDialogCancelClicked()
    {
        if (this.currentItem == null)
        {
            return;
        }

        bool isEdit = this.currentItem.DatabaseId != null;
        if (!isEdit)
        {
            this.identifiedTitles.Remove(this.currentItem!.Title!);
        }

        await this.episodeDialog!.HideAsync();
    }

    private void SubmitIdentifications(Microsoft.AspNetCore.Components.Web.MouseEventArgs args)
    {
        if (callInProgress || incompleteStatusBusy)
        {
            return;
        }
        this.NavigationManager.NavigateTo(contribution?.IsExistingRelease == true && contribution.MediaType is "movie" or "series"
            ? $"/contribution/{ContributionId}/addition"
            : $"/contribution/{ContributionId}");
    }

    private void SeasonChanged(ChangeEventArgs args)
    {
        if (this.currentItem?.Episode == null)
        {
            return;
        }

        this.currentItem.Episode.Season = ContributionInputGuard.NormalizeNumber(
            args.Value?.ToString(),
            allowRange: false);
        this.TrySetEpisodeTitle();
    }

    private void EpisodeChanged(ChangeEventArgs args)
    {
        if (this.currentItem?.Episode == null)
        {
            return;
        }

        this.currentItem.Episode.Episode = ContributionInputGuard.NormalizeNumber(
            args.Value?.ToString(),
            allowRange: true);
        this.TrySetEpisodeTitle();
    }

    private void TrySetEpisodeTitle()
    {
        if (this.episodeNames == null || 
            this.currentItem == null ||
            this.currentItem.EpisodeTitleUserEdited || // if the title has already been filled in, leave it alone
            string.IsNullOrEmpty(this.currentItem?.Episode?.Episode) || 
            string.IsNullOrEmpty(this.currentItem?.Episode?.Season))
        {
            return;
        }

        var match = TryFindEpisodeName(this.episodeNames, this.currentItem.Episode.Season, this.currentItem.Episode.Episode);
        if (match != null)
        {
            this.currentItem.ItemTitle = match.EpisodeName;
        }
    }

    private IGetEpisodeNames_EpisodeNames_SeriesEpisodeNames_Episodes? TryFindEpisodeName(IGetEpisodeNames_EpisodeNames episodeNames, string season, string episode)
    {
        return episodeNames.SeriesEpisodeNames!.Episodes.FirstOrDefault(e =>
            string.Equals(e.SeasonNumber, season, StringComparison.OrdinalIgnoreCase) &&
            string.Equals(e.EpisodeNumber, episode, StringComparison.OrdinalIgnoreCase));
    }

    private void EpisodeTitleKeyPress(Microsoft.AspNetCore.Components.Web.KeyboardEventArgs args)
    {
        if (this.currentItem == null)
        {
            return;
        }

        // Reset user edited if the item becomes empty
        if (string.IsNullOrEmpty(this.currentItem.ItemTitle))
        {
            this.currentItem.EpisodeTitleUserEdited = false;
        }
        else
        {
            this.currentItem.EpisodeTitleUserEdited = true;
        }
    }

    private void CopyChapters(MenuEventArgs args)
    {
        if (this.currentItem == null)
        {
            return;
        }

        Int32.TryParse(args.Item.HtmlAttributes["data-matchIndex"].ToString(), out int matchIndex);
        Int32.TryParse(args.Item.HtmlAttributes["data-ItemIndex"].ToString(), out int itemIndex);
        var match = this.currentItem.ChapterMatches.Keys.ElementAtOrDefault(matchIndex);
        var item = this.currentItem.ChapterMatches[match!].ElementAtOrDefault(itemIndex);
        if (item != null)
        {
            for (int i = 0; i < item.Chapters.Count; i++)
            {
                if (i < this.currentItem.Chapters.Count)
                {
                    this.currentItem.Chapters[i].Title = item.Chapters.ElementAt(i).Title;
                }
            }
        }
    }

    private async Task CheckClipboardForChapters()
    {
        this.clipboardHasChapters = false;
        this.clipboardChapterNames = null;
        this.clipboardWarning = null;

        try
        {
            var clipboardText = await this.ClipboardService.ReadTextAsync(this.CancellationToken);
            if (ChapterParser.TryParseChapters(clipboardText, out var names))
            {
                this.clipboardHasChapters = true;
                this.clipboardChapterNames = names;
            }
        }
        catch
        {
            // Clipboard access may fail due to permissions — silently ignore
        }
    }

    private void PasteChaptersFromClipboard()
    {
        if (this.currentItem == null || this.clipboardChapterNames == null)
        {
            return;
        }

        this.clipboardWarning = null;
        int targetCount = this.currentItem.Chapters.Count;
        int sourceCount = this.clipboardChapterNames.Count;

        if (sourceCount != targetCount)
        {
            this.clipboardWarning = $"Clipboard has {sourceCount} chapters, but this title has {targetCount}. Pasted the first {Math.Min(sourceCount, targetCount)}.";
        }

        int count = Math.Min(sourceCount, targetCount);
        for (int i = 0; i < count; i++)
        {
            this.currentItem.Chapters[i].Title = this.clipboardChapterNames[i];
        }
    }

    private void InitializeLengthFilter()
    {
        if (this.allTitles == null || !this.allTitles.Any())
        {
            return;
        }

        this.sortedUniqueLengths = this.allTitles
            .Select(t => ParseLengthToSeconds(t.Length))
            .Where(s => s >= 0)
            .Distinct()
            .Order()
            .ToArray();

        if (this.sortedUniqueLengths.Length < 2)
        {
            return;
        }

        this.lengthRange = [0, this.sortedUniqueLengths.Length - 1];
    }

    private void OnLengthRangeChanged(int[] values)
    {
        this.lengthRange = values;
        ApplyFilters();
    }

    private void ResetLengthFilter()
    {
        this.lengthRange = [0, this.sortedUniqueLengths.Length - 1];
        ApplyFilters();
    }

    private void OnSearchInput(InputEventArgs args)
    {
        this.searchText = args.Value ?? string.Empty;
        ApplyFilters();
    }

    private void OnSearchValueChange(ChangedEventArgs args)
    {
        this.searchText = args.Value ?? string.Empty;
        ApplyFilters();
    }

    private void ApplyFilters()
    {
        if (this.allTitles == null)
        {
            return;
        }

        var result = this.allTitles.AsEnumerable();

        // Length slider filter
        if (this.sortedUniqueLengths.Length >= 2)
        {
            int lowSeconds = this.sortedUniqueLengths[this.lengthRange[0]];
            int highSeconds = this.sortedUniqueLengths[this.lengthRange[1]];
            result = result.Where(t =>
            {
                int seconds = ParseLengthToSeconds(t.Length);
                return seconds >= lowSeconds && seconds <= highSeconds;
            });
        }

        // Text search filter
        if (!string.IsNullOrWhiteSpace(this.searchText))
        {
            string search = this.searchText;
            result = result.Where(t => MatchesSearch(t, search));
        }

        this.filteredTitles = result.AsQueryable();
    }

    private bool MatchesSearch(IGetDiscLogs_DiscLogs_DiscLogs_Info_Titles title, string search)
    {
        return ContainsText(title.ChapterCount.ToString(), search)
            || ContainsText(title.DisplaySize, search)
            || ContainsText(title.Length, search)
            || ContainsText(title.SegmentMap, search)
            || ContainsText(title.Playlist, search)
            || ContainsText(title.JavaComment, search)
            || ContainsText(GetTitle(title), search)
            || ContainsText(GetSeason(title), search)
            || ContainsText(GetEpisode(title), search);
    }

    private static bool ContainsText(string? value, string search)
    {
        return !string.IsNullOrEmpty(value) && value.Contains(search, StringComparison.OrdinalIgnoreCase);
    }

    private async Task SortColumnAsync(ColumnBase<IGetDiscLogs_DiscLogs_DiscLogs_Info_Titles> column)
    {
        await column.Grid.SortByColumnAsync(column);
        this.hasCustomSort = true;
    }

    private void ResetSort()
    {
        this.hasCustomSort = false;
        this.quickGridVersion++;
        this.ApplyFilters();
    }

    private static int ParseSegmentNumber(string? segmentMap)
    {
        if (string.IsNullOrWhiteSpace(segmentMap))
        {
            return int.MaxValue;
        }

        string firstSegment = segmentMap.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? string.Empty;
        return ParseFirstNumber(firstSegment);
    }

    private static int ParsePlaylistNumber(string? playlist)
    {
        return ParseFirstNumber(playlist);
    }

    private static int ParseFirstNumber(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return int.MaxValue;
        }

        int start = -1;
        int end = -1;
        for (int i = 0; i < value.Length; i++)
        {
            if (char.IsDigit(value[i]))
            {
                if (start < 0)
                {
                    start = i;
                }

                end = i;
                continue;
            }

            if (start >= 0)
            {
                break;
            }
        }

        if (start < 0 || end < start)
        {
            return int.MaxValue;
        }

        var span = value.AsSpan(start, end - start + 1);
        return int.TryParse(span, out int parsed) ? parsed : int.MaxValue;
    }

    private static long ParseDisplaySizeToBytes(string? displaySize)
    {
        if (string.IsNullOrWhiteSpace(displaySize))
        {
            return long.MaxValue;
        }

        string[] parts = displaySize.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (parts.Length < 2 || !double.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out double size))
        {
            return long.MaxValue;
        }

        long multiplier = parts[1].ToUpperInvariant() switch
        {
            "KB" => 1024L,
            "MB" => 1024L * 1024L,
            "GB" => 1024L * 1024L * 1024L,
            "TB" => 1024L * 1024L * 1024L * 1024L,
            _ => 1L,
        };

        return (long)(size * multiplier);
    }

    private void OnLengthTooltipChange(SliderTooltipEventArgs<int[]> args)
    {
        if (this.sortedUniqueLengths.Length == 0)
        {
            return;
        }

        int lowIndex = Math.Clamp(args.Value[0], 0, this.sortedUniqueLengths.Length - 1);
        int highIndex = Math.Clamp(args.Value[1], 0, this.sortedUniqueLengths.Length - 1);
        args.Text = $"{FormatSecondsToLength(this.sortedUniqueLengths[lowIndex])} - {FormatSecondsToLength(this.sortedUniqueLengths[highIndex])}";
    }

    static int ParseLengthToSeconds(string? length)
    {
        if (string.IsNullOrWhiteSpace(length))
        {
            return -1;
        }

        if (TimeSpan.TryParse(length, out var ts))
        {
            return (int)ts.TotalSeconds;
        }

        return -1;
    }

    static string FormatSecondsToLength(int totalSeconds)
    {
        var ts = TimeSpan.FromSeconds(totalSeconds);
        return ts.Hours > 0
            ? ts.ToString(@"h\:mm\:ss")
            : ts.ToString(@"m\:ss");
    }
}
