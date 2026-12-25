using System;
using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using GongSolutions.Wpf.DragDrop;
using Toolkits;

namespace NewToolkits
{
    public partial class Fields : UserControl { public Fields() { DataContext = new Model(); InitializeComponent(); } }
    public partial class Choices : UserControl { public Choices() { DataContext = new Model(); InitializeComponent(); } }
    public partial class Panels : UserControl { public Panels() { DataContext = new Model(); InitializeComponent(); } }
    public partial class Guide : UserControl { public Guide() { InitializeComponent(); } }
    public partial class Wizard : UserControl { public Wizard() { InitializeComponent(); } }
    public partial class Charts : UserControl { public Charts() { InitializeComponent(); } }

    /// <summary>What Visual Studio makes for Words.resx; the library looks for it.</summary>
    internal static class Words
    {
        private static System.Resources.ResourceManager _all;
        internal static System.Resources.ResourceManager ResourceManager => _all ?? (_all = new System.Resources.ResourceManager("NewToolkits.Words", typeof(Words).Assembly));
        internal static System.Globalization.CultureInfo Culture { get; set; }
    }

    public partial class Languages : UserControl
    {
        public Languages() { InitializeComponent(); }
        public static void Speak(string culture) => WPFLocalizeExtension.Engine.LocalizeDictionary.Instance.Culture = new System.Globalization.CultureInfo(culture);
    }

    public sealed class RaisingModel : Model
    {
        public RaisingModel() { Raise = new Act(p => Count += int.Parse((string)p)); }
        public ICommand Raise { get; }

        private sealed class Act : ICommand
        {
            private readonly Action<object> _do;
            public Act(Action<object> @do) { _do = @do; }
            public event EventHandler CanExecuteChanged { add { } remove { } }
            public bool CanExecute(object parameter) => true;
            public void Execute(object parameter) => _do(parameter);
        }
    }

    public partial class Behaviors : UserControl { public Behaviors() { DataContext = new RaisingModel(); InitializeComponent(); } }

    public partial class Dragging : UserControl
    {
        public Dragging() { DataContext = new Lists(); InitializeComponent(); }

        public sealed class Lists : IDropTarget
        {
            public ObservableCollection<string> Left { get; } = new ObservableCollection<string> { "1.1.1", "1.1.2", "1.1.3" };
            public ObservableCollection<string> Right { get; } = new ObservableCollection<string> { "1.2.1" };
            public void DragOver(IDropInfo info) { info.DropTargetAdorner = DropTargetAdorners.Insert; info.Effects = DragDropEffects.Move; }
            public void Drop(IDropInfo info) { Left.Remove((string)info.Data); Right.Insert(info.InsertIndex, (string)info.Data); }
        }
    }
}
