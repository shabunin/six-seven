# What to try on real devices with an agent

The tools for agents were tested on virtual devices only. This list is for a person with a test installation: an interface and one or two devices that nobody needs. Do not begin in a house where people live.

Open the project, choose **Invite an AI agent…** in the menu **Session**, and give the agent the level **Project and bus**: see [sessions.md](sessions.md#what-an-agent-may-do). Then the window asks before each value, each download, each restart and each change of the connection. Read each question before you press **Allow**. Keep the file from `SixSeven/journal` of that day.

| | What to do | What should come |
|---|---|---|
| 1 | `connection` with `find`, then with `connect` | The interface is found, the window asks, and the own address is right |
| 2 | `ask_devices` with `scan` for the line of the device | The device is there, others are not made up |
| 3 | `ask_devices` with `groups` | The same as in the window |
| 4 | `change_devices` with `try`, without a task | It answers, the task is right, nothing is written, and the window does not ask |
| 5 | `change_devices` for a device without an address | The question names the device and what it gets. After **Allow** the button is asked for, then all is loaded |
| 6 | `ask_devices` with `compare` | No difference |
| 7 | Change one parameter, `try`, then load it | `partial`, and it takes less time than all |
| 8 | Change a link, `try`, then load it | The new address works |
| 9 | `job` with `stop: "now"` in the middle of a download, then `try` again | The project knows that the device is not whole, and the next download repairs it |
| 10 | Load two devices, and stop with `stop: "soon"` during the first | The first one is loaded to its end, the second is not begun |
| 11 | Load two devices, and set the bus to **nothing** in the menu of the agent during the first | The same. The agent is told that it may not use the bus any more |
| 12 | Pull the bus cable in the middle of a download | It fails with a clear text, and the others are not begun |
| 13 | Begin a download in the window, and one as an agent | The second is refused, and is told who works |
| 14 | `unload`, then `all` | The device works again |
| 15 | `restart` | It starts again |
| 16 | `master_reset`, only for a device that may lose everything. The project has to know its serial number, which came with the download | Its address and program are gone. This was never tried on any real device |
| 17 | Two devices on two lines, with a coupler to load | The coupler is first |
| 18 | A download with the answer **Do Not Allow** and a reason, and once more with **Allow** | The first time nothing is written, and the agent tells you the reason |
| 19 | A download with the answer **Allow All Downloads**, then a second one, then `restart` and `unload` | The second download begins without a question. The other two ask |
| 20 | A script with `bus.write`, for two group addresses | The question shows both with their values. After **Allow** just these two are sent |
| 21 | The level **Full**, and a device whose address another one has too | No question, and the download is refused all the same |

Never tried on real devices, whoever loads them: see the table in [loading.md](loading.md#which-devices). `change_devices` names these cases in its warnings, and the window asks before such a download. Whoever has tried one takes it out there and in `UntriedLoading.cs`.
