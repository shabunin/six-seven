/**
 * @name Home Assistant
 * Writes the lights, blinds and sensors of the project to a configuration file for the KNX integration of Home Assistant.
 * Lights and blinds are taken from the functions of the rooms, sensors from the data types of the group addresses.
 */

const quote = text => JSON.stringify(text);
const entity = (name, fields) => [`    - name: ${quote(name)}`, ...Object.entries(fields).filter(([, a]) => a).map(([k, a]) => `      ${k}: ${quote(a)}`)];
const byRole = f => Object.fromEntries(f.roles.map(r => [r.role, r.address.address]));

const lights = [], covers = [], sensors = [];
for (const room of project.allSpaces) {
  for (const f of room.functions) {
    const at = byRole(f);
    if (at.SwitchOnOff) lights.push(...entity(f.name, { address: at.SwitchOnOff, state_address: at.InfoOnOff, brightness_address: at.DimmingValue, brightness_state_address: at.InfoDimmingValue }));
    if (at.MoveUpDown) covers.push(...entity(f.name, { move_long_address: at.MoveUpDown, stop_address: at.StopStepUpDown, position_state_address: at.CurrentAbsolutePositionBlindsPercentage }));
  }
}
const measured = { "9.001": "temperature", "9.004": "illuminance", "9.007": "humidity", "9.008": "ppm", "13.010": "active_energy", "14.056": "power" };
for (const a of project.addresses.filter(a => measured[a.dpt])) sensors.push(...entity(a.name, { state_address: a.address, type: measured[a.dpt] }));

const parts = Object.entries({ light: lights, cover: covers, sensor: sensors }).filter(([, all]) => all.length > 0);
if (parts.length === 0) fail("The project has no functions for lights or blinds and no group addresses for sensors.");
save("knx.yaml", ["knx:", ...parts.flatMap(([kind, all]) => [`  ${kind}:`, ...all])].join("\n") + "\n");
return parts.map(([kind, all]) => `${all.filter(l => l.startsWith("    - ")).length} × ${kind}`).join(", ");
