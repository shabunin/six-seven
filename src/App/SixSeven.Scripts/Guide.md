# Scripts for KNX projects

Modern JavaScript, from top to bottom. Nothing needs await. There are no files, no network and no timers.

- `project` leads to everything. `project.device("1.1.5")` gives the thing or stops with a message, `findDevice` gives null instead, and `ensureAddress("1/0/1", "Kitchen", "1.001")` makes it when it is not there. So a script with `ensure…` can run again without harm.
- Things have properties to read and to set: `device.name = "Dimmer"`. A value that does not fit is an error. Their `id` stays the same.
- Lists are arrays. Keep a list that you need again.
- `return` gives the result, `log`, `warn` and `table` write into the log, `save("name.csv", text)` makes a file for the user.
- When a script stops with an error, also with `fail("why")`, all of its changes are taken back.
- `selection` is what the user has selected.
- `project.addTodo("…")` leaves a note for something that a person has to decide.
- `project.addProduct("order number")` brings a product of the catalog into the project, then `line.addDevice("order number")` makes a device.

```js
let n = 1;
for (const room of ["Kitchen", "Hall"]) {
  const light = project.ensureSpace(`House/Ground floor/${room}`).addFunction(`${room} light`, "switchable light");
  light.link(project.ensureAddress(`1/0/${n}`, `${room} light, switch`, "1.001"));
  light.link(project.ensureAddress(`1/1/${n++}`, `${room} light, state`, "1.011"));
}
```

```js
const device = project.device("1.1.1");
device.objects[0].link("1/0/1");
device.set("Channels", "two");
table(project.addresses.filter(a => !a.isLinked).map(a => ({ address: a.address, name: a.name })));
return device.parameters.filter(p => !p.isDefault).map(p => `${p.name}: ${p.text}`);
```

A script to keep has a header. The types are string, number, boolean, file (the text of a file) or `{"a"|"b"}`, and a default makes a parameter optional. Saved scripts can use each other with `export` and `import { … } from "its-name"`.

```js
/**
 * @name Devices of a line
 * Lists the devices of a line.
 * @param {string} line="1.1" - The line
 * @param {boolean} [short] - Only the addresses
 */
return project.line(params.line).devices.map(d => params.short ? d.address : `${d}`);
```
