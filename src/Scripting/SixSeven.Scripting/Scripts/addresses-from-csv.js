/**
 * @name Import group addresses (CSV)
 * Reads a CSV file with the columns address, name, type and description. New group addresses are created, existing ones
 * are updated. Missing columns and empty cells are ignored.
 * @param {file} table - CSV file
 */

const rows = csv.parse(params.table);
if (rows.length === 0 || !rows[0].address) fail("The column \"address\" is missing in the first line of the table.");

for (const row of rows) {
  const address = project.ensureAddress(row.address, row.name, row.type || null);
  if (row.name) address.name = row.name;
  if (row.type) address.dpt = row.type;
  if (row.description) address.description = row.description;
}
return `${rows.length} lines read`;
