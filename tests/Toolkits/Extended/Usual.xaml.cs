using System.Collections.Generic;
using System.Windows.Controls;

namespace ExtendedPages
{
    /// <summary>A page with the elements of WPF alone. Apps that know nothing of our library are made of these.</summary>
    public partial class Usual : UserControl
    {
        public Usual()
        {
            Lines = new List<Line>
            {
                new Line { Address = "1/0/1", Name = "Ceiling", Type = "1.001 switch", IsOn = true },
                new Line { Address = "1/0/2", Name = "Wall", Type = "1.001 switch" },
                new Line { Address = "1/1/1", Name = "Dimmer", Type = "3.007 dimming" },
            };
            InitializeComponent();
            Table.SelectedIndex = 1;
        }

        public List<Line> Lines { get; }
    }
}
