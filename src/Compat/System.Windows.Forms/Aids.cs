using System.ComponentModel;
using System.Drawing;
using System.Runtime.CompilerServices;

namespace Portable
{
    /// <summary>The help of apps is shown by the program around them, if it wants to.</summary>
    public static class HelpOfApps
    {
        /// <summary>Gets the file, the page to begin with, and the window that asks. Says whether it has shown the help. Without it, or when it says no, the system opens the file.</summary>
        public static Func<string, string?, System.Windows.Window?, bool>? Show { get; set; }
    }
}

namespace System.Windows.Forms
{
    using Point = System.Drawing.Point;
    using W = System.Windows.Controls;

    /// <summary>Opens a file or a page with help.</summary>
    public static class Help
    {
        public static void ShowHelp(Control? parent, string? url) => ShowHelp(parent, url, HelpNavigator.TableOfContents, null);
        public static void ShowHelp(Control? parent, string? url, HelpNavigator navigator) => ShowHelp(parent, url, navigator, null);
        public static void ShowHelp(Control? parent, string? url, string? keyword) => ShowHelp(parent, url, string.IsNullOrEmpty(keyword) ? HelpNavigator.TableOfContents : HelpNavigator.Topic, keyword);
        public static void ShowHelpIndex(Control? parent, string? url) => ShowHelp(parent, url, HelpNavigator.Index, null);
        public static void ShowPopup(Control? parent, string? caption, Point location) => MessageBox.Show(parent, caption ?? "", "Help");
        public static void ShowHelp(Control? parent, string? url, HelpNavigator command, object? parameter)
        {
            if (string.IsNullOrEmpty(url)) return;
            // The page may stand behind the name of the file: "file.chm::/page.htm".
            var parts = url.Split("::", 2);
            var file = parts[0] is var f && f.StartsWith("file:", StringComparison.OrdinalIgnoreCase) && Uri.TryCreate(f, UriKind.Absolute, out var u) ? u.LocalPath : f;
            foreach (var before in new[] { "mk:@MSITStore:", "ms-its:", "its:" }) if (file.StartsWith(before, StringComparison.OrdinalIgnoreCase)) file = file[before.Length..];
            var page = command == HelpNavigator.Topic && parameter is string { Length: > 0 } p ? p : parts.Length > 1 ? parts[1] : null;
            CommonDialog.OnUi(() =>
            {
                if (IO.File.Exists(file)) file = IO.Path.GetFullPath(file);
                else if (!Uri.TryCreate(file, UriKind.Absolute, out var at) || at.IsFile) { MessageBox.Show(parent, $"The help file does not exist.\n{file}", "Help", MessageBoxButtons.OK, MessageBoxIcon.Information); return false; }
                if (Portable.HelpOfApps.Show?.Invoke(file, page, CommonDialog.Front) == true) return true;
                try { global::System.Diagnostics.Process.Start(new global::System.Diagnostics.ProcessStartInfo(file) { UseShellExecute = true })?.Dispose(); return true; }
                catch (Win32Exception e) { MessageBox.Show(parent, $"The help cannot be opened.\n{file}\n{e.Message}", "Help", MessageBoxButtons.OK, MessageBoxIcon.Information); return false; }
            });
        }
    }

    /// <summary>Puts a sign beside a control whose value is wrong, and says why when the mouse is over it.</summary>
    public class ErrorProvider : Component, ISupportInitialize
    {
        private static readonly ConditionalWeakTable<Control, Sign> All = [];
        private readonly HashSet<Control> _mine = [];
        public ErrorProvider() { }
        public ErrorProvider(ContainerControl parentControl) => ContainerControl = parentControl;
        public ErrorProvider(IContainer container) => container.Add(this);
        public ContainerControl? ContainerControl { get; set; }
        /// <summary>The sign does not blink here.</summary>
        public ErrorBlinkStyle BlinkStyle { get; set; }
        public int BlinkRate { get; set { ArgumentOutOfRangeException.ThrowIfNegative(value); field = value; } } = 250;
        public Icon? Icon { get; set; }
        public object? Tag { get; set; }
        public bool HasErrors => _mine.Any(c => GetError(c) != "");
        private Sign Of(Control c) { ArgumentNullException.ThrowIfNull(c); _mine.Add(c); return All.GetOrCreateValue(c); }
        private void Tell(Control c, Action<Sign> how) { var s = Of(c); how(s); if (c.Parent is { HasFace: true } p) p.Face.Field.Take(); c.Put(); }
        public string GetError(Control control) => Of(control).Error;
        public void SetError(Control control, string? value) => Tell(control, s => s.Error = value ?? "");
        public ErrorIconAlignment GetIconAlignment(Control control) => Of(control).Alignment;
        public void SetIconAlignment(Control control, ErrorIconAlignment value) => Tell(control, s => s.Alignment = value);
        public int GetIconPadding(Control control) => Of(control).Gap;
        public void SetIconPadding(Control control, int padding) => Tell(control, s => s.Gap = padding);
        public void Clear() { foreach (var c in _mine) if (GetError(c) != "") SetError(c, null); }
        public bool CanExtend(object? extendee) => extendee is Control and not Form;
        public void BeginInit() { }
        public void EndInit() { }
        protected override void Dispose(bool disposing) { if (disposing) Clear(); base.Dispose(disposing); }

        internal static Sign? Beside(Control c) => All.TryGetValue(c, out var s) && s.Error != "" ? s : null;

        internal sealed class Sign
        {
            private const int Side = 16;
            public string Error = "";
            public ErrorIconAlignment Alignment = ErrorIconAlignment.MiddleRight;
            public int Gap;
            private W.Border? _made;
            /// <summary>What is seen: it lies where the control lies, beside it.</summary>
            public UIElement Element(Control of)
            {
                var b = _made ??= new() { Width = Side, Height = Side, CornerRadius = new(Side / 2.0), Background = System.Windows.Media.Brushes.Firebrick, Child = new W.TextBlock { Text = "!", FontWeight = FontWeights.Bold, Foreground = System.Windows.Media.Brushes.White, HorizontalAlignment = System.Windows.HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center } };
                b.ToolTip = Error;
                System.Windows.Automation.AutomationProperties.SetName(b, Error);
                Stand(of.Bounds);
                return b;
            }
            public void Stand(Rectangle beside)
            {
                if (_made == null) return;
                var isLeft = Alignment is ErrorIconAlignment.TopLeft or ErrorIconAlignment.MiddleLeft or ErrorIconAlignment.BottomLeft;
                W.Canvas.SetLeft(_made, isLeft ? beside.Left - Gap - Side : beside.Right + Gap);
                W.Canvas.SetTop(_made, Alignment switch
                {
                    ErrorIconAlignment.TopLeft or ErrorIconAlignment.TopRight => beside.Top,
                    ErrorIconAlignment.BottomLeft or ErrorIconAlignment.BottomRight => beside.Bottom - Side,
                    _ => beside.Top + (beside.Height - Side) / 2,
                });
            }
        }
    }
}
