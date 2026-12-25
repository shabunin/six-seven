using System.Globalization;
using System.Windows;
using System.Windows.Controls;

namespace Knx.Ets.Sdk.Dialogs
{
    /// <summary>Asks for the key that devices are locked with: eight digits, as ETS writes it.</summary>
    public partial class BcuKeyDialog
    {
        private TextBox? _text;

        public BcuKeyDialog() => InitializeComponent();

        public void InitializeComponent()
        {
            if (_text != null) return;
            (Title, Width, SizeToContent, ResizeMode, ShowInTaskbar, WindowStartupLocation) = ("BCU key", 340, SizeToContent.Height, ResizeMode.NoResize, false, WindowStartupLocation.CenterOwner);
            _text = new TextBox { MaxLength = 8, Margin = new Thickness(0, 4, 0, 8) };
            var ok = new Button { Content = "OK", IsDefault = true, IsEnabled = false, MinWidth = 80 };
            _text.TextChanged += (_, _) => ok.IsEnabled = IsKey(_text.Text);
            ok.Click += (_, _) => DialogResult = true;
            var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
            buttons.Children.Add(ok);
            buttons.Children.Add(new Button { Content = "Cancel", IsCancel = true, MinWidth = 80, Margin = new Thickness(8, 0, 0, 0) });
            var all = new StackPanel { Margin = new Thickness(10) };
            all.Children.Add(new TextBlock { Text = "Key of the devices, as eight hexadecimal digits:" });
            all.Children.Add(_text);
            all.Children.Add(buttons);
            Content = all;
            Loaded += (_, _) => _text.Focus();
        }

        private static bool IsKey(string text) => text.Length == 8 && uint.TryParse(text, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out _);
        /// <summary>That of devices without a lock, if nothing else was entered.</summary>
        public uint BcuKey => _text != null && IsKey(_text.Text) ? uint.Parse(_text.Text, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture) : uint.MaxValue;

        void System.Windows.Markup.IComponentConnector.Connect(int connectionId, object target) { }
    }
}
