/**
 * @name Bus: health of the devices
 * Reads from each device what it tells of itself, and shows what needs attention: errors, a stopped program,
 * tables that are not loaded, a programming button that was left on. It only asks, and changes nothing.
 * @param {string} line="1.1" - The line
 */

const rows = [], troubles = [];
for (const device of project.line(params.line).devices.filter(d => d.address)) {
  let facts = null;
  // One that does not answer must not end the whole report.
  try { facts = bus.info(device).facts; } catch (e) { troubles.push(`${device}: ${e.message}`); }
  rows.push({ address: device.address, device: device.name || device.product, answers: facts != null, serial: facts?.["Serial number"], program: facts?.["Application program"], state: facts?.["Application state"], errors: facts?.["Errors"] });
  if (!facts) continue;
  if (facts["Errors"] && facts["Errors"] !== "None") troubles.push(`${device} reports errors: ${facts["Errors"]}`);
  if (facts["Application state"] && facts["Application state"] !== "Running") troubles.push(`The program of ${device} does not run: ${facts["Application state"]}`);
  if (facts["Programming mode"] === "On") troubles.push(`The programming mode of ${device} is on.`);
  for (const name of ["Address table", "Association table", "Group object table"])
    if (facts[name] && facts[name] !== "Loaded") troubles.push(`${name} of ${device}: ${facts[name]}`);
}
table(rows);
save("devices on the bus.csv", csv.stringify(rows));
troubles.forEach(t => warn(t));
return troubles.length === 0 ? "All devices are well." : `${troubles.length} things need attention.`;
