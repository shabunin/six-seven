# The port of the real WPF

There is no other WPF in the program: the old small layer was removed on 2026-12-16. Tested on Windows 11, on Fedora 44, and on macOS 15 with an Intel processor.

The idea: take the sources of WPF from Microsoft (MIT license) as a whole, and replace only the bottom layer, the one that holds on to Windows. The sources are in `upstream/wpf`. We do not change them and do not put them into the repository. The [README](../README.md#start-from-the-sources) has the commands that get them.

They are taken at one commit of the branch `release/10.0`. It stands in [THIRD-PARTY-NOTICES.txt](../THIRD-PARTY-NOTICES.txt), and the workflows on GitHub read it there. This is .NET 10 (10.0.17). The reference package `Microsoft.WindowsDesktop.App.Ref`, which the markup compiler needs, is from .NET 10 as well (10.0.16). Do not take other branches.

The license and the authorship are recorded in [THIRD-PARTY-NOTICES.txt](../THIRD-PARTY-NOTICES.txt). If a file of Microsoft is copied into `src/`, its header stays in place, and the file is added to the list there.

## How it is made

| Where | What |
|---|---|
| `tools/WpfSources` | Makes the sources ready for the build: applies the changes from `src/Presentation/edits`, and replaces each call of Windows with a call of our class of the same name. If ours is missing, the call throws `Portable.Missing`. What is missing is written after the build in `artifacts/obj/Presentation.<name>/debug/wpf/missing.txt` |
| `src/Presentation/Platform` | Windows, the message queue, mouse and keyboard, fonts, pictures, the registry, libraries of Windows for the apps themselves. Knows nothing of WPF |
| `src/Presentation/*/Native` | Those very functions of Windows, written in C# |
| `src/Presentation/PresentationCore/Native` | Lines of text: instead of the closed LineServices |
| `src/Presentation/PresentationFramework/Documents` | Layout of documents: instead of the closed PTS |
| `src/Presentation/PresentationCore/Composition` | Drawing through Skia instead of `wpfgfx` |
| `src/Presentation/Host.Avalonia` | Real windows. Avalonia works in the first thread, WPF in its own. They only hand tasks to each other and do not wait for an answer, except for the clipboard and choosing files |

The assemblies are signed with the public keys of Microsoft and carry the version 10.0.0.0, so that apps find them by their references. All of them are listed in one place: `src/Presentation/Port.props`. Besides WPF itself there are the ribbon (`System.Windows.Controls.Ribbon`), `System.Windows.Presentation`, `UIAutomationClient`, five extensions `PresentationFramework-System*` (binding to `DataTable`, `XmlNode`, `XElement` and dynamic objects), and all themes: Aero, Aero2, AeroLite, Classic, Fluent, Luna, Royale. On all systems Aero2 is on by itself. An app takes the others by name.

A debug build optimizes these assemblies too, as those of Microsoft are; otherwise the layout of a window takes half as long again. To step through them in a debugger, build with `-p:DebugPresentation=true`.

A visual that was drawn twice and did not change is kept as a picture of Skia, with all that is below it (`Visual2D` in `Composition/Resources.cs`). Any change in it or below it throws the picture away.

### Other looks

On Windows the system tells WPF which theme, colours and fonts to use. Here `Portable.Look` (`src/Presentation/Platform/Look.cs`) does. `Look.Set` takes the name of a theme, light or dark, the accent, system colours and the font, and tells all windows as Windows would. So WPF changes its styles itself, and nothing is closed.

- The themes of WPF that Windows no longer has can be named too: `Classic`, `Luna` with its three colours, `Royale`, `Aero`, `AeroLite`.
- `PresentationFramework.Workbench` (`src/Presentation/Themes`) is a theme of our own. All its shapes are drawn by one element, `Relief` of the library `WorkBench.Extended` (see [extended.md](extended.md)): flat, round, raised or sunken. The names of its colours are looked up in the program first, so a program can change all of them.
- The windows for messages, files and printers are those of the system in Windows. Where the host has none, they are made of the elements of WPF (`MessageWindow`, `FileWindow`, `PrintWindow`). They take the system colours, so they follow the theme too.
- A window that has no handle yet is not told. So the look must be set before the first window is made.
- A theme may not have styles that say `OverridesDefaultStyle`. Fluent does, so WPF does not take it here as the theme of the system.

### Automation

`UIAutomationClient` is built from the sources of Microsoft, and in place of the system library under it there is `src/Presentation/UIAutomationClient/Native`. It sees only the windows of its own program: it finds elements, presses them, enters values, listens to events. From outside, the program cannot be seen through it: screen readers and outside testing tools will not find the elements.

### Windows Forms inside WPF

`src/Compat/System.Windows.Forms` and `src/Compat/WindowsFormsIntegration` are written anew and are not part of the port. They work both in windows and in the console. The controls of Windows Forms are made of elements of WPF: they have no windows of their own, and `WindowsFormsHost` simply puts them on the page.

- There are about forty usual controls: buttons, fields, fields with a mask, lists, trees, tables (`DataGridView`), tabs, panels with layout, bars of buttons and menus. Beside them there are `Form` with dialogs, lists of pictures, signs at wrong values (`ErrorProvider`), a timer, tooltips.
- A form has a window of its own, or it stands in a page or in a panel (`TopLevel = false`). There it is shown without its frame.
- A form that can be translated takes its places, sizes, fonts and pictures from its resources. So do lists of pictures.
- Own drawing works on all systems: in `OnPaint`, for the things of a list and for the cells of a table. Outside Windows our library draws, see [drawing.md](drawing.md).
- `Help.ShowHelp` opens a `.chm` file in our own window for help.
- There are no messages of Windows (nobody calls `WndProc`), no `PropertyGrid` and no windows to edit properties (`UITypeEditor` does nothing), no `DataBindings`, no windows inside a window (MDI), and no drag and drop.

The tests hold the table and the smaller parts to the answers of the real Windows Forms: small programs in Windows have asked it and have written the answers down. The table differs from it in this:

- It has no `DataSource` and no `VirtualMode`. The app puts the rows in.
- A cell for a picture that has none stays empty. Windows shows a red cross.
- Rows that the app calls equal when it sorts keep their order.
- A check box is in work only from the click on. In Windows it is so as soon as its cell is the current one.
- Chosen cells look as everywhere in the program: grey while the table does not have the focus.
- A wrong value that no handler of `DataError` takes gives a message in the log, not a window.

To see them: `samples/Gallery`, the tab Windows Forms.

### How to add it to a project

| Project | What to add at the end |
|---|---|
| With markup (`.xaml`) | `<Import Project="…/src/Presentation/Wpf.targets" />` |
| Without markup | `<Import Project="…/src/Presentation/Uses.targets" />` |

The assemblies of the port go next to the program, like any others. `--ui` chooses what draws:

| `--ui` | Draws with |
|---|---|
| `wpf` | Skia in a window of Avalonia |
| `console` | cells of the terminal, see [below](#the-console-over-the-port) |

The markup of our projects is compiled into usual BAML by tasks from the SDK (`PresentationBuildTasks`). The SDK package of Fedora 44 (10.0.115) has these tasks. If another distribution lacks them, the SDK from Microsoft is needed.

### Outside Windows

| What differs | How it is done |
|---|---|
| Names of files in the sources of WPF are written in mixed case | `tools/WpfSources` finds a file in any case |
| There is no Segoe UI, Wingdings or Segoe MDL2 Assets | A similar installed font is taken, and icons are made of Unicode characters (`Platform/Fonts/Signs.cs`). A character that a font lacks is looked for in all installed fonts |
| One font file for all weights | The weights are taken out through HarfBuzz (`Platform/Fonts/Face.cs`) |
| Several fonts in one file, such as the usual and the bold one of Helvetica Neue | On macOS Skia opens only the first of them. Each other one gets a file of its own in memory (`Platform/Fonts/Face.cs`) |
| Many fonts of macOS have some names for Windows, but no family among them | The family is taken from the names for the Mac |
| No STA threads | WPF asks our `Portable.Apartment` |
| `Environment.NewLine` is different | Inside WPF it is always `\r\n`, and `\n` goes to the clipboard |
| `System.Windows.Extensions` throws an exception | Our own assembly with the same name: `src/Compat/System.Windows.Extensions` |
| The window manager draws the frame of a window, and its size is not known at once | `AvaloniaWindow` learns it after the window is shown, and tells the windows |
| The window manager may move menus and tooltips and make them active | On X11 it leaves them alone (`Host.Avalonia/X11.cs`) |
| A window may draw its title itself (`WindowChrome`), and each system has its own way to keep such a window movable | The system does the moving and the sizing. Windows keeps its invisible edges, its shadow and what it does at the edges of the screen. macOS keeps its three buttons when the glass of the frame reaches into the window from above. On X11 the program draws the edges, and the window manager is told so |
| An event of the mouse tells where the mouse was in the window. While the program moves that window with the mouse, as it does with the window of a panel, the window has gone on since | The system is asked where the mouse is now (`Host.Avalonia/Pointer.cs`), so the window stays under it and does not tremble |
| WPF plans each picture a little ahead, and on a fast screen the next plan could lie before the last one. An animation with a rate of its own, such as the blinking of the caret, ended the program then | The plan never goes back (`MediaContext.cs.edit`) |
| An event of the mouse waits until the program has time for it. When the first click kept the program busy for half a second, the second one of a double click counted as too late | The host tells when the button went down, and that is the time of the message |
| On X11 a window that is no longer maximized says so before it has its old size again | `AvaloniaWindow` waits for the size. Otherwise WPF would ask for the large one, and the window would keep it |
| The app itself calls `user32.dll` and other libraries of Windows | `Platform/SharedObject.cs` writes, on the fly, a small library with the needed names. About 50 functions work with our windows (`Windows/Functions.cs`). The others return 0, and this shows in the messages of the program. Only Linux, x64 and arm64; not tested on arm64 |

`System.Drawing` draws and prints through Skia: [drawing.md](drawing.md). The registry is described [below](#the-registry-outside-windows).

### Changes to unpacked apps

Some methods of .NET behave differently from .NET Framework, and they cannot be replaced by an assembly with the same name: the app and the program share these types. So `Retarget` (through Mono.Cecil) changes the calls in the unpacked copy. The `.etsapp` itself is not touched. An app that is started right from a folder stays as it is.

| Call | What is used instead |
|---|---|
| `Assembly.LoadFrom`, `LoadFile`, `Load(byte[])`, `AppDomain.Load` | `Instead`: the library goes to its own app, not a second time into the shared program |
| `Thread.SetApartmentState` | does nothing outside Windows |
| `BeginInvoke` and `EndInvoke` of delegates | .NET no longer supports them. The call goes to the thread pool. `EndInvoke` waits for it and gives back the result or the exception, as in .NET Framework (`src/Compat/mscorlib/AsyncResult.cs`) |
| `new Thread`, `Thread.Abort`, `Thread.ResetAbort` | `Instead.Threads.cs`: a thread of the app can be stopped from outside, as in .NET Framework. If it is waiting, `ThreadInterruptedException` wakes it first |
| `HMAC.Create()`, `HashAlgorithm.Create()`, `KeyedHashAlgorithm.Create()`, `SymmetricAlgorithm.Create()`, `AsymmetricAlgorithm.Create()` | .NET does not choose an algorithm any more. The app gets the one that the documentation of .NET Framework names: HMACSHA1, SHA1, HMACSHA1, Rijndael and RSA |
| Names of files in `File`, `Directory`, `Path`, `FileStream`, XML, `Package`, `XpsDocument`, packed files, tables of text (`TextFieldParser`), `WebClient`, pictures of System.Drawing and others | outside Windows `WindowsPaths`: `\` between folders, letters in any case, and the drive `C:` becomes a folder in the data of the program |
| `AppDomainSetup.ConfigurationFile`, `PrivateBinPath` | the settings file of the program, and "no folders": this way NLog and log4net find their settings |
| `Type.GetMethod` by name | methods with `Span` in their parameters or result are not seen. .NET added them, and an old app would take such a method for one it knows and could not call it (NLog looks for `op_Implicit` of a string this way) |
| `new Mutex`, `new Semaphore`, `new EventWaitHandle` with access rights | on Windows with the rights (`MutexAcl` and others), elsewhere a named one without rights. Outside Windows .NET does not make the objects of the rights themselves; the app finds that out from .NET, as it would without us |
| `Environment.GetFolderPath` for the folders of all users | outside Windows .NET gives `/usr/share` and other folders of the system, where the user does not write. Here these are folders of the program's drive `C:`, for example `C:\ProgramData` |
| `Stream.Read` of `CryptoStream`, `DeflateStream`, `GZipStream` | since .NET 6 they give what they have at hand, while old code reads once. Here the buffer is filled until the stream ends, as in .NET Framework |

The stand-in mscorlib has its own `Marshal`: outside Windows `Marshal.GetHINSTANCE` of .NET answers -1. Here it gives the start of the image if .NET laid the library out by sections, otherwise -1 as well (`Portable.Memory`). Of kernel32, outside Windows there are now also `VirtualProtect` (through `mprotect`), `GetModuleFileName`, `GetFileInformationByHandle` (through `statx`, on macOS `fstat`), `CloseHandle` and `OutputDebugString`.

`Retarget` does not touch a library that holds machine code (assemblies of C++): Cecil can neither read it whole nor write it. .NET loads no library that has types inside the type `<Module>`, as some obfuscators make them. Such a library stays as it is, and its app does not open.

`SystemEvents` stays silent outside Windows (`src/Compat/System`).

Of the libraries that the program carries for itself (Jint, Skia, Avalonia, Roslyn and others), an app gets its own if it brought them itself: it has the version it was built with (`AppLoadContext.Private`).

### Windows of apps

- Where nothing is drawn in a window with transparent parts, the mouse goes to the window under it, as in Windows (`Platform/Windows/Solid.cs`). On Linux without a compositor the window itself is cut down to what is drawn.
- In the terminal and in tests on Windows, an invisible real window stands behind each window: an app can ask Windows about its window (`Platform/Windows/Stub.cs`).
- The program ends with its main window, even if an app left its own window open. An app that ends itself (`Application.Exit` of Windows Forms) closes only its own windows.
- What a program has posted to itself comes before what the user does with the mouse and the keys, as in Windows (`Platform/Windows/MessageQueue.cs`).
- Windows can be on several threads. When two threads send each other a message at the same moment, each answers the other one while it waits.
- `MessageBox.Show` works from any thread, also from work in the background. The message gets a thread of its own there, and the work waits for the answer.
- When a program makes its page anew in the middle of a choice in a box, the choice still comes to its end (`Selector.cs.edit`).
- A table on a page of an app that names its columns shows these and no others (`DataGrid.cs.edit`). WPF alone would add one for each property of a row, but pages for ETS count on not having them.
- A picture that is saved as BMP has as many bits for a point in the file as it had before. Libraries that write PDF files look into such a file by themselves, and left the picture out when the number was another one.

### A desktop inside the desktop

An app can run on a small desktop of its own, which we call a stage (`Platform/Windows/Stage.cs`). All its windows, menus and messages are drawn into one picture, and an element of WPF shows that picture in a page of the program (`PresentationFramework/Stages.cs`). This is how [an agent works in an app](agent-apps.md) while the user goes on with their work.

- A stage has its own mouse, keyboard, active window and clipboard, and its windows are on a thread of their own. When the app hangs, the program does not.
- Its first window fills the view. When it needs more room, the picture gets larger and is shown smaller. In a terminal, the part around the mouse is shown.
- What would reach out of the stage is kept back while somebody else than the user works there: opening links and programs, printing, sounds, choosing files outside of one folder.
- A resource in the file of a theme that cannot be frozen belongs to the thread that asks for it first. So it needs `x:Shared="False"`, or it fails on a stage.

## What is tested

The model is the WPF that Microsoft installs with .NET. `tools/WpfProbe.Real` runs the same things on it that `tools/WpfProbe` runs on the port, and the numbers are compared.

| Test | Result |
|---|---|
| Documents: paragraphs, lists, tables, text wrapping, columns, pages | 114 of 115 are laid out like the real ones, to the number. `wm` gets 7 pages instead of 6 |
| 600 random documents, already changed several times | 582 matched |
| 60 documents × 12 changes on the fly, continuous and in pages | the result is the same as for a new document. On five documents in pages, the real WPF differs as well |
| 4000 random paragraphs: plain text | 991 of 1000 matched |
| the same with soft hyphens | 988 of 1000 |
| the same right to left | 944 of 1000 |
| the same with reversed pieces inside a line | 888 of 1000 |
| 69,620 pairs of characters: may a line break between them | 150 differ, nearly all of them rare |
| Tests of the port `tests/SixSeven.Presentation.Tests` | 113 on Linux and on macOS, all pass. One or two of them are for another system and are left out |
| The ribbon and all themes next to the real ones | look the same. The accent color of Fluent comes from the palette of Windows; outside Windows it is a plain blue |
| Ready-made libraries from NuGet, and Windows Forms, on the port: `tests/SixSeven.Toolkits.Tests` | 84 of 84 on Linux and on macOS. The first 47 of them also on Windows, both with GDI+ and with our drawing |
| Live window: HelloEtsApp, the demos EtsApp and DcaApp | open and work |
| Fedora 44, x64: build from the sources and all eleven sets of tests | builds, and the tests pass |
| macOS 15 on an Intel processor: the same | builds, and the tests pass. The program opens its window. Not tested with a mouse there |
| There as well, a live window: Gallery and HelloEtsApp | menus, tabs, a second window, the file dialog, messages and saving work. Tested on an invisible X server, with a frame and without. Not tested with a mouse in sessions of GNOME and Sway |
| Names that our 90 apps need | all those of WPF and of Windows Forms are there, as far as the apps can be read, see [app-survey.md](app-survey.md#missing-names-25-december-2026) |

Apps of others were not run for this: only their names were read. How they work on the port is told in [plan.md](plan.md#trying-the-apps).

## Layout of documents

In WPF the closed library PTS does it. Here it is written anew: from the interface that can be seen in the open sources, and from what the real WPF draws from our documents. Nobody took the library itself apart.

The rules that had to be found out by trying are written next to the code. The main ones:

- Margins of paragraphs collapse across a table. If the space before the table was wide, the next paragraph is pushed away as well.
- A floating piece that did not fit on the page goes alone to the next one, and the text goes on.
- A table stands next to a floating piece if its columns have enough room. On the following pages it stays in the same place and at the same width.
- A table row that is cut off is as high as its content.
- A page remembers not the next paragraph but its own last one: between changes, the next one may be deleted, or another one put in front of it.

## Lines of text

LineServices is closed too, and lines are also made from observation:

- Where a line may break is told by the table of pairs in `LineBreaks.cs`. It is taken from the real WPF: `WpfProbe.Real <folder> pairs` asks it about each pair of characters.
- An embedded element itself says what it wants from a line break next to it, and a piece of text in the opposite direction behaves like such an element.
- Neighboring pieces in the same font are shaped together. Otherwise Arabic joining breaks at their border, and kerning is lost.
- Spaces at the end of a line hang over the edge. In a piece of the opposite direction they take up room if the piece is not alone on the line. Then the line can be squeezed: spaces lose up to a quarter of their width.
- Spaces and soft hyphens do not change the height of a line.

What is missing: hyphenation by dictionary, and the "optimal paragraph".

## Spell checking

`SpellCheck.IsEnabled` works for `TextBox` and `RichTextBox`: errors are underlined, the menu of the right button has suggestions and "Ignore All", `GetSpellingError` and `GetNextSpellingErrorCharacterIndex` work, and so do own dictionaries in `SpellCheck.CustomDictionaries` (a `.lex` file, one word per line, the first line may be `#LID 1033`).

WPF asks for checking through WinRT, and this layer does not have it. So `PortableSpellerInterop` finds the words, and the system gives the dictionary:

| System | Dictionary |
|---|---|
| Windows | its own spell checker (ISpellChecker, through COM, without WinRT), with the same languages as in the settings of Windows |
| Linux | the Hunspell of the system (`libhunspell`), dictionaries from `/usr/share/hunspell`, `/usr/share/myspell`, `~/.local/share/hunspell` and `DICPATH` |
| macOS | Hunspell, if it is installed (for example from Homebrew). The own spell checker of macOS is not asked yet |

If there is no dictionary for a language, there is no checking, as in WPF on Windows without that language. The whole text counts as one sentence, as in WPF on Windows 8 and later. Words with digits are not checked.

## How to compare

```powershell
dotnet run --project tools/WpfProbe.Real -- artifacts/real lines
```

```powershell
dotnet run --project tools/WpfProbe -- artifacts/port lines
```

| Word | What it writes |
|---|---|
| `docs`, `doc-<name>` | Pictures of documents, and the place of each line |
| `numbers` | The same as numbers, for all documents. `Documents.txt` in the tests of the port is made from this file |
| `changes` | How a document changed on the fly differs from a new one |
| `random` | 600 random documents |
| `lines` | 4000 random paragraphs, line by line |
| `written <file>` | The paragraphs written in the file |
| `pairs` | Whether a line may break between two characters |
| `classes` | Which class each character belongs to |

Without a word, scenes with elements are drawn. `tools/WpfShow` shows the same scenes in a live window.

## Pages without Internet Explorer

`WebBrowser` of WPF is a window of Internet Explorer. On Linux, on macOS and in the terminal there is none, so there the port itself shows the page (`src/Presentation/PresentationFramework/Html`). HTML turns into a `FlowDocument`, so the page can be seen both in a window and in the terminal. On Windows, in a window, Internet Explorer stays.

| Present | Missing |
|---|---|
| Text, headings, lists, tables with merged cells, pictures, links, anchors | Scripts: `InvokeScript` answers with an error, `Document` is empty |
| Styles: `<style>`, `.css` files, `style=…`, the old `<font>`, `bgcolor`, `align` | `float`, `position`, flex and grid: blocks go one under another |
| A page with its pictures in one file (`.mht` from Word). The addresses `file:`, `http:`, `https:`, `data:` for pictures, `NavigateToString`, `NavigateToStream` | Frames, video, `canvas` |
| Back, forward, refresh, the events `Navigating`, `Navigated`, `LoadCompleted` | Forms: the fields can be seen, but cannot be sent |

This is enough for the help and the reports that apps make. It is not enough for usual web sites. A link with `target="_blank"` or `mailto:` opens in the browser of the system. Files to run are never opened.

Tests: [Pages.cs](../tests/SixSeven.Presentation.Tests/Pages.cs).

### Help of apps (.chm)

22 of our 23 older apps carry help in `.chm`, and only Windows shows it. So the viewer is our own (`src/Apps/WorkBench.Shell/Help`): the contents on the left, the page on the right, back and forward, and search over all pages. It is the same on all systems, in a window and in the terminal, and it opens with the button Help of an app.

Reading the archive and unpacking LZX are written from descriptions of the format. Checked against Windows itself: 23 help files, with 4685 pages and pictures in them; the content matched, byte for byte, what `hh.exe -decompile` unpacked (despite its name, that command of Windows only unpacks the files of the archive). Tests: [HelpTests.cs](../tests/SixSeven.Host.Tests/HelpTests.cs). The test builds the archives for them itself. With the variable `SIXSEVEN_APPS`, which names a folder with `.etsapp` files, the real ones are checked as well. There are no scripts. The binary table of contents and the index are not read: search stands in for the index.

## The registry outside Windows

Apps read the version of .NET Framework from the registry and keep their settings there. Outside Windows a JSON file stands in for it: `SixSeven/registry.json` in the data folder of the user, or, with `--data`, in that folder. The code is in `src/Compat/Microsoft.Win32.Registry`. `Registry`, `RegistryKey` and all kinds of values work. What an app writes for the whole computer (`HKEY_LOCAL_MACHINE`, `HKEY_CLASSES_ROOT`) is kept in the same file as what it writes for the user; only the key with the version of .NET Framework is made anew each time. The answers are checked against the real registry: the test `Keeps_things_in_the_registry` goes to it on Windows and to the file on Linux, and expects the same. There are no access rights, and no other computers.

## Printing

Printing of WPF (`PrintDialog`, `PrintQueue`, `XpsDocumentWriter`, `DocumentPaginator`) works on all systems, in a window and in the terminal. `ReachFramework` is taken from Microsoft, while `System.Printing` is our own (`src/Presentation/System.Printing`): that of Microsoft is in C++/CLI.

| Where | Printers |
|---|---|
| Everywhere | "PDF file": writes the pages into a PDF, and asks for the name of the file |
| Linux and macOS | Printers of CUPS: the list and the paper through `lpstat` and `lpoptions`; printing goes to `lp` as a finished PDF |
| Windows | The printers of the system, through winspool and GDI |

A page is first recorded as a picture of Skia, then goes into the PDF or into the context of the printer (`src/Presentation/Platform/Printing`). Microsoft builds the print settings (PrintTicket) from DEVMODE. Our DEVMODE is our own on all systems, and the merging of settings is written anew: it removes what the printer cannot do, and gives a named paper its size. In converting inches to tenths of a millimeter, Microsoft has an error by a factor of 10 (2540 instead of 254). A change fixes it.

`System.Drawing.Printing` and `PrintDialog` of Windows Forms go to the same printers outside Windows, see [drawing.md](drawing.md#printing).

`SIXSEVEN_PRINTERS=file` leaves only "PDF file": this way apps are tested without printing anything needless. Tests: [Printing.cs](../tests/SixSeven.Presentation.Tests/Printing.cs). On Linux scripts play a printer of CUPS; on Windows "Microsoft Print to PDF" prints into a file.

## What is next

The general plan is in [plan.md](plan.md). Here is only the port.

**Priority: coverage, not pixels.** The main thing is that as many elements of WPF as possible are there, and that they work. Crashes, hangs and elements that do not work we fix. Small differences in numbers from the real WPF (line breaks, layout of documents) we leave as they are, as long as nothing breaks because of them.

1. Input through IME (Chinese, Japanese, Korean).
2. Spell checking on macOS through its own checker.
3. EMF metafiles, and with them the print preview of Windows Forms. Of our apps, only the library of diagrams in MOOVnGroup reads a metafile, and that app does not start anyway.
4. Hyphenation by dictionary: WPF gets no hyphenator, and breaks lines at spaces and soft hyphens. libhyphen has dictionaries, but our replacement of Line Services must ask them, and it must also draw the hyphen that is not in the text.

### The console over the port

`--ui console` shows the program on the port right in the terminal. The trial worked: HelloEtsApp works fully, from the table to the export of CSV. Without a desktop, for example over ssh, the program takes it by itself.

How it is made:

- **A pixel of the screen is a cell.** WPF believes that the screen is, say, 120×36 pixels, with 8×16 of its units in a pixel. From there it rounds the layout to whole pixels itself, that is, to cells. No separate widgets are needed: the real elements of WPF work.
- **There is one font.** Any letter is 8 units wide, and a line 16 high, whatever font and size the app asks for. Ideographs take two cells.
- **Drawing** (`src/Presentation/PresentationCore/Composition/CellSurface.cs`). Fills become the background of cells, thin lines become frames, pictures become quarters of a cell in two colors, curves become Braille dots. Effects and transparent shadows are lost.
- **Colors.** Apps are light and the terminal is dark, so the lightness is turned over. `SIXSEVEN_TERMINAL=light` leaves the colors as they are. A program that says it is dark (`Look.IsLight` is false) keeps its colors too.
- **The theme** `PresentationFramework.Terminal` lies over Aero2: `[✓]`, `(•)`, `▸`, scroll bars one cell wide, the calendar, menus. What it lacks is taken from Aero2. A program can put colors of its own in the place of the colors of this theme, but no other shapes.
- **Windows** (`src/Presentation/Host.Terminal`): a frame, a title, moving and resizing with the mouse. A large window takes the whole screen by itself. The window for choosing files is made of elements of WPF (`FileWindow.cs`), and so are messages. It opens also over ssh on Windows, where WPF itself refuses it because nobody sits at the desktop.

What is tested:

| Where | What |
|---|---|
| Linux and macOS | 33 tests of `tests/SixSeven.Terminal.Tests` in a terminal in memory: mouse, text input (Cyrillic too), menus, a table, pictures, windows, files, a document with search, tooltips, an agent in an app. The first 19 of them also on Windows |
| macOS over ssh | The program takes the terminal by itself, and shows a project and an app |
| Terminal of Windows | HelloEtsApp starts and is drawn |
| Terminal of Linux | the same, and the menu opens with the mouse |
| In memory, by pictures | HelloEtsApp with the export of CSV, and all pages of `samples/Gallery`, Windows Forms included |

What is missing, or comes out rough:

- Letters are wider than the app expects, so on a narrow terminal the columns are cramped. It is comfortable from 120 cells wide.
- Ribbon and DocumentViewer work (the tabs `Ribbon` and `Document viewer` in `samples/Gallery`): the ribbon switches, and search in the document finds the text of `Glyphs`. A font that the markup names by its file is also the font of cells in the console. Which apps of others were tried is written in [plan.md](plan.md#trying-the-apps).
- Clipboard: copying works; pasting goes through the means of the terminal itself.

To look without a terminal: `tools/ConsoleProbe "wait 5;click 2 1;shot menu" -- project.knxproj --app some.etsapp` runs the steps and writes pictures. `-- gallery` shows the gallery.
