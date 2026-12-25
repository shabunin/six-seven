using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Controls;
using WorkBench.Extended;

namespace ExtendedPages
{
    public sealed class Line
    {
        public string Address { get; set; }
        public string Name { get; set; }
        public string Type { get; set; }
        public int Links { get; set; }
        public bool IsOn { get; set; }
    }

    /// <summary>A page with every element of the library, and with the usual ones of WPF beside them.</summary>
    public partial class Everything : UserControl
    {
        public Everything()
        {
            Lines = new List<Line>
            {
                new Line { Address = "1/0/1", Name = "Ceiling", Type = "1.001 switch", Links = 3 },
                new Line { Address = "1/0/2", Name = "Wall", Type = "1.001 switch", Links = 2 },
                new Line { Address = "1/1/1", Name = "Dimmer", Type = "3.007 dimming", Links = 1 },
                new Line { Address = "1/2/1", Name = "Brightness", Type = "5.001 percentage", Links = 0 },
            };
            InitializeComponent();
            Table.SelectedIndex = 1;
            Try.Click += (_, e) => Said.Text = "Tried with " + Count.Value;
            Mode.Click += (_, e) => Mode.IsOn = !Mode.IsOn;
            Notices.Notices = Told;
            News.Click += (_, e) =>
            {
                Told.Tell(new Notice("The line to the house is broken since 14:02. " + string.Join(" ", Enumerable.Repeat("You can go on working, and what you do is sent when the line is there again.", 8))) { Kind = NoticeKind.Warning });
                Told.Tell(new Notice("The file could not be written.", new NoticeAction("Try Again", () => Said.Text = "Tried again") { Stays = true }, new NoticeAction("Save As…", () => Said.Text = "Saved")) { Kind = NoticeKind.Error });
                Told.Tell(new Notice("All has arrived.") { Kind = NoticeKind.Good, Time = TimeSpan.FromSeconds(0.6) });
                Told.Tell(new Notice("Anna has set the name of Ceiling to “Hall” at the same moment. Yours, “Kitchen”, stays.", new NoticeAction("Take Theirs", () => Said.Text = "Hall") { Details = "The name will be “Hall”" }));
            };
            Anything.Click += (_, e) => Quick.Open(new QuickStep("",
                new QuickGroup("Lines", Lines.Select(l => new Words(l.Name, (l.Address, 1), (l.Type, 0.6))).ToArray(), i => LineOf(Lines[i])) { Does = "show it" },
                new QuickGroup("Commands", new[]
                {
                    new QuickLine("Set the number to zero", () => Count.Value = 0) { Note = "Ctrl+0" },
                    new QuickLine("Delete") { Off = "Nothing can be deleted here" },
                }) { Does = "do it" }) { Hint = "What are you looking for" });
        }

        private QuickLine LineOf(Line l)
        {
            return new QuickLine(l.Name, () => { Pages.SelectedItem = TableTab; Table.SelectedItem = l; })
            {
                Icon = Icons.Address, Details = l.Address + " · " + l.Type,
                Next = () => new QuickStep(l.Name, new QuickGroup("What to do", new[] { new QuickLine("Count its links", () => Count.Value = l.Links) }) { Does = "do it" }),
            };
        }

        public NoticeList Told { get; } = new NoticeList();
        public List<Line> Lines { get; }
        /// <summary>Which library this page has got: the one from its package, or that of the program.</summary>
        public static string Library { get { return typeof(PushButton).Assembly.Location; } }
    }
}
