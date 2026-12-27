/**
 * @name Project report
 * Writes the lines, devices and open points of the project to a Markdown file.
 */

const lines = [`# ${project.name}`, ""];
const add = (title, rows, columns) => {
  lines.push(`## ${title} (${rows.length})`, "");
  if (rows.length > 0) {
    lines.push(`| ${columns.join(" | ")} |`, `|${columns.map(() => "---").join("|")}|`);
    for (const r of rows) lines.push(`| ${r.map(c => String(c ?? "").replaceAll("|", "\\|").replaceAll("\n", " ")).join(" | ")} |`);
  }
  lines.push("");
};

const { devices, addresses } = project;
add("Lines", project.lines.map(l => [l.address, l.name, l.devices.length]), ["Line", "Name", "Devices"]);
add("Devices", devices.map(d => [d.address, d.name, d.product, d.manufacturer, d.space?.path]), ["Address", "Name", "Product", "Manufacturer", "Room"]);
add("Devices without a room", devices.filter(d => !d.space).map(d => [d.address, d.name || d.product]), ["Address", "Name"]);
add("Devices not loaded", devices.filter(d => !d.isProgramLoaded || !d.areParametersLoaded || !d.areGroupsLoaded).map(d => [d.address, d.name || d.product]), ["Address", "Name"]);
add("Unlinked group addresses", addresses.filter(a => !a.isLinked).map(a => [a.address, a.name]), ["Address", "Name"]);
add("Group addresses without a data type", addresses.filter(a => !a.dpt).map(a => [a.address, a.name]), ["Address", "Name"]);

save(`${project.name}.md`, lines.join("\n"));
return `${devices.length} devices, ${addresses.length} group addresses`;
