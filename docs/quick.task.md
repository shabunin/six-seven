# Task: the quick menu

All of it is built. What came out differently than planned, and the measured times, are in [section 12](#12-how-it-came-out). How it is used is told in [workbench.md](workbench.md#the-quick-menu), and how an app uses it in [extended.md](extended.md#the-quick-menu).

## 1. Goal

One field to go anywhere and to do anything, without the mouse and without knowing where a thing is. You type a few letters of what you want, in any order and with small mistakes, and the first line is the right one most of the time.

What there was before is a list of commands: whatever had the typed words in its name was shown. Half of that list were the ways to make a panel (**Add panel**, **Open tab**, **New window**, each for every kind of panel). Nothing of the project was in it, no app and no product.

## 2. Decisions

1. **Everything has one line.** A panel is there once, by its name. Enter goes to it when it is open, and opens it when it is not. The three ways to place a new panel, "Group Addresses + Topology", "Project only" and the like leave the quick menu. They stay in the menu **Panels**.
2. **No second list of commands.** The commands are the entries of the real menus: of the menu bar, of **Add**, and of the menus with the right mouse button. What is added there is found here by itself, with its keys. An entry that is off now is shown pale and says why, when the program knows it.
3. **A step inside a step.** What needs one more answer does not open a window. The same field asks the next question: **Add device** goes on to the products of the catalog. The name of the step stands before the text, and a sign on the right of a line tells that it leads further.
4. **One way to pick.** The windows that let the user pick one thing out of many (link with a group address, assign to a room, replace with a product) become steps of the quick menu too. They stay reachable from where they are now, and open the quick menu right at that step.
5. **The field is in the window**, at its top in the middle, over what is there. It is no window of its own. So it stands at the same place on every desktop and in a terminal.
6. **Nothing of the search leaves the computer.** What was used is kept with the settings, and for things of a project with the project's own view, not in the project file.

## 3. What is found

| Kind | What the words are compared with | Enter | Further |
|---|---|---|---|
| Device | address, name, room, product, order number, serial number, description | shows it | parameters, group objects, download…, read info, assign to a room…, replace…, copy the address, delete |
| Group address | address, name, main and middle group, description, data type | shows it | linked objects, read, write…, link…, copy the address, delete |
| Area, line, main group, middle group | address, name | shows it | add device…, add group address…, download… |
| Room and other parts of a building, trade | name, and the names above it | shows it | add…, devices in it |
| Group object | number, name, function, name of the device | shows the device at this row | link with…, unlink |
| Parameter of the device that is chosen | name, page, value | shows the page and goes to the field | |
| Command | name, the menu that it is in, other words for it | does it | |
| Panel and page of the diagnostics | name, other words for it | opens it or goes to it | |
| App | name, maker | starts it or goes to it | |
| Product | order number, name, maker, application | adds it to the line of now | how many, to which line |
| Project | name, folder, tag | opens it | |
| Setting | name, other words for it, its choices | goes to it | its choices: **Theme** shows the themes and puts them on while you go through them |

An address that is typed as such is taken as one: `1.1.5` and `1/2/3` come first, before all that only has these digits in its name. When there is no such device or group address, the first line offers to make it.

Group objects and parameters come only when there is little else, or when the words fit them far better. There are very many of them, and they would hide the rest.

## 4. What can be done with what is chosen

While the field is empty, the first lines are what can be done with the chosen things. These can be of different kinds: two devices and three group addresses, or a line and a room. So each action says what it is for:

1. the kinds of things that it can be done with,
2. whether it takes one of them at a time or many,
3. why it cannot be done right now, when there is a reason, such as "Connect to the bus first".

- [x] An action is listed when **every** chosen thing is of one of its kinds. Two devices and three group addresses have **Copy**, **Cut** and **Delete** in common. **Add device** is there for a line, a segment, a room or a trade, and never for a device or a group address.
- [x] What is done with all that is inside, such as **Download**, **Check** and **Print Labels**, is for everything that can have devices in it. So a line and a room have it in common.
- [x] An action that takes one thing is not listed for several.
- [x] With different kinds, two more lines lead to a part of them: **Only the 2 devices**, **Only the 3 group addresses**.
- [x] What fits only a part of the chosen things is still found when it is typed. The line says what it is for: "only the 2 devices".
- [x] What fits none of them is found too. It is pale, and says what has to be chosen first. What needs no choice, such as **Add area**, says where the new thing comes to.
- [x] The heading names what is chosen: "1.1.5 Switch actuator", "3 devices", "2 devices, 3 group addresses".
- [x] The order is always the same, so the fingers can learn it. Eight lines are shown, and the heading leads to the rest.
- [x] The menus, the toolbar and the quick menu ask the same actions. An entry of a menu that is off tells the reason under the mouse.
- [x] The same actions are the next step of everything that is found.

| Action | For | At a time |
|---|---|---|
| Add device | line, segment, part of a building, trade | one |
| Add area; line; segment | the topology; area; line | one |
| Add main group; middle group; group addresses | all group addresses; main group; middle group, or a main group without middle groups | one |
| Add building part; function; trade | all buildings, part of a building; part of a building; all trades, trade | one |
| Edit Parameters | device, its group objects | one device |
| Link with… | group objects; group address | many; one |
| Link in Order, Unlink | group objects | many |
| Read Value | group address, every group of them, group objects, group address of a function | many |
| Write Value | group address, group objects, function and its group addresses | one |
| Download and its parts, Compare, Restart, Unload, Master Reset | device, and all that has devices in it | many |
| Check Devices, Print Labels | the same | many |
| Device Info | device | many |
| Put into Room, Park, Update Application Program, Replace Device, Add to Device Templates | devices | many |
| Preview Filter Table | coupler | one |
| Split Project | areas and lines, or parts of buildings, or trades | many |
| Open | everything | one |
| Copy, Cut, Delete | everything that can be deleted; group objects lose their links | many |
| Move to | all but areas, main groups and group objects | many of one kind |
| Copy Address | line, device, group address | many |
| Paste and its other ways | where the copied things fit | one |
| Properties | everything | many of one kind |

## 5. How it is searched

- [x] Each typed word has to be found somewhere in the thing, in any order: `kit sw` finds "Switch kitchen", and `1.1 blind` the blinds on line 1.1.
- [x] A word fits, from best to worst: the whole word, the start of a word, the first letters of several words (`ga` for "Group Addresses"), a part of a word, its letters in the right order with others between them.
- [x] One wrong, missing or swapped letter is forgiven in a word of four letters and more, but only when nothing else is found.
- [x] Capital letters, accents and `ё` do not matter.
- [x] A word typed on the wrong keyboard layout is found: `вумшсу` is "device". This is tried when the text as it stands finds nothing.
- [x] What was used lately and often goes up, for commands in all projects, for things in this one.
- [x] What belongs to the chosen thing goes up a little: the same line, the same device, the commands that work on it.
- [x] The order does not jump: with one more letter lines only leave, unless a much better one is there.

## 6. How it looks

- [x] A wide field with large letters. Below it the lines, below them one line with the keys that work now.
- [x] A line has the icon of its kind, the name with the found letters marked, pale details, and on the right the keys or the kind.
- [x] The lines stand in groups with a heading: the best group first, five lines at most of each. "All 37" at the end of the heading is a step that shows only these.
- [x] While the field is empty: what can be done with what is chosen, and below it what was used last. Nothing else.
- [x] When nothing is found it says so, and offers the search in the whole project (**Project Search**) and in the catalog.
- [x] It has the looks of the theme, as all parts of `WorkBench.Extended`. The field with its lines becomes a part of that library, so apps can use it.

## 7. Keys

| Keys | What they do |
|---|---|
| Ctrl+Space, Ctrl+Shift+P | opens it. A second time closes it |
| Up, Down | the next line, over the headings. After the last comes the first |
| Page Up, Page Down | the next group |
| Enter | does what the line says |
| Ctrl+Enter | the same, and the field stays open: add three devices one after the other |
| Right (at the end of the text), Tab | the next step: what else can be done with this thing |
| Left or Backspace (in an empty field), Shift+Tab | one step back |
| Esc | one step back, and closes it in the first step |

- [x] The mouse can do all of it too: a press on a line, on the sign at its end, on the name of a step. A press beside it closes it.
- [x] Ctrl+Space works in a terminal. Most terminals send another character for it.
- [x] Screen readers are told the line that is chosen and how many there are.

## 8. The steps

- [x] **Add device**: products of this project first, then those used before, then the whole catalog. The line shows where the device comes to. `3x` before the text adds three of them.
- [x] **Add group address**: type a name, and the next free address of the middle group is taken. An address before the name is taken as it is.
- [x] **Add** for areas, lines, groups, rooms and trades: type a name.
- [x] **Link with…**: the group addresses that fit the data type come first. A new name offers to make a new one.
- [x] **Put into Room…**, **Move to…**, **Replace Device…**, **Update Application Program…**.
- [x] **Download…**: all, a part, the application, only the address. What would be downloaded is told before Enter. The questions that the program asks before a download stay.
- [x] **Write…**: a value for a group address, by its data type.
- [x] **Connect…**: the interfaces that are known, and those that are found while it is open.
- [x] **Go to a view**, **Apps**, **Open project**, **Theme**, **Colour Mode**, **Accent Colour**, **Text Size**.

## 9. How fast

- [x] It opens at once, also in a project with 5,000 devices and 50,000 group addresses. The words of all things are made ready while nothing else is to be done, and follow each change.
- [x] A letter is seen as soon as it is typed. The search runs beside it, takes less than 50 ms in such a project, and a new letter stops the one before.
- [x] A catalog with 100,000 products is searched in less than 100 ms.
- [x] Only the lines in sight are made.

## 10. Tests

- [x] A table of typed texts and what has to come first, in several languages and with mistakes in them.
- [x] The times of section 9, with a made-up project of that size.
- [x] A table of choices, of one kind and of several, and the actions that have to be there for each.
- [x] Every entry of every menu is found by its name, and none of them is there twice.
- [x] Each step in the window: forward, back, Esc, Ctrl+Enter, the mouse.
- [x] All themes, and the terminal.

## 11. The order of the work

1. The search alone, with its tests (sections 5 and 9).
2. The field with its groups and steps in `WorkBench.Extended` (sections 6 and 7).
3. The actions for what is chosen (section 4), the commands from the menus, the panels, the apps, the projects, the settings. The old list goes away.
4. The things of the project and what can be done with them.
5. The catalog, then the other steps. The old windows for picking go away.
6. The terminal, documents, pictures.

## 12. How it came out

**Different from the plan**

- The words of the things are read on the thread of the window, in small slices, because only one thread may read a project. The search itself runs beside it.
- A device is not moved, linked or replaced in a window any more, but two windows are left: the one that assigns group objects when the new device has another program, and the one that tells what an update has lost. They open only when there is something to decide.
- **Add …** in the menus still opens the window with all fields. The quick menu asks for the name alone, and **All options…** leads to that window.
- An interface that wants a password is asked for it in a window. Passwords are not typed into this field.

**Times**, in a debug build on a computer with 16 cores, with made-up data:

| What | Time |
|---|---|
| The menu opens, project with 5,002 devices and 50,000 group addresses | 0.1 s, the next time less than 0.01 s |
| All words of this project are ready | 0.8 s the first time and 0.4 s after a change, in slices of which the longest took less than 0.1 s |
| A step opens there | up to 0.4 s (**Link with…**, the first time) |
| A letter is seen | up to 0.034 s |
| The search there, when something fits | less than 0.01 s |
| The search there with a mistake, with another keyboard, or when nothing fits | 0.03 to 0.1 s |
| The search in 100,000 products | less than 0.02 s when something fits, and else 0.07 to 0.1 s |

So the search is faster than wanted when something fits. When nothing does, it tries mistakes and other keyboards, and in the project it takes up to twice the 50 ms that were wanted. The typed letters do not wait for it.
