# Scripts

A script is a short JavaScript program that works in a KNX project: it makes rooms and group addresses, links objects, checks a project, writes tables, or asks devices on the bus.

```js
let n = 1;
for (const room of ["Kitchen", "Hall"]) {
  const light = project.ensureSpace(`House/Ground floor/${room}`).addFunction(`${room} light`, "switchable light");
  light.link(project.ensureAddress(`1/0/${n++}`, `${room} light`, "1.001"));
}
```

There are three ways to run one, and all of them use the same engine, the same objects and the same library:

| | |
|---|---|
| In the window | The app **Scripts**, which comes with the program: menu **Apps** |
| On the command line | `SixSeven.Scripts run <script> <project>` |
| By an AI agent | In a [session](sessions.md), through `SixSeven.Scripts mcp`, a server for the Model Context Protocol |

## Try and apply

**Try** runs the script, shows each change that it would make, and takes all of it back. **Apply** runs it for real. All changes of a run are one step for undo. When a script fails, none of its changes stay.

What goes to the bus cannot be taken back. So in a try nothing is sent that changes something, and the list shows what would be sent.

## The editor

Scripts is an app that comes with the program. **Apps** → **Scripts** opens it as a panel, which can be moved, put beside others or into a window of its own, see [workbench.md](workbench.md#arrange-panels).

- The editor starts with a new script. It makes room when another one is opened, unless something was written in it.
- **Library** on the left: the scripts of the project, your own, and the samples. See [Global scripts and project scripts](#global-scripts-and-project-scripts).
- **Parameters** on the right come from the header of the script. **Reference** beside them has everything that scripts can use, and the editor completes names while you type.
- **Changes**, **Console** and **Files** below show what has come of a run.
- **Breakpoints:** a click beside the number of a line, or F9. A right click sets a condition, or a text to log instead of stopping. When the script has stopped, F10 goes to the next line, F11 into a function, Shift+F11 out of it, F5 on. The variables are on the right and beside the lines.
- **Console:** a line of JavaScript is run at once, for real, and can be undone. While a script has stopped, the line sees its variables and changes nothing. `console.clear()` empties it.
- The editor, the colours of the code and the console follow the theme of the program, and so does the font for code. See [workbench.md](workbench.md#themes).
- While a script runs, the rest of the window is locked. Closing the window stops the script first. This holds for the main window too when Scripts has a window of its own.
- Closing Scripts asks when a script was not saved.

### Global scripts and project scripts

| | Where they are | Who has them |
|---|---|---|
| **Project Scripts** | In the project, and in its file | Everybody who works on this project |
| **Global Scripts** | Files in a folder of yours: `SixSeven/scripts` where the system keeps settings, or `scripts` in the folder of `--data` | You, in all projects |
| **Samples** | They come with the program | Everybody. What you change in one is saved as a script of your own |

- **+** at a heading makes a new script there. The button at the right end of the tabs says where the open one is kept, and can put a copy at the other place.
- A right click on a script opens it, copies it, renames it or deletes it. F2 writes a new name in the list. The name in the header changes with it, and when you change the name there, the script gets it when you save.
- To add, change, rename or delete a project script is a step of the project, as any other: **Undo** takes it back, the others in a [session](sessions.md) see it at once, and a draft or a proposal can hold it. In the window that shows a proposal you can read the lines that are different. It is in the file when the project is saved.
- When somebody else has saved a script that is open here, the editor shows the new text. If you have changes of your own in it, they stay, and you are asked when you save.
- While a script runs, project scripts cannot be saved, renamed or deleted: that would become a part of the step of the script.
- Earlier versions of a global script are kept in `.history` in its folder. A project script has the undo of the project.

A project may come from somebody else, and its scripts too. None of them runs by itself. Read one before you press **Apply**, and give it the bus only when you know what it does there.

### Keys

These keys belong to the scripts while you work in this panel. All others do what they do in the rest of the program.

| Keys | Action |
|---|---|
| Ctrl+S, Ctrl+Shift+S | Save the script, or all that are open. The project is not saved. |
| Ctrl+N, Ctrl+F4 | Make a new script, or close this one. |
| Ctrl+O | Find a script in the library. |
| Enter, F2, Del in the library | Open, rename or delete the script. |
| Ctrl+PgUp, Ctrl+PgDn | Go to the script on the left or on the right. |
| Ctrl+F, F3, Shift+F3, Esc | Find a text in the script, go to the next or the one before, close the search. |
| Ctrl+Z, Ctrl+Y | Undo and redo in the text. They never go on in the project. **Undo in project** does that. |
| Ctrl+Space | List what can be written here. Enter, Tab or a double click takes a name from the list; any other key leaves what you typed. |
| F5, Ctrl+F5, Shift+F5 | Try, apply, stop. |
| F9, F10, F11, Shift+F11 | Set a breakpoint, step, step into, step out. |

Ctrl+W closes the whole panel, as with any other.

## A script for others

The header says what a script is and what it asks for:

```js
/**
 * @name Rooms with lights
 * Makes rooms with a light in each.
 * @param {string} floor="House/Ground floor" - Where the rooms are
 * @param {number} lights=2 - Lights in each room
 * @param {"tree"|"list"} [kind] - A choice
 */
```

Scripts can use each other: `export function …` in one, and `import { … } from "its-name"` in the other. The function names of ets5jint work too, for scripts that were written for it.

There may be a project script and a global one with the same name. A project script gets the one of the project then, and a global script gets the global one. `"project:its-name"` and `"global:its-name"` say which one is meant. A global script never gets one out of a project unless it says so: a project that you open cannot slip its own code into your scripts.

All objects and functions: `SixSeven.Scripts api` prints them as TypeScript.

## The command line

```
SixSeven.Scripts run rooms house.knxproj                      only a try
SixSeven.Scripts run rooms house.knxproj --apply              into the file; a copy of it is kept
SixSeven.Scripts run rooms house.knxproj --to new.knxproj     into another file
SixSeven.Scripts run rooms --session house --apply            in a project that is open in the program
SixSeven.Scripts run check.js house.knxproj --check --json    for other programs
SixSeven.Scripts run project:rooms house.knxproj              a script that is kept in the project
SixSeven.Scripts list house.knxproj                           all that can be run there
SixSeven.Scripts show project:rooms house.knxproj             the code of one
```

`project:` is only needed when there is a global script with the same name.

`--to` does not write over a file that is there, unless you add `--replace`, and it does not take the name of a folder. This is looked at before the script runs, so nothing has gone to the bus then.

In a session the changes of a script are a [proposal](sessions.md#proposals), as those of an agent. They go into the project itself when somebody has invited the script with a level that allows it: `--invitation` takes the code that **Copy Settings** gives for an agent.

Output that goes into a file or to another program, such as that of `--json`, is UTF-8 without a BOM, and a script from the standard input (`-` in place of its name) is read as UTF-8 too. PowerShell reads what a program says with the code page of the console, and gives text to a program with another one. When you keep the output there, pass it on, or pipe a script in, run `[Console]::OutputEncoding = $OutputEncoding = [Text.UTF8Encoding]::new()` first. In Windows PowerShell 5.1 `>` still writes UTF-16, and `Get-Content` needs `-Encoding UTF8` for a script that has other letters than the English ones.

The exit code is 0 when all is well, 1 when something has failed, 2 for a wrong command line, and 3 when `--check` has found something to change. The password of a project is read from the variable `KNX_PROJECT_PASSWORD`. `--help` lists the rest.

## The bus

Scripts have no access to the bus until you give it: with the switch **Bus** in the editor, or with `--bus read` or `--bus write` for a project from a file, which also needs `--interface <address>`. In a session a script uses the connection of the session, as far as [its level](sessions.md#what-an-agent-may-do) says.

`bus` can read, write and wait for values, listen, look which devices answer, find a serial number, read the state of a device, compare a device with the project, and restart it. The samples whose names begin with "Bus:" show how.

## AI agents

An agent such as Claude can look at a project, write scripts, try them and apply them, and work with devices if you let it. It gets there in one way: as a member of a [session](sessions.md). It opens and saves no file itself. You see each of its steps, you can take them back, and you say how much it may do.

It speaks the [Model Context Protocol](https://modelcontextprotocol.io) with `SixSeven.Scripts mcp`, over the standard input and output. That program only passes things on. What the agent may do is checked by the process of the session.

### Invite one

1. Open the project and choose **Invite an AI agent…** in the menu **Session**. If the project is in no session yet, one begins.
2. Say how much the agent may do. There are [four levels](sessions.md#what-an-agent-may-do), from **Minimal**, where each change waits for your yes, to **Full**, where nobody is asked.
3. Press **Copy Command** and paste it into a terminal. It starts Claude Code, and the agent comes in by itself:

   ```
   claude --mcp-config /path/to/sessions/agents/house/1.json
   ```

   The line is for one agent and this session. Claude Code keeps nothing of it. For another program, **Copy Settings** copies what it has to know.
4. Ask for something: "Which group addresses are not linked?"

It is your agent now, and that is in its name: "Claude Code (Anna)". Everybody sees it like that, in the list of people, at each step and at each question. You can go on working while it does. Select something and say "this one": the agent can read what you have selected in the window.

### For all conversations

You can also tell the agent about the program once and for all. The button **AI agent** in the editor has the lines to copy. For Claude Code:

```
claude mcp add knx -- /path/to/SixSeven.Scripts mcp --folder /path/to/projects
```

Then it finds the project files in the folder, and the sessions that run on this computer. For a file it comes into a session too:

| The file is… | What happens |
|---|---|
| in a session | The agent comes into that one |
| open in a window, but in no session | The window begins a session, with all that is not saved yet, and the agent comes into it |
| not open | A session begins [in the background](sessions.md#sessions-in-the-background). You can join it at any time |

Nobody has invited this agent. So it is called "Claude Code (no owner)", and stays at the level **Minimal** until you [take it over](sessions.md#whose-agent-it-is).

With `--session house` it can only go into that session. A session on [another computer](sessions.md#from-another-computer) has to be named like that, `--session house@computer`: an agent does not go to other computers by itself. `--as` gives the agent another name. If the settings of your client still have `--bus` or `--interface` in them, the server starts all the same, and does not look at them: you say in the session what the agent may do on the bus.

### Tools

| Tool | |
|---|---|
| `describe_project` | What is in the project, who is there, what the agent may do, and what you have selected. When there are several projects, it lists them |
| `changes` | What others have changed since the agent looked last, and what has become of its proposals. So it does not read everything again |
| `script_api` | How scripts are written, and what they can use |
| `run_script` | Runs a script. `try` shows each change and makes none. `apply` makes them, as one step. `propose` puts them into a proposal. With numbers of lines it shows the variables there |
| `undo` | Takes back the last step of the agent, or withdraws its proposal. Steps of others stay |
| `save_project` | Writes the file of the project, for all in the session. The first time a copy of what was there is kept. It never writes over another file |
| `saved_scripts` | The library, which is the same as in the editor. A name that begins with `project:` is that of a script in the project. To save one there is a change of the project, so at the level **Minimal** it is a proposal. The library itself is no part of a project: an agent adds scripts to it at any level, and writes over one that is there only from the level **Project** on |
| `products` | Searches the catalog, and reads product files (`.knxprod`) from the folder |
| `create_project` | Makes a project in a session of its own. It gets a file with `save_project`. The master data of KNX come from a product file, so one has to be there first |
| `connection` | How the connection to the bus stands, which interfaces there are, connect, disconnect |
| `ask_devices` | Asks devices: which ones answer, what they are, and what is different from the project. Nothing is changed in them |
| `change_devices` | Loads, unloads, restarts and resets devices. With `try` it only tells what would be done, and all that stands against it |
| `telegrams` | What was heard on the bus, with the names and values of the project, or counted for each sender and each address |
| `use_app` | Opens an app and works in its panel, as a person does: reads it, fills in fields, presses buttons. You see it in your window. See [agent-apps.md](agent-apps.md) |
| `job` | What takes long goes on by itself. This tells how it stands, waits for it, or stops it |

All of them are always there, because you can change at any time what the agent may do. What it may not do is refused, with the reason and with who can change that.

A script is the way to change a project. It can hold many changes, it succeeds or fails as a whole, and it is one step for undo.

What the agent can reach is limited: projects and product files in the folder, projects in sessions, the library, the catalog, and the apps that you allow it one by one. Product files that it reads itself are not added to your catalog, and it cannot take products out of a project file: a project is opened by its session only. Scripts cannot open files, start programs or use the network. What a script reads out of a project goes to the agent, though, and so to the company that runs its model. Think of that before you give it the project of a customer.

### An agent on the bus

The connection belongs to the session, and all in it share it. How far the agent may go is part of [its level](sessions.md#what-an-agent-may-do). When you have to be asked, a script is tried first, and the question shows each value that it would send. With your yes it can send those, and nothing else.

**Listen only** in the menu **Bus** counts more than any level. While it is on, agents and scripts can read what is heard, but nothing they do sends a telegram: no question to a device, no value, no download. They are told that you have set it so, and there is no tool to turn it off.

### Downloads

1. `change_devices` with `try` takes addresses or a line, and a task: `partial`, `all`, `program`, `parameters`, `groups`, `address`, `address_by_serial` or `overwrite`. Without a task it is what has changed, and all for a device that never got its address. For each device it says whether it answers, what has changed, what will be loaded, warnings, and what stands against it. It also warns of what was never tried on real devices. Nothing is written.
2. Without `try` it looks once more. If something stands against it for one of the devices, nothing is done at all. If the level says so, the window shows the devices and what each of them gets, and waits for you. Telegrams to a secured device are encrypted, and none of them goes out before your yes. The window says then that this device is checked only when the download starts.
3. The work goes on as a job. When somebody has to press a programming button, the agent is told so at once. It can stop the job before the next device, or at once.

Couplers are loaded first, the nearest one before the others. After the first device that fails, the others are not begun. How it ended is noted in the project, also when it was broken off. `save_project` keeps that.

Full access takes away the questions, and not the checks. A device of another kind, an address that two devices have, or a program that is missing stops a download at every level. A master reset is for one device in each call, wants its address twice, and is only for [the very device of the project](#what-is-known).

Only one works with devices at a time, in the window or as an agent. The others are told who it is.

Some devices, such as gateways, are set up by an app of their maker and not by a download alone. For them there is `use_app`, with [questions of its own](agent-apps.md#what-it-may-do-there).

### From an empty folder to a loaded device

What an agent does when you ask for "a new project with this dimmer at 1.1.5, loaded and checked", with the product file in the folder:

| Tool | With |
|---|---|
| `products` | `read: "dimmer.knxprod", search: "dimmer"` → the id of the product |
| `create_project` | `name: "House"` → the session `House`, in the background |
| | You join the session, take the agent over, and give it the level **Project and bus** |
| `run_script` | the script below, `mode: "apply"` |
| `save_project` | `file: "House"` → `House.knxproj` |
| `connection` | `action: "find"`, then `action: "connect", to: "if-1"`. You allow it |
| `change_devices` | `devices: ["1.1.5"], try: true` → what would be done, which it shows to you |
| `change_devices` | `devices: ["1.1.5"]`. You allow it, and it goes on as a job |
| `job` | `id: 1, wait_seconds: 60`, until it is over. You press the button when it asks |
| `ask_devices` | `what: "compare", devices: ["1.1.5"]` |
| `save_project` | so that the file knows what was loaded |

```js
project.addProduct("the id");
const dimmer = project.line("1.1").addDevice("the id", { number: 5, name: "Dimmer" });
dimmer.set("delay", 7);
dimmer.objects[0].link(project.ensureAddress("1/0/1", "Kitchen, switch", "1.001"));
```

### Secrets

Passwords and keys do not go through the agent, at any level.

- **A project with a password, in a session:** the window asks whether to let the agent in. With **Allow** the password goes to the program of the agent, and the agent itself never sees it.
- **A project with a password, not open:** open it in the program first. Or put the password into the variable `KNX_PROJECT_PASSWORD` in the environment of the server.
- **A secured interface:** only you can connect it, in the window. The agent then uses the connection of the session.

### The journal

All that an agent does on the bus is written down: time, agent, tool, session, device and result, without secrets. There is a file for each month in `SixSeven/journal` where the system keeps settings, or where `--journal` says. Work with devices also goes into the log of the project, if it has one.

## What scripts do not do

- **Load devices.** That is done in the program, or by an agent with `change_devices`.
- **Show secrets.** Passwords, tool keys and group keys are not shown to scripts, so no script and no agent can give them away. A script can see that a device or an address is secure.
- **Go on for ever.** A script may compute for a minute and wait for ten; `--time` changes the first.

## What is known

- **Undo** in the window takes back your own steps only. Those of an agent are taken back in the panel **Session**, or by the agent when you ask it to.
- A product that a script has brought into a project in a session stays there when the step is taken back. Others may have used it meanwhile.
- Inviting an agent was tried with a program that speaks the same protocol, and not yet with Claude Code itself.
- In projects from ETS 4 and the first ETS 5, functions of rooms have no types and no roles.
- Only stdio is there for agents, no HTTP server.
- What an agent does with devices was tried on virtual ones only, not on real ones. The code that loads a device is that of the window, see [loading.md](loading.md). [What to try on real devices](agent-hardware-check.md) is a list for that.
- A master reset by an agent is the same as **Master Reset…** in the window: a factory reset (erase code 2 in the KNX specification), see [loading.md](loading.md#how-to-use-it). An agent resets only a device that is surely the one of the project: it has to tell the mask and the serial number that the project has. A download brings the number into the project. In the window you can reset others too.
- What was loaded is in the project, but not in its file until it is saved. The session keeps it until then.

## How it is made

- `src/Scripting/SixSeven.Scripting`: the engine [Jint](https://github.com/sebastienros/jint) and the objects that scripts see. They stand on the public types of the SDK; what those do not have is in `Inside.cs` alone. The attribute `Doc` on each member is the source of the reference in the editor, of the completion and of the TypeScript. Its text names a property ("Completion status.") or says what a function does ("Removes a tag."). Agents get only the texts that say more than the name.
- `src/Apps/ScriptStudio`: the editor, an app like any other, with [AvalonEdit](https://github.com/icsharpcode/AvalonEdit).
- `src/App/SixSeven.Scripts`: the command line and the server for agents.
- An agent has the descriptions of the tools before it all the time, so they are short: 15 tools, about 3,900 tokens. `ToolTests` keeps them like that. All answers are plain text, and long lists come in parts.
- A try is a real run in an undo step that is taken back. Nobody in a session gets to see it.
- The idea and the first function names come from ets5jint, which the author wrote for ETS 5 in 2021.
