using System.Collections.Generic;

namespace Whippoorwill.Core;

internal static class OrderedDictionaryExtensions
{
    internal static void SetNewest<TKey, TValue>(
        this OrderedDictionary<TKey, TValue> entries,
        TKey key,
        TValue value,
        int capacity)
        where TKey : notnull
    {
        entries.Remove(key);
        if (entries.Count >= capacity)
        {
            entries.RemoveAt(0);
        }

        entries.Add(key, value);
    }
}
