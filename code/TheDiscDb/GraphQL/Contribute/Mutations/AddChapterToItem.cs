using HotChocolate.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using TheDiscDb.Contributions.OpticalDiscManifest;
using TheDiscDb.GraphQL.Contribute.Exceptions;
using TheDiscDb.Web.Data;

namespace TheDiscDb.GraphQL.Contribute.Mutations;

public partial class ContributionMutations
{
    [Error(typeof(ContributionNotFoundException))]
    [Error(typeof(DiscNotFoundException))]
    [Error(typeof(DiscItemNotFoundException))]
    [Error(typeof(AuthenticationException))]
    [Error(typeof(InvalidIdException))]
    [Error(typeof(InvalidOwnershipException))]
    [Authorize]
    public async Task<UserContributionChapter> AddChapterToItem(string contributionId, string discId, string itemId, int chapterIndex, string chapterName, SqlServerDataContext database, UserManager<TheDiscDbUser> userManager, [Service] ILogger<ContributionMutations> logger, CancellationToken cancellationToken)
    {
        var chapter = new UserContributionChapter
        {
            Index = chapterIndex,
            Title = chapterName
        };

        var decodedContributionId = this.idEncoder.Decode(contributionId);
        var contribution = await database.UserContributions
            .Include(c => c.Discs)
                .ThenInclude(d => d.Items)
                    .ThenInclude(i => i.Chapters)
            .FirstOrDefaultAsync(c => c.Id == decodedContributionId, cancellationToken);

        await EnsureOwnership(userManager, contribution, contributionId, discId, itemId, cancellationToken);

        int realDiscId = this.idEncoder.Decode(discId);
        var disc = contribution!.Discs.FirstOrDefault(d => d.Id == realDiscId);

        if (disc == null)
        {
            throw new DiscNotFoundException(discId);
        }

        int realItemId = this.idEncoder.Decode(itemId);
        var item = disc.Items.FirstOrDefault(i => i.Id == realItemId);

        if (item == null)
        {
            throw new DiscItemNotFoundException(itemId);
        }

        var existingChapter = item.Chapters.FirstOrDefault(c => c.Index == chapter.Index);
        if (existingChapter != null)
        {
            existingChapter.Title = chapter.Title;
            chapter = existingChapter;
        }
        else
        {
            item.Chapters.Add(chapter);
        }

        string manifestPath = ContributionDiscAssets.ManifestPath(contributionId, discId);
        if (await this.assetStore.Exists(manifestPath, cancellationToken))
        {
            var blob = await this.assetStore.Download(manifestPath, cancellationToken);
            var parsed = OpticalDiscManifestValidator.ParseStoredDraft(blob.ToString());
            int chapterCount = Math.Max(item.ChapterCount, item.Chapters.Max(c => c.Index));
            var timing = parsed.IsValid
                ? OpticalDiscManifestChapterTimings.Match(
                    parsed.Document!, disc.ContentHash, item.Source, chapterCount, item.Duration, item.SegmentMap)
                : new ChapterTimingMatch(null, $"Chapter timestamps for '{item.Source}' are unknown: the stored ODM is invalid ({parsed.Error}). Chapter names have been kept.");
            foreach (var savedChapter in item.Chapters)
            {
                savedChapter.StartSeconds = timing.Starts is { } starts && savedChapter.Index > 0 && savedChapter.Index <= starts.Count
                    ? starts[savedChapter.Index - 1]
                    : null;
            }

            if (timing.Warning is not null)
            {
                logger.LogWarning("{Warning}", timing.Warning);
            }
        }

        await database.SaveChangesAsync(cancellationToken);
        return chapter;
    }
}
