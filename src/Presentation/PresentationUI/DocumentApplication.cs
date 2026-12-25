using System.Windows.Input;
using MS.Internal.Documents.Application;

namespace MS.Internal.Documents.Application
{
    internal sealed class DocumentStream
    {
        internal static readonly string XpsFileExtension = ".xps";
    }
}

namespace MS.Internal.Documents
{
    /// <summary>The viewer of the XPS program of Windows. The framework knows its name and its commands; nobody makes one here.</summary>
    internal sealed class DocumentApplicationDocumentViewer : System.Windows.Controls.DocumentViewer
    {
        private static RoutedUICommand Command(string name) => new(name, name, typeof(DocumentApplicationDocumentViewer));

        public static RoutedUICommand RequestSigners { get; } = Command(nameof(RequestSigners));
        public static RoutedUICommand ShowRMCredentialManager { get; } = Command(nameof(ShowRMCredentialManager));
        public static RoutedUICommand ShowRMPermissions { get; } = Command(nameof(ShowRMPermissions));
        public static RoutedUICommand ShowRMPublishingUI { get; } = Command(nameof(ShowRMPublishingUI));
        public static RoutedUICommand ShowSignatureSummary { get; } = Command(nameof(ShowSignatureSummary));
        public static RoutedUICommand Sign { get; } = Command(nameof(Sign));
        public DocumentApplicationState StoredDocumentApplicationState { get; set; }
        public void SetUIToStoredState() { }
    }
}
