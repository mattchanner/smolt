using System.Collections.ObjectModel;
using System.Collections.Specialized;

namespace SmoltEditor.ViewModels;

/// <summary>An ObservableCollection that can add many items with a single change notification.</summary>
public class BatchCollection<T> : ObservableCollection<T>
{
    /// <summary>Appends items, then drops items from the start so at most <paramref name="maxCount"/> remain.</summary>
    public void AddRange(IReadOnlyCollection<T> items, int maxCount)
    {
        if (items.Count == 0)
            return;

        int overflow = Count + items.Count - maxCount;
        if (overflow > 0)
        {
            int removeExisting = Math.Min(overflow, Count);
            for (int i = 0; i < removeExisting; i++)
                Items.RemoveAt(0);
        }

        foreach (T item in items.Skip(Math.Max(0, items.Count - maxCount)))
            Items.Add(item);

        OnPropertyChanged(new System.ComponentModel.PropertyChangedEventArgs(nameof(Count)));
        OnPropertyChanged(new System.ComponentModel.PropertyChangedEventArgs("Item[]"));
        OnCollectionChanged(
            new NotifyCollectionChangedEventArgs(NotifyCollectionChangedAction.Reset)
        );
    }

    public void ReplaceAll(IEnumerable<T> items)
    {
        Items.Clear();
        foreach (T item in items)
            Items.Add(item);

        OnPropertyChanged(new System.ComponentModel.PropertyChangedEventArgs(nameof(Count)));
        OnPropertyChanged(new System.ComponentModel.PropertyChangedEventArgs("Item[]"));
        OnCollectionChanged(
            new NotifyCollectionChangedEventArgs(NotifyCollectionChangedAction.Reset)
        );
    }
}
