# Elements for apps

`WorkBench.Extended` is a small library of elements for WPF: toolbars, tabs, tables, fields with a hint, trees, chips. The windows of WorkBench, the script editor, the app with virtual devices and our panel for ETS are made of it. An `.etsapp` can use it too.

- **In this program** the elements have the looks of the theme, and change with it while they are open.
- **Everywhere else**, as in ETS, they are plain and light.

The usual elements of WPF get the theme here without the library. An app that has only buttons, fields, lists and tables needs nothing new. The library is for what WPF does not have, and for colours of your own drawing that should follow the theme.

## Use it in an app

The library uses only WPF, and it is built twice from the same sources:

| Project | For |
| --- | --- |
| `src/Extended/WorkBench.Extended` | this program |
| `src/Extended/WorkBench.Extended.Ets` | apps for .NET Framework 4.8, as ETS needs them |

1. Reference the second one from the project of the app.
2. Put `WorkBench.Extended.dll` into the package, beside the assembly of the app.
3. For ETS, sign it with the same key as the app: build with `-p:WorkbenchKey=path/to/key.snk`.

```xml
<UserControl xmlns:e="clr-namespace:WorkBench.Extended;assembly=WorkBench.Extended" …>
  <DockPanel>
    <e:Band DockPanel.Dock="Top" Kind="Tools" Padding="4,2">
      <e:ToolRow>
        <e:ToolButton Icon="{x:Static e:Icons.Refresh}" Content="Read" />
        <e:SearchBox DockPanel.Dock="Right" Hint="Find a room" MinWidth="80" MaxWidth="200" />
      </e:ToolRow>
    </e:Band>
    <e:TableGrid ItemsSource="{Binding Rooms}" />
  </DockPanel>
</UserControl>
```

Our panel for ETS is a whole example: [src/Apps/WorkBench](../src/Apps/WorkBench). A page with every element is in [tests/Toolkits/Extended](../tests/Toolkits/Extended).

**Which copy counts.** This program has the library itself, and gives it to all apps instead of the one in their package. Otherwise a new theme would not reach them. So an app may meet a newer version than the one that it was built with. For this reason nothing public in the library is renamed or taken away. New things are only added.

**Not tried yet:** a package with this library in ETS itself. To build one for ETS you need the libraries of the ETS SDK, and we have no computer with ETS here. What we have tried: the library builds for .NET Framework 4.8, and an app for .NET Framework with a copy of it opens here, with every theme and without one.

## The elements

| Element | What it is |
| --- | --- |
| `Band` | A bar from one side to the other. `Kind` says what it is for: `Tools` within a panel, `Head` with the name of a panel, `Title` for the same in a window that has no other title, `Strap` for a row of fields or a heading, `Status` at the bottom, `Bar`, `Menu` and `Top` for a window |
| `ToolRow` | What stands in a toolbar, side by side. When the room is short, a box with a `MaxWidth` gets narrower, and the rest goes into a second row |
| `ToolButton` | A button of a toolbar with an `Icon`, text or both. `IsOn` for a mode, `HasList` for an arrow, `Joins` for two buttons that belong together. A click gives the keyboard back to where it was, such as the table below |
| `PushButton` | The usual button with room at its sides, and with an `Icon` if you like |
| `RailButton` | The head of a part of a sidebar |
| `HintBox`, `SearchBox` | A field that says what belongs there while it is empty. The second one has a lens |
| `NumberBox` | A whole number with two small buttons, which are one round button in some themes. `Least`, `Most`, `Value` |
| `PageTabs`, `PageTab` | Pages with tabs. A name such as `Devices (12)` shows its number on a ground of its own. `Tools` is what stands beside the tabs |
| `TableGrid` | A table to look something up in: one line for each thing, headings that are never cut off, and nothing to write in unless you want it. A column as wide as its cells grows when a wider one comes, also behind a column that takes the rest. The keyboard stays in it when rows go or are made anew, and what is typed in a cell is taken when the keyboard goes elsewhere. It is a `DataGrid` with these settings |
| `QuickMenu` | One field that finds things and commands while you type. See [below](#the-quick-menu) |
| `Splitter` | What the user drags between two parts. `IsAcross` when one is above the other |
| `Fold`, `FoldSign` | The sign that opens and closes a part, and the sign alone |
| `Chip` | A small thing with a name that can be taken away or moved |
| `Flyout` | The ground of a small window that opens over the page, for a `Popup` |
| `DialogWindow` | A window that asks something |
| `Sheet` | The ground of a panel. In some themes panels are sheets with round corners |
| `Glyph`, `Icons` | An icon in the colours of the theme, and our icons. `Icons.Draw` makes one of your own from its lines, with the letter that a terminal shows for it |
| `Relief` | The frame that all of these are drawn with: flat, round, raised or sunken. With `CutsCorners` what is in it ends at its round corners too |
| `Stripes` | Slanted stripes of two colours, for a bar that shows that something goes on |
| `NoticeBar` | Notices at the edge of a page. See [below](#notices) |

There are also styles. Ask for them by the key, `Style="{e:Theme TreeRow}"`:

- `TreeRow` for a `TreeViewItem`, `ListRow` for a `ListBoxItem`, `LineRow` and `LineHead` for the rows and the headings of a `ListView` with columns;
- `PageViewer` for a `FlowDocumentPageViewer` that shows what will be printed;
- `Title`, `Heading`, `Strong`, `Body`, `Caption` and `CodeText` for text.

`TreeRow` belongs into the resources of the tree as the style of all its rows, because WPF does not hand it down by itself:

```xml
<TreeView.Resources>
  <Style TargetType="TreeViewItem" BasedOn="{StaticResource {ComponentResourceKey {x:Type e:Looks}, TreeRow}}" />
</TreeView.Resources>
```

## Colours and sizes

- **Markup:** `Background="{e:Theme Soft}"`, `Width="{e:Size 90}"`. Both follow the theme. The second one grows with the size of the text.
- **Code:** `e.SetResourceReference(Panel.BackgroundProperty, Looks.Key("Soft"))`.
- **Own drawing:** `Looks.Of(this, "Text")` gives the brush of now. `Looks.Follow(this, isResized => InvalidateVisual())` tells when there are other looks.
- **Rows, of which there are thousands:** `e:Kept.Ground="Soft"`, `e:Kept.Ink="Dim"`. It is the same, but WPF does not look the name up again whenever a row comes or goes.

The names that most apps need:

| For | Names |
| --- | --- |
| Grounds | `Page`, `Row`, `Panel`, `Soft`, `Side`, `Field`, `Form`, `Popup` |
| Lines | `Line`, `Edge`, `EdgeStrong`, `GridLine` |
| Text | `Text`, `TextSoft`, `Dim`, `Off`, and `OnAccent` on the accent |
| The accent | `Accent`, `AccentLine`, `AccentText`, `Hover` |
| A chosen row | `Mark` with `OnMark`, and `MarkIdle` without the keyboard |
| News | `Error`, `ErrorBack`, `Good`, `GoodBack`, `Warning`, `Note`, `NoteText` |
| Corners | `Radius`, `RadiusSmall`, `RadiusField` |

Every ink can be read on the grounds that it is meant for, with a contrast of at least 4.5 to 1. Icons have at least 3 to 1, and 2 to 1 on a button that is pressed. Tests check this for all themes.

**A row that is chosen.** Some themes fill it with a strong colour, and then dark text cannot be read on it. `TreeRow`, `ListRow` and `TableGrid` take care of this. For rows of your own set `e:Marked.IsOn="True"` on the element that has the ground `Mark`: all inks in it change then.

**The tab of the page that is seen** is dark in some themes. `PageTab` and the usual `TabItem` take care of this too, also when the name of a tab is an element with an icon. For tabs of your own set `e:Marked.IsTabOn="True"` on the name.

## The quick menu

`QuickMenu` is what opens with Ctrl+Space in WorkBench. An app can have one of its own. It lies over the page, so put it last into a `Grid` that has the whole page:

```xml
<Grid>
  <DockPanel>…</DockPanel>
  <e:QuickMenu x:Name="Quick" />
</Grid>
```

```csharp
var rooms = new QuickGroup("Rooms", names, i => new QuickLine(all[i].Name, () => Show(all[i]))
{
    Details = all[i].Floor,
    Next = () => new QuickStep(all[i].Name, new QuickGroup("Do", CommandsFor(all[i]))),
}) { Does = "show it" };
Quick.Open(new QuickStep("", rooms, commands) { Hint = "What are you looking for" });
```

| Part | What it is |
| --- | --- |
| `QuickStep` | One question. `Open` shows the first one, and a line leads to the next with `Next` |
| `QuickGroup` | Lines of one kind under a heading. It takes a few lines as they are, or the `Words` of very many things and a function that makes the line for one of them. Only lines in sight are made. A third form makes lines out of the typed text, such as "New room “Cellar”" |
| `QuickLine` | A name with an `Icon`, `Details` and a `Note`. `Act` is what Enter does. `Off` makes the line pale and tells why. With `IsText` the line only tells something: it can be long, and nobody can choose it |
| `QuickWhen` | When a group is there: always, only with typed text, only with an empty field, or only when nothing else fits |

- **After a change** call `Refresh()`: the groups are asked again, and the chosen line stays.
- **The search runs on another thread.** It reads the lists of `Words` that you gave. Do not change such a list, give a new one.
- **To show something at once**, such as a colour, set `Preview` of the lines, and `Left` of the step to put it back.

`Finder` is the search alone, for a list of your own. `Finder.Find` gets the text and the things, a `Findable` for each kind, and tells which of them fit, the best first. The `Words` of a thing are its name and other texts that count less. Each typed word has to be in one of them. `Typed.Marks` tells the letters that fitted.

## Notices

A notice tells something and does not stop the user, as a message box would. `NoticeBar` shows a `NoticeList`, the newest first, and takes no room when the list is empty.

```xml
<DockPanel>
  <e:NoticeBar Notices="{Binding News}" DockPanel.Dock="Bottom" />
  …
</DockPanel>
```

```csharp
News.Tell(new Notice("The file could not be written.", new NoticeAction("Try Again", Write)) { Kind = NoticeKind.Error });
News.Tell(new Notice("All has arrived.") { Kind = NoticeKind.Good, Time = TimeSpan.FromSeconds(5) });
```

- **`Kind`** gives the colour and the icon: `News`, `Good`, `Warning` or `Error`.
- **`Time`** lets it go by itself. It waits while the mouse or the keyboard is on the notices. Without a time it stays until the user closes it or presses one of its buttons.
- **`Topic`**: a new notice takes the place of the one with the same topic. `Close(topic)` takes it away when it is not true any more.
- **`IsPinned`** is for a question that waits for an answer. Newer notices come after it.
- `Reach()` brings the keyboard to the notices.

## For whoever works on the library

- Nothing but the public parts of WPF. No types of the program, of the SDK or of another library.
- It has to compile for .NET Framework 4.8 too. `dotnet build src/Extended/WorkBench.Extended.Ets` works on every system.
- Every element is on the page of the tests. `WindowTests.Every_theme_dresses_all_elements` opens it in all themes and checks that all text can be read, that all buttons stand out or none does, and that things in one row are of one height. `Every_theme_dresses_the_usual_elements` does the same with the elements of WPF. `ExtendedTests` opens the page without a theme, as it is in ETS.
- With the variable `SIXSEVEN_WORKBENCH_SHOTS` set to a folder, the tests write their pictures there.
