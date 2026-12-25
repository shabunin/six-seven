# Extended copy

Many copies at once, with addresses and names made for each of them. It is in the menu of the right mouse button and in the **Edit** menu as **Paste Extended…** (`Ctrl+Shift+V`). It takes what is in the clipboard, or what is selected when the clipboard has nothing that fits.

The window works like the one that people know from other KNX tools. The code is our own: we only looked at that window from outside.

## What can be copied

Areas, lines, segments, devices, groups and group addresses, parts of buildings, functions and trades; several at once. With a line come all its devices, with a room the devices in it if you want.

At the top are the number of copies and the place where they go. All copies are one step for Undo.

## The pages

There is a page for each level of what is copied. Only the pages that matter now are there. New group addresses bring some more.

| Page | Lose | Keep | Create |
|---|---|---|---|
| Areas, Lines | | | new ones |
| Segments | | into the segment that was chosen | into a copy of the segment of the original |
| Devices | without the devices | | with copies of them |
| Associations | no group addresses | those of the originals | new group addresses |
| Main Groups, Middle Groups | | the new addresses go into the old groups | into new groups |
| Sub Groups | | | new ones |
| Building Parts | in no room | in the rooms of the originals | these rooms are copied too |
| Trades | in no trade | in the trades of the originals | |

**Keep Central** leaves group addresses alone that are marked as central, also when all others are made anew.

### Address

| Choice | What a copy gets |
|---|---|
| Fill Up | The first free number |
| Append | The number after the last one in use |
| Start With | Free numbers from this one on |
| Fixed | This number |
| Offset | The number of the original and so many more. On the topmost level it counts once more for each copy |

A number that is in use is never taken. The copy gets the lowest free one instead (with **Start With** the next one above), and the preview shows it in orange. So with an offset of 0 the copies fill the gaps: copies of line 1.4 become 1.1, 1.2 and 1.3 when these are free.

### Names

- **Renaming** replaces a text, or what a regular expression finds. In the new text `{n}` is the number of the copy. `{n+10}` and `{n:00}` are counted from it.
- **Extension** puts something before or behind the name: a text, or a series such as A, B, C or 1, 2, 3. The series has a start value, and can begin anew in each group, line or room.

## Preview

**Preview** shows all that would be made as a tree, with the addresses, the names and the links of the devices. Nothing is made yet. The tree can be saved as text, copied and printed.

## What a copied device does not take along

The serial number, the marks of what was loaded, the last download and the key for Data Secure belong to the original. A copy starts without them, and with a key of its own if the original has one. This is so for every way of copying.

## Paste onto a device that is already there

`Ctrl+C` on one device, then **Paste Special…** (`Ctrl+Alt+V`) on another one or on several at once.

| What is carried over | How |
|---|---|
| Parameters | All of them, with modules and with the data that the manufacturer's app keeps with the device. The same application program is needed |
| Texts and flags of group objects | As chosen |
| Links to group addresses | Instead of the old ones, in addition to them, or left alone |

For devices with different programs, only links, texts and flags are carried over. The object is then looked up by number and size. The address, name and place of the device stay its own. To give a device another program with its settings, use [Replace Device](workbench.md#replace-a-device).

## Simple paste

The usual `Ctrl+C` and `Ctrl+V` are there too. Group addresses pasted onto group objects are linked to them.

## What is missing yet

- Copying into another project that is open next to it.

Code: `ExtendedCopy.cs` (the settings), `CopyPlan.cs` (works out what will be made), `ExtendedCopyWindow.cs` and `PasteOnto.cs` in `src/Apps/WorkBench.Shell/Work`. Tests: `ExtendedCopyTests.cs`, `WindowTests.Copies.cs`, and `ExtendedCopySweep.cs` for the real projects in the folder that `SIXSEVEN_PROJECTS` names.
