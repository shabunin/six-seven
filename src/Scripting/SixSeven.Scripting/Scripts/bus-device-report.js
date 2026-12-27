/**
 * @name Bus: device diagnostics
 * Reads the state of each device on a line and lists the problems: errors, application program not running, tables not
 * loaded, programming mode on. Read-only.
 * @param {string} line="1.1" - Line
 */

const rows = [], troubles = [];
for (const device of project.line(params.line).devices.filter(d => d.address)) {
  let facts = null;
  // One that does not answer must not end the whole report.
  try { facts = bus.info(device).facts; } catch (e) { troubles.push(`${device}: ${e.message}`); }
  rows.push({ address: device.address, device: device.name || device.product, responds: facts != null, serial: facts?.["Serial number"], program: facts?.["Application program"], state: facts?.["Application state"], errors: facts?.["Errors"] });
  if (!facts) continue;
  if (facts["Errors"] && facts["Errors"] !== "None") troubles.push(`Errors of ${device}: ${facts["Errors"]}`);
  if (facts["Application state"] && facts["Application state"] !== "Running") troubles.push(`Application state of ${device}: ${facts["Application state"]}`);
  if (facts["Programming mode"] === "On") troubles.push(`Programming mode of ${device}: On`);
  for (const name of ["Address table", "Association table", "Group object table"])
    if (facts[name] && facts[name] !== "Loaded") troubles.push(`${name} of ${device}: ${facts[name]}`);
}
table(rows);
save("devices on the bus.csv", csv.stringify(rows));
troubles.forEach(t => warn(t));
return troubles.length === 0 ? "No problems found." : `Problems found: ${troubles.length}.`;
