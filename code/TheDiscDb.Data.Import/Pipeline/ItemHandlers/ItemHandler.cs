namespace TheDiscDb.Data.Import.Pipeline;

using System.Collections.Generic;
using System.Linq;

public abstract class ItemHandler<T> : IItemHandler<T>
{
    public abstract bool IsMatch(T item1, T item2);
    public abstract void TryUpdate(T fromDatabase, T newValue);

    /// <summary>
    /// Merges <paramref name="newValue"/> into <paramref name="fromDatabase"/> by identity
    /// (<see cref="IItemHandler{T}.IsMatch"/>), never by position. Each existing item is matched at most once,
    /// unmatched incoming items are added and, when <paramref name="removeMissingItems"/> is set,
    /// unmatched existing items are removed.
    /// </summary>
    protected void HandleList<TItem>(ICollection<TItem> fromDatabase, ICollection<TItem> newValue, IItemHandler<TItem> handler, bool removeMissingItems = true)
    {
        List<TItem> unmatched = [.. fromDatabase];
        List<TItem> toAdd = [];

        foreach (var incoming in newValue)
        {
            int index = unmatched.FindIndex(existing => handler.IsMatch(existing, incoming));
            if (index >= 0)
            {
                handler.TryUpdate(unmatched[index], incoming);
                unmatched.RemoveAt(index);
            }
            else
            {
                toAdd.Add(incoming);
            }
        }

        if (removeMissingItems)
        {
            foreach (var item in unmatched)
            {
                fromDatabase.Remove(item);
            }
        }

        foreach (var item in toAdd)
        {
            fromDatabase.Add(item);
        }
    }
}