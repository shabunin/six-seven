# AI agents in apps

An agent can open an app and work in its panel, as a person does: it reads what is there, fills in fields, presses buttons and drags things. So you can ask for "Set up the DALI gateway 1.1.20", and the agent opens the app of that gateway and does it. You see each step in the window.

This works for apps that belong to a device (DCA) and for ordinary apps. The agent has to be a member of a [session](sessions.md#ai-agents), and what it may do in the app comes from [its level](sessions.md#what-an-agent-may-do).

## What you see

1. **A question.** Before an agent opens an app for the first time, you are asked. An app is a program of its maker: it can use files and the network like every other program that you start. Your yes is for this agent and this app, and the session remembers it.
2. **A panel of its own.** The app opens in your window, with the name of the agent on it: "Gateway 1.1.20: Claude Code (Anna)". When you work in that place just now, the panel opens behind, and a notice has the button **Show**. The bar above the app says what the agent does at the moment.
3. **Your own panel of the same app stays as it is.** The agent works in a second copy. Only an app that says that it can be open only once is closed in your window first, and comes back afterwards.

You can step in at any time:

- **Take Over**: you go on in the panel by yourself. The agent is told, and cannot do anything there any more.
- **Stop**, or the cross of the panel: the app is closed for the agent. What it has done stays. Its steps stand in the panel **Session**, and you can take them back there.
- **When the agent asks you to do something**, the bar says what it is. Do it in the app and press **Done**, or **Decline**.

Without that, the mouse and the keyboard do nothing in the panel: only one works there at a time.

The app runs in the window of the person who the agent belongs to. When no such window is open, the agent is told so. A terminal with `--ui console` will do as well. An agent without an owner cannot open apps.

## What it may do there

| Level | In an app |
|---|---|
| **Minimal** | The app works in the [proposal](sessions.md#proposals) of the agent, on a copy of the project. You accept it or not when the agent is done. No bus |
| **Project** | What the app changes are steps of the agent, and each one can be taken back. No bus |
| **Project and bus** | The same. You are asked once before the app works with its device |
| **Full** | The same, without questions |

- **All that the app does counts as done by the agent**: steps, undo, telegrams and messages have its name.
- **An app of a device reaches only that device.** This holds at every level. It cannot send to group addresses or to all devices either.
- **An ordinary app has no device of its own.** It may read. For each device that it works with, and for each group address that it writes to, you are asked once.
- **Nobody can see what an app writes into its device.** The question says so. Your yes is only for that address, and until the agent gives the app back.
- **An app cannot load, reset or read out devices, nor change the connection.** An agent that may do that has a tool of its own for it, with its own questions.
- **When you lower the level**, what is running in the app comes to its end. The next action is refused, and the app is closed if it may not stay open.

What an app keeps for itself in the project, such as its table of lamps, belongs to the step of the agent as well. But many apps write that without a step, and then an undo does not bring it back. The same holds when you use the app yourself.

## What stays with you

- **Passwords and keys.** A field for one is named, but the agent sees neither what is in it nor may it fill it in. This holds for every field that is called like that, whatever kind it is, and however it is read: with its page, or by itself with its number. By itself a thing has the name that it has on its page, for what stands beside it or over its column is looked at then as well.
- **The terms of a maker.** When an app begins with them, only you can agree.
- **What an app would open outside of itself**: links, programs, printing, sounds, the clipboard. While the agent has the app, all of that is kept back, and the agent is told. After **Take Over** it works as usual.
- **Files elsewhere.** When the app asks for a file, the agent gets only to the folder that its own program was started with, `--folder`. But an app can open files without asking anybody. That is what the first question is about.
- **What has no words.** A web page inside of an app, a chart, a picture without a name: the agent is told that something is there, and can ask you.

## What the agent gets to see

The agent has one tool for all of this, `use_app`. It reads the panel as text, and not as a picture:

```
- Gateway 1.1.20 in Sample
1 tab "General" (open)
2 tab "Lamps"
6 field "Name" = Gateway
7 choice "Operation" = All lamps together (All lamps together | In groups)
8 radio "Green" (on)
30 list "Lamps", 64 rows, 1 to 25 here: Number | Kind | Name | Group
31 row 0 | LED | Lamp 0 | 2 (chosen)
```

Each thing has a number, its kind, its name and its value. The number stays the same as long as the thing is there. A name comes from what a person sees: the words on the thing itself, those beside it, or its tooltip. When nobody sees a name, the one that the app has for it inside stands in round brackets. A sign without words is told as `sign E90F`. Long panels and long lists come in parts, and of a box with many choices only the number of them is told: `open` shows them.

What a person cannot see is not told: what lies under something else, or is squeezed to nothing. When only a part of something can be seen, the app gets a larger window.

One call can hold several actions. They are done one after the other until one fails.

| Action | |
|---|---|
| `press 12`, `double 12`, `menu 12` | With the left button of the mouse, twice, with the right one |
| `set 13 = value` | A field, a choice, on or off, a slider, a date |
| `open 12`, `close 12` | A branch of a tree, or the choices of a box |
| `drag 5 to 9` | From one thing to another |
| `key Enter`, `key Down 3` | A key, also more than once |
| `wait 10`, `wait for "text"`, `wait until "text" is gone` | For work that takes longer |
| `ask what the user should do` | You do that part |
| `select 1.1.20` | What is selected in the project, for an ordinary app |
| `leave` | Closes the app |

A name in quotes can stand for the number: `press "Search"`. `set "Lamp 5"/Group = 4` is the cell of a table. The name of a line stands also for the field in it, if there is only one.

After an action the agent waits until the app has come to rest: nothing changes any more, nothing is sent, and no progress bar moves. Then only what has changed is told, with what was changed in the project and how many telegrams were sent. What takes long goes on as a job. When the app is opened, the agent also waits until the panel is no longer switched off, for many apps read their data first.

Messages and windows of the app are read and answered in the same way. An app may also ask something before its panel is there. Then the agent answers that, and the panel comes after it.

## What an agent can do in each app

We have 90 apps to try, all of them apps of devices. On 25 December 2026 a program took the place of the agent in each one, with a made-up project and a virtual bus. It read every page that it found, filled in fields, made choices, pressed buttons, answered windows and dragged rows: about 3,500 actions.

- **85 apps can be used.** The tables below say how. Half of them were open in less than 2 seconds, and the slowest took 15.
- **3 do not start**: MDT GTS DCA, Modbus Configuration Tool and Sensor Calibration Tool. They stop in their own protection, and we do not touch that.
- **2 begin with the terms of their maker**: ABB AC/S Configuration App, both versions. Only you can agree to them, so nothing behind them was tried.

The virtual device does not answer like a real one. So what an app does after a search has found lamps could not be tried.

In the tables, **Project** says what changes the project, and **Device** what the app does with its device. "When it opens" means that the app writes something as soon as it is there, before anybody has done anything. "Nothing seen" means that the app could use the bus, but did not here. A line means that it cannot.

### DALI gateways

In all of them an agent can read and use every page, if nothing else is said.

| App | What there is | Project | Device | Good to know |
|---|---|---|---|---|
| Gateway KNX/DALI 64/16 advanced<br>DALI-Gateway KNX plus<br>DALI-Gateway P64 KNX<br>DALI-Gateway S KNX<br>DALI-Gateway S KNX V2<br>DALIControl e64<br>KNX/DALI gateway EK-BF1-TP-D1/D2<br>SCN-DA641P.04S<br>SCN-DALI16/32.03<br>SCN-DALI64.03 | Commissioning, scenes, effects, times, report. Some have no effects and no report | When it opens, by buttons, by dragging | Reads and writes by buttons | A lamp gets into a group only by dragging, and the agent can do that. These apps write in order to read: one report took 65 writes |
| DALI2 Gateway IC01D03DAL<br>DALI2 Gateway IC0xD01DAL<br>DALI Gateway GRDALI-TW0x-KNX<br>DALI Gateway GRDALI-TW13-KNX<br>DALI-Gateway P64 V2 KNX<br>DALIControl e64pro V2<br>DALIControl gc16 Plus<br>INTESIS-DALI Device Manager<br>SCN-DA641(2).04<br>SCN-DA641P.04S-V2 | The same, some also with input devices | By buttons, by dragging. SCN-DA641(2).04 also when it closes | Reads and writes by buttons | As above |
| Dali Gateway App 2.1.3.5 and 2.1.3.6<br>Dali gateway plug 2.0.0.0<br>Honeywell KNX DALI2 Gateway Configuration<br>KNX/DALI-2 Smart Gateway EK-BI1-TP-D1 App | Devices, groups, sensors, scenes, faults | When it opens | Reads by buttons and when it closes | The words "Loading…" lie over the panel until the gateway answers |
| KNX-DALI-2 Gateway Configuration | Devices and groups, scenes, faults, update | When it opens | Reads as soon as it opens, by buttons and when the page changes | Begins in Chinese. The agent can change the language. Needs about 12 s to open |
| Dali gateway plug 1.3.2.3 and 1.3.2.5<br>DALI Gateway Config 1.3.1.1 | One page, and a window with DALI commands | When it opens | Reads by buttons | |
| DALI Gateway Colour DCA (Gira)<br>JUNG KNX DALI-2 Gateway App | Search and assignment of lamps, test, files, a PDF report | By buttons | Reads by buttons | Needs about 8 s to open. The Help page is a web page |
| KNX DALI-2 Gateway sec. DCA (Elsner)<br>KNX DALI2 Gateway secure DCA (Hager) | The same | By buttons | Reads, writes and sends commands by buttons, reads when the page changes | As above |
| Blumotix KNX Gateway DALI-2 DCA<br>DALI-2 Gateway Color DCA (Feller)<br>KNX DALI-2 Gateway sec. DCA (Insta)<br>KNX DALI-2 Gateway sec. DCA (Stiliger) | The same, and sensors | By buttons | Reads by buttons, and goes on asking while it searches for sensors | Needs about 6 s to open. The Help page is a web page |
| KNX/DALI-2 Gateway DCA V0.1 (9A1B/9A1C) | Status, commissioning, test | When it opens | Reads and sends commands as soon as it opens, and again and again after that | Needs about 15 s to open |
| KNX/DALI-2 Gateway DCA V3.0 (9A1B/9A1C) | The same, effects and times | When it opens | Sends commands as soon as it opens, and by buttons | One explanation is a picture. Needs about 11 s to open |
| KNX-DALI-Gateways (B.E.G.) | Lamps and sensors, a scan of the bus, replacement, DALI commands, files | When it opens, by buttons | Sends telegrams by buttons | Can ask for a password |
| Blumotix DALI Gateway | Installation, scenes, single lamps | When it opens, by buttons, when it closes | Connects as soon as it opens, writes by buttons | What was not saved with **Save** goes into the project when the app is closed |
| DALIBOX Tool | Commissioning, values, emergency light | By fields and buttons, when the page changes, when it closes | Reads and writes by buttons, and writes when the page changes | |
| DLC-02-KN | Installation, groups, scenes, files | Nothing seen | Reads and writes by buttons | When its file window is cancelled, the app stands still for about a minute. Your window goes on |
| Zennio DALI Tool | Lamps, input devices, values, scenes, emergency light | Nothing seen | Writes as soon as it opens, by switches and when the page changes. Reads and writes by buttons | |

### Blinds, air conditioning and infrared

| App | What there is | Project | Device | Good to know |
|---|---|---|---|---|
| DCA KNX/SMI Becker<br>KNX SA SMI DCA (Warema) | Lists of motors, their assignment, a comparison with the device | By buttons | Nothing seen | A question of the app lies over the panel until it is answered |
| WAREMA KNX secure SMI DCA | The same, driving the motors, faults | By fields | Sends commands by buttons | Needs about 14 s to open. When the empty last row of its table of faults is chosen, the app makes a mistake of its own |
| Griesser JAX DCA | Room templates, configuration, diagnosis | When it opens, by fields | Nothing seen | Asks before it takes over from the parameters for good. Can ask for a password |
| INTESIS KNX/UNIVERSAL Configuration Tool<br>HLK/HVAC IR Gateway DCA (Gira) | The model of the air conditioner, learning, update | When it opens | Connects by a button | Calls a server of the maker when it opens. Without the network its lists of models are empty |
| Intesis Modbus device manager | Export and import of templates | When it opens | Nothing seen | Calls a server of the maker when it opens |
| Panasonic - IR Interface DCA | Infrared codes, files | Nothing seen | Reads by buttons | |
| IR Transmitter plug, two makers | Infrared codes, files | When it opens | Nothing seen | One button is in Chinese |
| ABB KNX/MP-Bus Controller Configuration App | Search for devices, reading them out | Nothing seen | Connects as soon as it opens, sends commands by buttons | |

### Touch panels and pictures

| App | What there is | Project | Device | Good to know |
|---|---|---|---|---|
| ABB DCA 2.4“ Display<br>ABB DCA IP Touch New UI<br>ABB DCA SmartTouch 10<br>BJE DCA 2.4“ Display<br>BJE DCA IP Touch New UI<br>BJE DCA SmartTouch 10 | Pages and functions of the panel, all their parameters, files | When it opens, by fields and buttons | – | Can ask for a password. After an export for a memory card the panel is grey for up to 45 s |
| ABB Touch DCA<br>BJE Touch DCA | The same | When it opens, by fields and buttons | – | As above. Asks for the mounting position when it opens. The field for the PIN is yours |
| Feller.KnxPanel7A<br>Feller.KnxPanel7B<br>JUNG KNX Smart Panel 8<br>MDT KNX VisuControl Plus DCA | Import, export and one switch | When it opens, by the switch | – | The real work is done in a program of the maker |
| KNX IQ DCA (DIVUS) | Import, export, the address of another program | When it opens | – | As above |
| MDT Operation Unit Smart | Pictures of the unit | Nothing seen | Nothing seen | The pictures themselves have no words |
| Zxx Image Downloader (Zennio) | Screensaver, icons, characters | When it opens, by switches | – | As above |

### Modbus, tables and other devices

| App | What there is | Project | Device | Good to know |
|---|---|---|---|---|
| Baos Csv Importer, both versions | A table of data points, from a CSV file and back | By a button | – | The app says itself that its change cannot be undone |
| KNXMCM BAline Studio Exchange | Import and export of CSV files | When it opens | – | |
| KNX Modbus RTU Gateway 886.1 ConfigTool<br>KNX Modbus Gateway 716 ConfigTool<br>ModbusGateway ConfigTool | Export from the project into a file, and back | Nothing seen | – | |
| WAGO KNX DCA | Modules and data types, import, export, PDF | When it opens, by fields and buttons | – | |
| UGW Configurator | Group objects and the data points of the gateway, files | When it opens, by fields | – | |
| DcaByMeKnx | Objects of the By-me system and their group addresses | When it opens, by buttons | – | Asks at the start whether it may delete what was set by hand. Some buttons are icons without a name |
| B.E.G. DCA for Detectors and Sensors | Light over the day, logic | By buttons | – | The curve of the light is a drawing |
| IPSBA03KNX DCA | Enrolling at a Salto system | When it opens | Nothing seen | Shows one sentence until the parameter for Salto is on. The file with the key comes from you |
| TbrConfigTool | A Thread network | Nothing seen | – | Three fields for passwords are yours |
| xxter synchronization tool | Serial number, cloud | By a field | – | Works with an account in a cloud |
| JUNG KNX Multistation Connect | A summary of group addresses | Nothing seen | Nothing seen | |
| Alba Gateway DCA | A web page | Nothing seen | Nothing seen | The agent sees only the frame. You do this one |

288 of the actions did not work, and the agent was told why each time. 256 of them were tries to drag something: the app did not take it there, or it was gone by then.

## How it is made

- **The app comes into the session by itself.** It has its own place there, which belongs to the agent. So its steps and its telegrams are those of the agent from the beginning, and the process of the session checks what it may do. The window only shows it.
- **It has its own copy**: of its libraries, of the project, and in a proposal of its settings too. What belongs to two copies of an app is told apart by who asks (`src/Presentation/Platform/Copies.cs`).
- **It has its own thread and its own desktop**, which we call a stage (`src/Presentation/Platform/Windows/Stage.cs`). There it has a mouse, a keyboard, a clipboard and an active window of its own, so it does not take the focus away from you. Your window shows a live picture of it. When the app hangs, your window goes on.
- **The reader** (`PanelReader.cs`) looks at the elements of WPF. It leaves out what lies under something else or cannot be seen. Controls of Windows Forms are made of the same elements here, so it reads them too.
- **The hand** (`PanelHand.cs`) works with the mouse and the keyboard of the stage, as a person does. It scrolls to a thing, gives the panel more room when something does not fit, and says so when something lies over it. Only a button that lies under a popup of the same app is pressed with the keyboard.
- The program of the agent stays a thin client: it passes the text on.

Code: `src/Apps/WorkBench.Shell/Agents` and `MainWindow.AgentApps.cs` beside it, `AgentApps.cs` and `SessionServer.Apps.cs` in `src/Core/SixSeven.Core/Sessions`, `AgentTools.Apps.cs` and `Apps.md` in `src/App/SixSeven.Scripts`.

### How it is tested

Two small apps of our own are there for it: a DCA of a made-up DALI gateway (`tests/GatewayApp`) with tabs, a table, a search on the bus, messages, a password and changes from another thread, and an ordinary app (`tests/ListApp`). An agent sets up the gateway from start to end at each level, with the real tool. Other tests take the app over, lower the level during a search, close the window, let the app hang or fail, and send a second agent to the same panel. All of that runs in the window, and the main part of it in the terminal too. The bus in the tests is a virtual one.

## What is known

- An app that fails in a thread of its own can still end the whole program. A mistake in the thread of its window is shown and told to the agent, and the app goes on.
- Each app of an agent has a copy of the project in memory. With a large project, a few of them take much memory. There can be six in a session at once.
- Many apps do not look at the project again when something was taken back. So when a step from an app is taken back, the app is opened anew before the agent goes on there.
- An app without a window, in a session in the background, is not possible.
- Values for a group address with KNX Data Secure can be lost while they wait for your answer. Their telegrams get their numbers before you are asked. When another secured telegram goes out over the same connection until you have answered, the devices take these for old ones and drop them. The app is told that they were sent. What it sends after your answer arrives.
- Some apps are slow to begin. The slowest of ours took 15 seconds. The agent waits for that.
- Names are missing when an app has none: then the agent sees only the kind of a thing, and what stands around it. In our apps this is so for 7 of 100 things that can be used.
