// What an agent sees first of a project. It must stay short in a big one.
const out = [];
const section = (title, all, most, show) => {
  if (all.length === 0) return;
  out.push("", title, ...all.slice(0, most).map(x => `  ${show(x)}`));
  if (all.length > most) out.push(`  … and ${all.length - most} more`);
};
const named = x => x.name ? `${x.address} ${x.name}` : `${x.address}`;
const count = (n, one) => `${n} ${one}${n === 1 ? "" : one.endsWith("s") ? "es" : "s"}`;

const { devices, addresses, allSpaces, lines, groups, spaces, installations } = project;
out.push(`${project.name}: ${count(devices.length, "device")}, ${count(addresses.length, "group address")}, ${count(allSpaces.length, "space")}. Group addresses are written ${{ twoLevel: "as 1/234", threeLevel: "as 1/2/3", free: "as one number" }[project.groupAddressStyle]}.`);
if (project.functionTypes.length === 0) out.push("It is from an older ETS: functions of rooms have no types and no roles here.");
if (project.comment) out.push(`Comment: ${project.comment.slice(0, 500)}`);
if (installations.length > 1) out.push(`It has ${installations.length} installations: ${installations.join(", ")}. This is about ${project.installation}; set project.installation for another one.`);

section("Lines:", lines, 40, l => `${named(l)} (${l.medium}): ${count(l.devices.length, "device")}`);

const products = new Map();
for (const d of devices) {
  const key = `${d.product} (${d.manufacturer})`;
  products.set(key, [...products.get(key) ?? [], d.address ?? "without address"]);
}
section("Devices by product:", [...products].sort((a, b) => b[1].length - a[1].length), 40, ([product, all]) => `${all.length} × ${product}: ${all.slice(0, 6).join(", ")}${all.length > 6 ? ", …" : ""}`);

section("Groups:", groups.flatMap(g => [g, ...g.groups]), 60, g => `${g.parent ? "  " : ""}${named(g)}: ${count((g.parent ? g.addresses : g.allAddresses).length, "address")}`);

const tree = (space, depth) => [`${"  ".repeat(depth)}${space.name} (${space.type}${space.devices.length ? `, ${count(space.devices.length, "device")}` : ""}${space.functions.length ? `, ${count(space.functions.length, "function")}` : ""})`, ...space.spaces.flatMap(s => tree(s, depth + 1))];
section("Spaces:", spaces.flatMap(s => tree(s, 0)), 60, s => s);

const open = [
  [devices.filter(d => !d.address), "have no address yet", "device"],
  [devices.filter(d => !d.space), "are in no room", "device"],
  [devices.filter(d => d.needsDownload), "are not loaded with what is planned", "device"],
  [addresses.filter(a => !a.isLinked), "are linked to nothing", "group address"],
  [addresses.filter(a => !a.dpt), "have no datapoint type", "group address"],
  [project.todos, "are written down as open", "note"],
].filter(([all]) => all.length > 0);
section("What looks unfinished:", open, 10, ([all, what, kind]) => `${count(all.length, kind)} ${what}`);
return out.join("\n");
