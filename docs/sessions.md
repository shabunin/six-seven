# Sessions: attach, detach and working together

A project can be kept open without a window, like a session of tmux. Windows and terminals attach to it and detach, and the session lives on. Several people can work in it at once, each with a window of their own and at their own place in the project, some in the graphical interface, others in a terminal. [AI agents](#ai-agents) and scripts can come in too, and all of them also from another computer.

This has nothing to do with the SDK: apps work with an ordinary project and do not know about the session.

## How to use it

```
SixSeven project.knxproj --session house     begin a session
SixSeven --attach house                      attach
SixSeven --attach                            to the one that was begun last
SixSeven --attach house --as Anna            under the name Anna
SixSeven --attach house@computer             to one on another computer
SixSeven --sessions                          what there is, and who is there
SixSeven --sessions computer                 the same on another computer
```

The same is in the menu **Session** and in the [quick menu](workbench.md#the-quick-menu).

| What | How |
|---|---|
| Close the window or the terminal | You are detached. The session goes on, and your changes are in it |
| **End the session…** | It ends for everyone, and each keeps a copy of the project of their own |
| Save | Writes the file of the project for everyone |
| Undo | Undoes only your own steps, also those from before somebody has saved |
| **Members and history** | Opens the panel **Session** |

**The file is still an ordinary file.** Whoever opens it while a session has it is told so in a notice, with the names of those who are there, and **Attach** leads into the session. What is done in the file alone does not get to the others, and whoever saves last writes over the other.

**At the next start** the window goes back into the sessions that its projects were in. One on another computer is offered with a notice, for that computer may be off.

## The panel Session

On the left is who is in the session, and where each of them is in the project. The arrow goes there. Each one has a colour. The mark with their letters is also in the project tree, in the tables, and at the bottom of the window. A mark with only a frame means that this one cannot be reached at the moment, or has left.

On the right is what was done, the newest first: when, by whom, what it was and what it has changed. A press on a person shows only their steps, and the search box finds words in them.

Below the people are the [drafts](#drafts) and the [proposals](#proposals) of agents.

**Go to** shows the thing that a step has changed. **Revert** takes a step back, whoever has done it, also when they have left the session or the project was saved since. The menu of a person takes back all steps of theirs at once. To take something back is a step of your own, and Undo brings it back. Not more is taken back than what the step did:

- What was changed after it stays.
- What somebody else has set at the same moment stays.
- What somebody has made the same once more, on purpose, stays.
- What somebody else has deleted since does not come back.

## When two do something at the same moment

Nobody is asked to do something once more because somebody else was faster.

- **Two make something new**, a device, a line or a group address: both stay. If both have taken the same address, the second one gets the next free one, and is told.
- **Two set the same value**: the one that comes second stays. Both are told, with both values, and one press gives you the other one: **Use Mine** or **Use Theirs**.
- **Somebody deletes what you have selected**: you are told, and **Restore** brings it back.
- **Something cannot be kept**, because what it belongs to is gone: you are told what it was.

These are notices at the bottom of the window. They do not stop you. One that offers something stays until you take it or close it. **F6** goes to them too.

**What you are typing stays** when changes of others come in. If somebody has changed the same field in the meantime, your text counts when you finish it, and both of you are told as above. **Escape** shows the value of now.

## When the session cannot be reached

You go on working. What you do waits in your window, and the bottom of the window counts it. The program tries again and again, and sends all of it when the session is back. Nothing has to be repeated.

- **The process of the session has gone**: the program starts it again. It reads its log from the disk, and all that anybody was told of is in there. The same happens when the computer was switched off.
- **The program was updated** while a session was running: when nobody is in it, whoever comes goes on in the new version. When somebody still is, the program says who. It goes on when they have left. A new version in a folder of its own can come into the session too, if the two understand each other. The session goes on in the older one then until it is stopped.
- **Something goes wrong in the process**: it ends, and a new one begins. The reason stays in the file `house.error` in the folder of the sessions as long as the session is there.
- **The log is damaged**, by a bad disk for example: all that was done before that place is kept. You are told from what time on something is missing. The damaged log stays as `house.damaged`. When the file of the project has more than that, the program says so, and does not write over it.

## Who may do what

The menu of a person in the panel **Session** says what they may do:

| | |
|---|---|
| **Full access** | The usual one |
| **Drafts only** | The project itself stays as it is. See [below](#drafts) |
| **Read-only** | Fields and tables can be read, and say why nothing can be changed. Nothing can be sent to the bus |

Everybody who may change the project can set this for the others, but not for themselves. It still counts when somebody goes and comes again. For an agent the menu says more, see [below](#what-an-agent-may-do).

This is there against mistakes. All who can reach a session are the same user of the same computer, so it is no lock against somebody who wants to get around it.

## Drafts

A draft is a copy of the project to try something in, while the others go on. Begin one with **New draft…** in the menu **Session**, or with the plus sign in the panel. The draft of an agent is called a [proposal](#proposals).

It opens in a tab of its own, with a bar above that says what it is. A draft has its own steps and its own Undo. It has no file and no connection to the bus. Others can open it as well, and work in it with you.

**Merge…**, or **Review Changes…** in the panel, shows what is different, one line for each thing: in the project, in the draft, and what both have changed. You choose line by line. What you take over is one step for Undo. After that the draft is closed, or it goes on from there. What you have left out is offered again the next time.

**Mark as Ready…** tells the others that they can look at it. **Resume** takes that back, and **Discard…** ends the draft. Whoever has made the draft is told what was taken over and what was not.

Drafts end with their session. There can be sixteen at once, with the proposals. `--sessions` lists them below their session, and `--attach house+1` goes into one.

## AI agents

An agent is a member of a session, like a person, and works in the same project as you. There is no other way for it into a project. **Invite an AI agent…** in the menu **Session** lets one in: you say how much it may do, and copy one line into a terminal. What it can do then is in [scripting.md](scripting.md#ai-agents).

### What an agent may do

| Level | In the project | On the bus |
|---|---|---|
| **Minimal**, the usual one | Reads. Each change is a [proposal](#proposals) that waits for a yes | Nothing |
| **Project** | Changes and saves it without a question. Each step can be taken back | Nothing |
| **Project and bus** | The same | Reads. It [asks](#questions-about-the-bus) before each write and each download, and before it changes the connection |
| **Full** | The same | All of that without a question |

The project and the bus can also be set apart from each other. So an agent can make proposals and read the bus, or only look.

You set the level when you invite the agent, and later in its menu in the panel **Session**. A new level counts at once. When it gets lower while the agent loads devices, the one that is at work is finished, and the next one is not begun. The agent can see its level, and cannot change it.

The same levels hold when an agent works in the panel of an app, such as that of a DALI gateway. You are asked before it opens one, see [agent-apps.md](agent-apps.md).

Your own scripts, those of the library, are no part of a project, so no proposal can hold a change of one. An agent adds scripts of its own there at any level. It writes over one that is there only where it changes the project without a question, which is from **Project** on. Below that a script of yours stays as it is, and so does one that comes with the program. What is written over is kept as an [earlier version](scripting.md#global-scripts-and-project-scripts).

**Full** takes away the questions, and not the checks: whether it is the right device, whether two devices have the same address, whether the program fits. Passwords and keys do not go through an agent at any level.

### Whose agent it is

An agent belongs to the person who has invited it, and that is in its name: "Claude Code (Anna)". A second one of hers is "Claude Code 2 (Anna)". The session makes these names, and an agent cannot choose another owner. The session remembers all of this, also when it was interrupted.

- **Only the owner can give an agent more rights**, and never more than the owner has. Everybody who may change the project can take some away.
- **What the owner may do counts too.** When somebody lowers the owner, the agents of the owner go down at once.
- **The owner is asked.** Questions and proposals go to the owner, and the others only see them. When the owner has left, they wait until the owner comes back or somebody else who may change the project answers.
- **An agent that nobody has invited** is "Claude Code (no owner)", and stays at **Minimal**. **Take Ownership**, in the notice when it comes or in its menu, makes it yours. Then you can give it more.
- **An invitation is for one agent.** When its program is started again, the agent has its old name and its old level back, and never a higher one.

### Proposals

What an agent at the level **Minimal** changes does not go into the project. It goes into a proposal, which is a [draft](#drafts) of that agent, and waits there until you decide. It is never accepted by itself.

A notice tells you when there is one. It stands in the panel too, under **Drafts and proposals**.

- **Accept All** takes all of it over, as one step for Undo.
- **Review Changes…** shows what is different, one line for each thing. You can accept some of the lines.
- **Reject…** throws it away. You can write why.

The agent hears what you have decided, with your words and with what you have left out. Until then it can go on with its proposal, or withdraw it.

When two proposals change the same thing, the second one is compared again after you have accepted the first, and shows the conflict. You choose what stays.

An agent with more rights makes a proposal when you ask it for one.

### Questions about the bus

At the level **Project and bus**, the agent asks before it changes something in the real house. A notice at the bottom of the window shows the devices and what each of them will get, or the group addresses and the values. **Details…** shows all of it when there is more.

- **Allow** counts once, and only for what was shown.
- **Allow All Downloads** counts for this agent alone. It still asks before it sends a value, unloads, restarts or resets a device, or changes the connection. **Download without confirmation** in its menu turns that off again.
- **Deny** says no. In the window behind **Details…** you can write why, and the agent hears that.

An app that the agent works in asks in the same way before it works with a device. That yes counts for one address, until the agent gives the app back.

A question waits until somebody answers it. You are asked in the window only, and never in the chat with the agent.

### Sessions in the background

An agent can work on a project that nobody has open. A session begins in the background then, without a window. It stands in the menu **Session** and in `--sessions` like any other, and you can join it at any time.

It ends by itself when everyone has left and nothing is unsaved or waits for an answer. Otherwise it stays, also when the computer is switched off, and the program offers it to you at the next start.

There are never two sessions of one file. When you have it open in a window without a session, that window begins one for the agent, with all that is not saved yet.

## From another computer

A session on another computer is reached over `ssh`. Its name is `house@computer`. What comes after the first `@` goes to `ssh`, so it can also be `house@anna@computer`, or a name from your settings of `ssh`.

In the program: **Attach to a session…**, then **On another computer…**. It offers the computers from the settings of `ssh` and those that you have used.

What it needs:

- `ssh computer` has to sign in with a key, without asking anything. You have to be the same user there whose session it is.
- The server for `ssh` has to run there. On macOS that is **Remote Login** in the system settings, and on Windows the optional feature **OpenSSH Server**. Both are off at first.
- The program has to be there, in a version that understands the one here. Start it there once, and again after an update: it leaves word of where it is.

When something of that is missing, the program says what.

What is different then:

- **Save** writes the file on the computer of the session. **Save As** makes a copy on yours.
- **The bus** is connected from the computer of the session, and interfaces are looked for there. So you can work at home with an installation that only that computer reaches.
- You can also **begin** a session there: give it the name `house@computer`. The project goes there, and gets its file with the first Save.
- **Scripts and agents** take the same name: `--session house@computer`. An agent goes to another computer only when you have started its program with that.

Nothing listens in the network for this, and no port is opened. `ssh` says who may come in.

Another way is to work in the terminal of the other computer: `ssh -t computer`, and `SixSeven --attach house` there. Windows does not give out remembered passwords over `ssh`, so you are asked for the password of a protected project.

## Stop a background server on Windows

Each running session has an orange icon in the Windows notification area. Check the hidden icons if needed. Click the icon to see the session name. Detach all windows and terminals, then choose **Stop server and keep session**. The server checks again for attached clients before it stops.

Stopping releases the program files and the bus connection. The project snapshot and edits stay in the local session folder. The original project file is unchanged. Choose **Session** → **Attach to a session** or use `--attach` to resume. Use **End** in an attached window only when you want to remove the session.

## How it is made

- **A session is a process of its own** (`--serve`). The first window starts it, but it does not depend on the window or the terminal.
- **It keeps a log**: it holds the project file it started from and the list of changes in order. It also holds the connection to the bus, if one was made. It takes a change if its author has seen all the ones before, and sends it out to the others. It opens a project itself only when it begins in the background.
- **It checks what each one may do**, for each step, each telegram and each turn at a device. The windows and the program for agents only show it. So it does not help an agent to speak to the session in a way of its own. The owners and the levels are kept on the disk with the log.
- **Each window has a full copy of the project.** A step is done there at once, and goes out by itself. If a step of somebody else has come first, the window takes its own back, does the other one, and does its own once more on top of it. A thing that was taken in between, such as an address, is another one then.
- **Identifiers and numbers.** What was given once is not given again, also when the thing was deleted or its making was undone: it may come back. Each one in the session has numbers of their own to give, so two new things never get the same one. Each copy remembers the highest of each kind that it has seen, and who attaches later is told them. Things that are taken over from another project bring their own identifiers.
- **What is loaded.** The others are told of each download, also when it broke off and changed no mark in the project. So nobody's undo says that a device has something that it does not have any more.
- **The log is on the disk**, in the folder `sessions` next to the settings. A step is told to the others when it is written there for certain. The log of a project with a password is encrypted. The process does not know the password: whoever comes has to. Only a first password goes through it: nothing was encrypted before, so the process passes it on to those who are in the session, and does not write it down.
- **Files that somebody else has just now.** Several programs read the notes of the sessions. On Windows a file cannot be replaced or deleted while another program reads it, and a virus scanner reads files too. So this is tried again for up to a second (`SharedFile.cs`). When a session is ended, its note is removed first. If that cannot be done, the session is not ended: it goes on, and the one who asked is told why. Another file of it that cannot be removed then stays in the folder, where nobody reads it any more.
- **A draft is a session of its own**, with a process and a log. It is called `house+1`, and knows where it belongs.
- **An app that an agent works in** comes into the session by itself, at the place of the agent and with a copy of the project of its own. So its steps and telegrams are those of the agent, and the session checks them like all others. See [agent-apps.md](agent-apps.md#how-it-is-made).
- **No network is needed and there are no ports.** The connection goes through a unix socket, on Windows too, in a folder that only this user can enter.
- **To another computer** the program starts `ssh`, and that starts the program there with `--relay`. It passes on what is said between the session and your window. It finds the program through a small file `come` in the folder of the sessions, which the program writes when it starts. This works with the usual shells, on Windows with `cmd` and with PowerShell.

Code: `src/Core/SixSeven.Core/Sessions`, the window in `MainWindow.Session.cs`, `MainWindow.Drafts.cs`, `MainWindow.Notices.cs`, `MainWindow.Agents.cs`, `MainWindow.AgentApps.cs` and `MainWindow.Elsewhere.cs` of `src/Apps/WorkBench.Shell`.

### How it is tested

Tests let several people work at random in one session: edits, undo, taking back steps of others, saving. Lines break in between, and the process is killed. At the end all must have the same project, and nothing may be in it twice. `tests/SixSeven.Program.Tests` does it with the real processes of the program. More of these runs are done with the variable `SIXSEVEN_SEEDS`, `SIXSEVEN_SEEDS=1000-1999` for example.

## What is known

- Before an update on Windows, close the windows, stop each background server from the notification area, and close the programs for AI agents that use `SixSeven.Scripts`. All of them hold the program files. The [README](../README.md#update) says how to update.
- All in a session need versions of the program that understand each other. The notes of a release say whether it understands the one before, and the program says so when it does not. To change to a newer version, stop the session; the new version then goes on with it.
- There is room for sixteen people and agents in a session.
- Values with KNX Data Secure can be lost when two computers with different clocks send them to the same device. Each program numbers its telegrams by its own clock, and a device drops one that has a lower number than the last. A program goes on from the highest number that it has heard. So most of its values arrive when the other one rests between two of them, and none while that one sends without a pause. The program says that they were sent. When a clock was ahead, this can go on after the session, until the right time has reached it. So keep the clocks of both computers right.
- An owner is known by the name that this person has in the session. Two people with the same name count as one.
- The session believes a program that says whether a person or an agent uses it. It cannot check that, as all of them run as the same user. So the levels hold for our program for agents, and are no lock against a program that lies.
- An agent that came without an invitation and was taken over has no owner again after its program was started anew. An invited one keeps its owner.
- A project that an agent has made has no file before somebody saves it.
- When somebody was away for a very long time, the steps that they have missed may not be there any more. They are told so, and keep their copy.
- When a project gets its first password while somebody is away, they are not told the password. They hear that there is one now, keep their copy, and come into the session again with the password.
- Over `ssh` the program was tried between Linux and Windows in both directions, and from Linux to macOS. From macOS to another computer it was not tried yet.
- The connection to the bus lives in the session, not in the window: there is one for everyone, and two people cannot work with one device at the same time. Loading, unloading, comparing and resetting is for one at a time in the whole session, also when it is another device: the others are told who does it. That ends when the work is done, or when the one who does it is gone. Everyone who may change the project can write to the bus, unless someone has turned on **Listen only**, which then holds for all. See [bus.md](bus.md).
