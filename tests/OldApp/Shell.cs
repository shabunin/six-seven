namespace Shell32
{
    // A small stand-in for an embedded shell interface. No Windows shell calls.
    public sealed class Folder
    {
        public Folder Self => this;
        public string Path { get; set; }
        public object Copied { get; private set; }

        public void CopyHere(object item, object options) => Copied = item;

        public static object Copy(string destination, string file)
        {
            var folder = new Folder { Path = destination };
            folder.CopyHere(file, 0);
            return folder.Copied;
        }
    }
}
