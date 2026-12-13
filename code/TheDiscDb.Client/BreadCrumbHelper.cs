using TheDiscDb.InputModels;
using TheDiscDb.Web.Data;

namespace TheDiscDb;

public static partial class BreadCrumbHelper
{
    public static string TruncateForDescription(string? text, int maxLength)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return string.Empty;
        }

        if (text.Length <= maxLength)
        {
            return text;
        }

        int lastSpace = text.LastIndexOf(' ', maxLength);
        if (lastSpace > maxLength / 2)
        {
            return text[..lastSpace] + "…";
        }

        return text[..maxLength] + "…";
    }

    public static (string Text, string Url) GetRootContributionLink() => (Text: "Contribute", Url: "/contribute");

    public static (string Text, string Url) GetContributionLink(IContributionDisplay contribution)
    {
        return (Text: GetContributionLinkText(contribution), Url: $"/contribution/{contribution.EncodedId}");
    }

    public static (string Text, string Url) GetContributionDiscLink(IContributionDisplay contribution, IContributionDiscDisplay disc)
    {
        return (Text: $"{disc.Name} ({disc.Format})", Url: $"/contribution/{contribution.EncodedId}/discs/{disc.EncodedId}");
    }

    public static string GetContributionLinkText(IContributionDisplay contribution)
    {
        return $"{contribution.Title} ({contribution.Year}) - {contribution.ReleaseTitle}";
    }

    public static (string Text, string Url) GetAdminContributionLink(UserContribution? contribution) => (Text: $"{contribution?.Title}", Url: $"/admin/contribution/{contribution?.Id}");
    public static (string Text, string Url) GetAdminDiscLink(UserContribution? contribution, UserContributionDisc? disc) =>
        (Text: $"{disc?.Name}", Url: $"/admin/contribution/{contribution?.Id}/discs/{disc?.Id}");

    public static (string Text, string Url) GetRootAdminLink() => (Text: "Admin", Url: "/admin");

    /// <summary>
    /// Converts an ImageSharp image URL (e.g., /images/Contributions/{id}/front.jpg)
    /// to a direct blob-serving URL that bypasses ImageSharp caching.
    /// Used on contribution pages where images may be replaced and need to be fresh.
    /// </summary>
    public static string GetDirectImageUrl(string? imageUrl)
    {
        if (string.IsNullOrEmpty(imageUrl))
            return string.Empty;

        // /images/Contributions/{id}/front.jpg → /api/contribute/images/Contributions/{id}/front.jpg
        if (imageUrl.StartsWith("/images/", StringComparison.OrdinalIgnoreCase))
            return "/api/contribute/images/" + imageUrl["/images/".Length..];

        return imageUrl;
    }

    public static string GetContributionImageUrl(string? imageUrl, bool existingRelease)
    {
        if (!existingRelease) return GetDirectImageUrl(imageUrl);
        if (string.IsNullOrEmpty(imageUrl)) return string.Empty;
        return imageUrl.StartsWith('/') || imageUrl.StartsWith("http", StringComparison.OrdinalIgnoreCase)
            ? imageUrl
            : "/images/" + imageUrl;
    }

    public static string GetDirectImageUrl(string? imageUrl, long version)
    {
        string url = GetDirectImageUrl(imageUrl);
        return version > 0 ? $"{url}?v={version}" : url;
    }
}

public static partial class BreadCrumbHelper
{
    public static (string Text, string Url) GetRootLink(IDisplayItem item)
    {
        if (item?.Type != null)
        {
            string type = item.Type.ToLower();

            if (type == "movie")
            {
                return (Text: "Movies", Url: "/movies");
            }
            else if (type == "series")
            {
                return (Text: "Series", Url: "/series");
            }
            else if (type == "boxset")
            {
                return GetBoxsetRootLink();
            }
        }

        return (string.Empty, string.Empty);
    }

    public static (string Text, string Url) GetBoxsetRootLink()
    {
        return (Text: "Boxsets", Url: "/boxsets");
    }

    public static (string Text, string Url) GetBoxsetLink(Boxset item)
    {
        if (item?.Title == null || item?.Slug == null)
        {
            return (string.Empty, string.Empty);
        }

        return (Text: item.Title, Url: $"/boxset/{item.Slug}");
    }

    public static (string Text, string Url) GetBoxsetDiscLink(Boxset item, IDisc disc)
    {
        if (item?.Release?.Slug == null || item?.Slug == null || disc?.Index == null)
        {
            return (string.Empty, string.Empty);
        }

        return (
            Text: $"Disc {disc.Index}",
            Url: $"/boxset/{item.Slug}/releases/{item.Release.Slug}/discs/{disc.SlugOrIndex()}"
        );
    }

    public static (string Text, string Url) GetMediaItemLink(IDisplayItem item)
    {
        if (item?.Title == null || item?.Slug == null || item?.Type == null)
        {
            return (string.Empty, string.Empty);
        }

        return (
            Text: item.Title,
            Url: $"/{item.Type.ToLower()}/{item.Slug}"
        );
    }

    public static (string Text, string Url) GetReleaseLink(IDisplayItem item, IDisplayItem release)
    {
        if (release?.Title == null || item?.Slug == null || item?.Type == null)
        {
            return (string.Empty, string.Empty);
        }

        return (
            Text: release.Title,
            Url: $"/{item.Type.ToLower()}/{item.Slug}/releases/{release.Slug}"
        );
    }

    public static (string Text, string Url) GetDiscLink(IDisplayItem item, IDisplayItem release, IDisc disc)
    {
        if (item?.Type == null)
        {
            return (string.Empty, string.Empty);
        }

        string text = $"Disc {disc.Index}";
        if (!string.IsNullOrEmpty(disc.Name))
        {
            text = disc.Name;
        }

        return (
            Text: text,
            Url: $"/{item.Type.ToLower()}/{item.Slug}/releases/{release.Slug}/discs/{disc.SlugOrIndex()}"
        );
    }

    public static (string Text, string Url) GetDiscTitleLink(IDisplayItem item, Release release, IDisc disc, string? titleSourceFile)
    {
        if (item?.Type == null)
        {
            return (string.Empty, string.Empty);
        }

        return (
            Text: $"Disc {disc.Index}",
            Url: $"/{item.Type.ToLower()}/{item.Slug}/releases/{release.Slug}/discs/{disc.SlugOrIndex()}/{NavigationExtensions.GetFile(titleSourceFile)}/{NavigationExtensions.GetExtension(titleSourceFile)}"
        );
    }

    public static string BuildCanonicalLink((string Text, string Url) link)
    {
        if (string.IsNullOrEmpty(link.Url))
        {
            return string.Empty;
        }
        return $"https://thediscdb.com{link.Url.ToLower()}";
    }

    public static (string Text, string Url) GetBoxsetDiscTitleLink(Boxset item, IDisc disc, string titleSourceFile)
    {
        return (
            Text: $"Disc {disc.Index}",
            Url: $"/boxset/{item.Slug}/discs/{disc.Index}/{NavigationExtensions.GetFile(titleSourceFile)}/{NavigationExtensions.GetExtension(titleSourceFile)}"
        );
    }

    public static string GetFullName(this IDisc disc)
    {
        if (string.IsNullOrEmpty(disc.Name))
        {
            return $"Disc {disc.Index} ({disc.Format})";
        }

        return $"{disc.Name} ({disc.Format})";
    }
}