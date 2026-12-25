# In the panel of an app

Each thing has a line: its number, what it is, its name and value, and in brackets what is special about it. Lines with "-" can only be read. After actions only what has changed is told.

- `press 12`, `double 12` (pressed twice), `menu 12` (the right button of the mouse; press a line of the menu after that)
- `set 13 = value`: a field, a choice, on or off, a slider, a date as 2026-12-24
- `open 12`, `close 12`: a branch, or the choices of a box. `close "Title"`: a window
- `drag 5 to 9`, `key Enter`, `key Ctrl+A`, `key Down 3`
- `wait 10`, `wait for "text"`, `wait until "text" is gone`, with a number of seconds after it when it may take longer than 2 minutes
- `ask <what>`: the user does that part in the app, and you go on when they say it is done. For passwords, for terms of a maker, and for what you cannot read
- `select 1.1.5`: for an app that works with what is selected in the project
- `leave`: closes the app. Do that when you are done

A name in quotes can stand for a number: `press "Search"`. `31/Name` is what stands in row 31 under Name. A number stays the same as long as the thing is there.
What an app changes in the project counts as your step. What it does with a device cannot be taken back.
