using System.Collections;

namespace System.Windows.Forms
{
    // Lists as compiled code knows them: each has members with its own types, and a common one of Windows Forms below it.

    /// <summary>What some lists of Windows Forms have in common.</summary>
    public class BaseCollection : MarshalByRefObject, ICollection
    {
        internal BaseCollection(IList inner) => Inner = inner;
        internal IList Inner { get; }
        public virtual int Count => Inner.Count;
        public bool IsReadOnly => false;
        public bool IsSynchronized => false;
        public object SyncRoot => this;
        public void CopyTo(Array ar, int index) => Inner.CopyTo(ar, index);
        public IEnumerator GetEnumerator() => Inner.GetEnumerator();
    }

    /// <summary>
    /// A list of which each change is told to who shows it. What has the type of its things in its signature stands in the classes made of it:
    /// compiled code asks for it there.
    /// </summary>
    public abstract class ShownItems<T> : IList where T : class
    {
        private protected readonly List<T> All = [];
        private protected ShownItems() { }
        private protected virtual void Comes(T item) { }
        private protected virtual void Goes(T item) { }
        private protected abstract void Changed();
        private protected void Put(int index, T item) { Comes(item); All.Insert(index, item); Changed(); }
        private protected void Change(int index, T item) { if (All[index] == item) return; Comes(item); Goes(All[index]); All[index] = item; Changed(); }
        private protected void TakeOut(T item) { if (All.IndexOf(item) is var i and >= 0) RemoveAt(i); }
        public int Count => All.Count;
        public bool IsReadOnly => false;
        public IEnumerator GetEnumerator() => All.GetEnumerator();
        public void CopyTo(Array array, int index) => ((ICollection)All).CopyTo(array, index);
        public virtual void RemoveAt(int index) { var item = All[index]; All.RemoveAt(index); Goes(item); Changed(); }
        public virtual void Clear() { var was = All.ToArray(); All.Clear(); foreach (var i in was) Goes(i); Changed(); }
        bool ICollection.IsSynchronized => false;
        object ICollection.SyncRoot => this;
        bool IList.IsFixedSize => false;
        object? IList.this[int index] { get => All[index]; set => Change(index, (T)value!); }
        int IList.Add(object? value) { Put(Count, (T)value!); return All.IndexOf((T)value!); }
        bool IList.Contains(object? value) => value is T i && All.Contains(i);
        int IList.IndexOf(object? value) => value is T i ? All.IndexOf(i) : -1;
        void IList.Insert(int index, object? value) => Put(index, (T)value!);
        void IList.Remove(object? value) { if (value is T i) TakeOut(i); }
    }

    /// <summary>What is chosen in a list, as it is at the moment when somebody looks.</summary>
    public abstract class ChosenItems<T> : IList
    {
        private readonly Func<IReadOnlyList<T>> _now;
        private protected ChosenItems(Func<IReadOnlyList<T>> now) => _now = now;
        internal IReadOnlyList<T> Now => _now();
        private int Find(object? value) { var all = Now; for (var i = 0; i < all.Count; i++) if (Equals(all[i], value)) return i; return -1; }
        public int Count => Now.Count;
        public bool IsReadOnly => true;
        public IEnumerator GetEnumerator() => ((IEnumerable)Now).GetEnumerator();
        public void CopyTo(Array destination, int index) { foreach (var i in Now) destination.SetValue(i, index++); }
        bool ICollection.IsSynchronized => false;
        object ICollection.SyncRoot => this;
        bool IList.IsFixedSize => true;
        object? IList.this[int index] { get => Now[index]; set => throw new NotSupportedException(); }
        bool IList.Contains(object? value) => Find(value) >= 0;
        int IList.IndexOf(object? value) => Find(value);
        int IList.Add(object? value) => throw new NotSupportedException();
        void IList.Clear() => throw new NotSupportedException();
        void IList.Insert(int index, object? value) => throw new NotSupportedException();
        void IList.Remove(object? value) => throw new NotSupportedException();
        void IList.RemoveAt(int index) => throw new NotSupportedException();
        private protected bool Has(object? value) => Find(value) >= 0;
        private protected int At(object? value) => Find(value);
    }

    /// <summary>The windows that are open.</summary>
    public class FormCollection : ReadOnlyCollectionBase
    {
        internal FormCollection(IEnumerable<Form> all) { foreach (var f in all) InnerList.Add(f); }
        public virtual Form? this[int index] => (Form?)InnerList[index];
        public virtual Form? this[string? name] => InnerList.Cast<Form>().FirstOrDefault(f => string.Equals(f.Name, name, StringComparison.OrdinalIgnoreCase));
    }
}

namespace System.Windows.Forms.Layout
{
    /// <summary>What stands in something: controls, or what lies in a strip.</summary>
    public class ArrangedElementCollection : IList
    {
        internal ArrangedElementCollection(IList inner) => Inner = inner;
        internal IList Inner { get; }
        public virtual int Count => Inner.Count;
        public virtual bool IsReadOnly => false;
        public virtual IEnumerator GetEnumerator() => Inner.GetEnumerator();
        public void CopyTo(Array array, int index) => Inner.CopyTo(array, index);
        private protected virtual void Put(int index, object value) => throw new NotSupportedException();
        private protected virtual void Take(int index) => throw new NotSupportedException();
        bool IList.IsFixedSize => false;
        bool ICollection.IsSynchronized => false;
        object ICollection.SyncRoot => this;
        object? IList.this[int index] { get => Inner[index]; set => throw new NotSupportedException(); }
        int IList.Add(object? value) { Put(Count, value!); return Inner.IndexOf(value); }
        void IList.Clear() { while (Count > 0) Take(Count - 1); }
        bool IList.Contains(object? value) => Inner.Contains(value);
        int IList.IndexOf(object? value) => Inner.IndexOf(value);
        void IList.Insert(int index, object? value) => Put(index, value!);
        void IList.Remove(object? value) { if (Inner.IndexOf(value) is var i and >= 0) Take(i); }
        void IList.RemoveAt(int index) => Take(index);
    }
}
