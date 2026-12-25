using System.Windows.Controls;
using Toolkits;

namespace OldToolkits
{
    public partial class Fields : UserControl { public Fields() { DataContext = new Model(); InitializeComponent(); } }
    public partial class Choices : UserControl { public Choices() { DataContext = new Model(); InitializeComponent(); } }
    public partial class Panels : UserControl { public Panels() { DataContext = new Model(); InitializeComponent(); } }
    public partial class Guide : UserControl { public Guide() { InitializeComponent(); } }
}
