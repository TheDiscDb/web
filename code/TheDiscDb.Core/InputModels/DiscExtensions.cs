using TheDiscDb.InputModels;

namespace TheDiscDb.InputModels
{
    using System.Collections.Generic;
    using System.ComponentModel.DataAnnotations.Schema;
}

public static class DiscExtensions
{
    public static string SlugOrIndex(this IDisc disc)
    {
        return SlugOrIndex(disc.Slug, disc.Index);
    }

    public static string SlugOrIndex(string? slug, int index)
    {
        if (!string.IsNullOrEmpty(slug))
        {
            return slug;
        }

        return index.ToString();
    }
}
