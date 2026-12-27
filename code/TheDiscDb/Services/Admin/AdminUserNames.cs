using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using TheDiscDb.Web.Data;

namespace TheDiscDb.Services.Admin;

public sealed class AdminUserNames(IDbContextFactory<SqlServerDataContext> factory) : IDisposable
{
    private readonly MemoryCache cache = new(new MemoryCacheOptions { SizeLimit = 2048 });

    public async Task<IReadOnlyDictionary<string, string>> ResolveAsync(IEnumerable<string?> userIds)
    {
        var names = new Dictionary<string, string>(StringComparer.Ordinal);
        var missing = new List<string>();
        foreach (var id in userIds.Where(id => !string.IsNullOrEmpty(id)).Cast<string>().Distinct())
        {
            if (cache.TryGetValue<string>(id, out var name))
                names[id] = name!;
            else
                missing.Add(id);
        }

        if (missing.Count > 0)
        {
            await using var db = await factory.CreateDbContextAsync();
            var users = await db.Users.AsNoTracking().Where(user => missing.Contains(user.Id))
                .Select(user => new { user.Id, user.UserName }).ToListAsync();
            var found = users.ToDictionary(user => user.Id, user => user.UserName);
            foreach (var id in missing)
            {
                var name = found.GetValueOrDefault(id);
                names[id] = string.IsNullOrWhiteSpace(name) ? "Unknown user" : name;
                cache.Set(id, names[id], new MemoryCacheEntryOptions
                {
                    Size = 1,
                    AbsoluteExpirationRelativeToNow = TimeSpan.FromMinutes(5)
                });
            }
        }
        return names;
    }

    public void Dispose() => cache.Dispose();
}
