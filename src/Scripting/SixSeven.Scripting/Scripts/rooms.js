/**
 * @name Rooms with lights and blinds
 * Makes rooms, and for each light and blind in them the group addresses with their types and a function.
 * What is there already stays as it is, so it can run again when there is one more room.
 *
 * @param {string} floor="House/Ground floor" - Where the rooms are
 * @param {text} rooms="Kitchen\nLiving room\nBedroom" - The rooms, one on each line
 * @param {number} lights=2 - Lights in each room
 * @param {number} blinds=1 - Blinds in each room
 */

const kinds = [
  {
    what: "light", count: params.lights, main: 1, group: "Lights", type: "switchable light",
    parts: [
      { middle: 0, group: "Switch", dpt: "1.001", role: "SwitchOnOff" },
      { middle: 1, group: "Status", dpt: "1.001", role: "InfoOnOff" },
    ],
  },
  {
    what: "blind", count: params.blinds, main: 2, group: "Blinds", type: "sun protection",
    parts: [
      { middle: 0, group: "Up and down", dpt: "1.008", role: "MoveUpDown" },
      { middle: 1, group: "Stop", dpt: "1.007", role: "StopStepUpDown" },
      { middle: 2, group: "Position", dpt: "5.001", role: "CurrentAbsolutePositionBlindsPercentage" },
    ],
  },
];

// Projects from ETS 4 and the first ETS 5 have functions without types and roles.
const hasTypes = project.functionTypes.length > 0;

for (const name of params.rooms.split("\n").map(r => r.trim()).filter(Boolean)) {
  const room = project.ensureSpace(`${params.floor}/${name}`);
  for (const kind of kinds) {
    for (let n = 1; n <= kind.count; n++) {
      const title = `${name} ${kind.what}${kind.count > 1 ? ` ${n}` : ""}`;
      if (room.functions.some(f => f.name === title)) continue;

      project.ensureGroup(`${kind.main}`, kind.group);
      const made = hasTypes ? room.addFunction(title, kind.type) : room.addFunction(title);
      for (const part of kind.parts) {
        const group = project.ensureGroup(`${kind.main}/${part.middle}`, part.group);
        const address = group.add(null, title, part.dpt);
        if (hasTypes) made.link(address, part.role); else made.link(address);
      }
    }
  }
}

log(`${project.addresses.length} group addresses in the project.`);
