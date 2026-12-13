namespace TheDiscDb.Data.Import.Pipeline;

using System.Collections.Generic;
using System.Linq;

public abstract class ItemHandler<T> : IItemHandler<T>
{
    public abstract bool IsMatch(T item1, T item2);
    public abstract void TryUpdate(T fromDatabase, T newValue);

    /// <summary>Handle updating a sub list of items</summary>
    protected void HandleList<TItem>(ICollection<TItem> fromDatabase, ICollection<TItem> newValue, IItemHandler<TItem> handler, bool removeMissingItems = true)
    {
        if (removeMissingItems && newValue.Count == fromDatabase.Count
            && fromDatabase.Zip(newValue).All(pair => handler.IsMatch(pair.First, pair.Second)))
        {
            for (int i = 0; i < fromDatabase.Count; i++)
            {
                handler.TryUpdate(fromDatabase.ElementAt(i), newValue.ElementAt(i));
            }
        }
        else
        {
            if (fromDatabase.Count == 0 && newValue.Any())
            {
                foreach (var newItem in newValue)
                {
                    fromDatabase.Add(newItem);
                }
            }
            else
            {
                foreach (var itemFromDisc in newValue)
                {
                    var match = fromDatabase.FirstOrDefault(d => handler.IsMatch(d, itemFromDisc));
                    if (match != null)
                    {
                        handler.TryUpdate(match, itemFromDisc);
                    }
                    else
                    {
                        fromDatabase.Add(itemFromDisc);
                    }
                }

                if (removeMissingItems)
                {
                    List<TItem> itemsToRemove = new List<TItem>();
                    foreach (var itemFromDatabase in fromDatabase)
                    {
                        var match = newValue.FirstOrDefault(d => handler.IsMatch(d, itemFromDatabase));
                        if (match == null)
                        {
                            itemsToRemove.Add(itemFromDatabase);
                        }
                    }

                    foreach (var itemToRemove in itemsToRemove)
                    {
                        fromDatabase.Remove(itemToRemove);
                    }
                }
            }
        }
    }
}