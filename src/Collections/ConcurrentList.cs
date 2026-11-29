using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;

namespace BetterJoyForCemu.Collections;

/// <summary>
/// Thread-safe list whose enumerators iterate over an atomic snapshot to prevent concurrent modification exceptions.
/// </summary>
public class ConcurrentList<T> : IList<T>, ICollection<T>, IEnumerable<T>, IEnumerable
{
    private readonly List<T> _internalList;
    private readonly object _lockObject = new();

    public T this[int index]
    {
        get
        {
            lock (_lockObject)
            {
                return _internalList[index];
            }
        }
        set
        {
            lock (_lockObject)
            {
                _internalList[index] = value;
            }
        }
    }

    public int Count
    {
        get
        {
            lock (_lockObject)
            {
                return _internalList.Count;
            }
        }
    }

    public bool IsReadOnly => false;

    public ConcurrentList()
    {
        _internalList = new List<T>();
    }

    public ConcurrentList(int capacity)
    {
        _internalList = new List<T>(capacity);
    }

    public ConcurrentList(IEnumerable<T> list)
    {
        _internalList = new List<T>(list);
    }

    public T[] ToArray()
    {
        lock (_lockObject)
        {
            return _internalList.ToArray();
        }
    }

    public T LastOrDefault()
    {
        lock (_lockObject)
        {
            return _internalList.Count > 0 ? _internalList[_internalList.Count - 1] : default;
        }
    }

    public void Add(T item)
    {
        lock (_lockObject)
        {
            _internalList.Add(item);
        }
    }

    public void Clear()
    {
        lock (_lockObject)
        {
            _internalList.Clear();
        }
    }

    public bool Contains(T item)
    {
        lock (_lockObject)
        {
            return _internalList.Contains(item);
        }
    }

    public void CopyTo(T[] array, int arrayIndex)
    {
        lock (_lockObject)
        {
            _internalList.CopyTo(array, arrayIndex);
        }
    }

    public IEnumerator<T> GetEnumerator()
    {
        return ToArray().AsEnumerable().GetEnumerator();
    }

    public int IndexOf(T item)
    {
        lock (_lockObject)
        {
            return _internalList.IndexOf(item);
        }
    }

    public void Insert(int index, T item)
    {
        lock (_lockObject)
        {
            _internalList.Insert(index, item);
        }
    }

    public bool Remove(T item)
    {
        lock (_lockObject)
        {
            return _internalList.Remove(item);
        }
    }

    public void RemoveAt(int index)
    {
        lock (_lockObject)
        {
            _internalList.RemoveAt(index);
        }
    }

    IEnumerator IEnumerable.GetEnumerator()
    {
        return GetEnumerator();
    }
}
