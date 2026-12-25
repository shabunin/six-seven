/**
 * @name Group addresses from a table
 * Reads a CSV file with the columns address, name, type and description. New addresses are made, and those that are there
 * get what the table says. A column that is missing, or a cell that is empty, changes nothing.
 * @param {file} table - The CSV file
 */

const rows = csv.parse(params.table);
if (rows.length === 0 || !rows[0].address) fail("The table needs a column \"address\" in its first line.");

for (const row of rows) {
  const address = project.ensureAddress(row.address, row.name, row.type || null);
  if (row.name) address.name = row.name;
  if (row.type) address.dpt = row.type;
  if (row.description) address.description = row.description;
}
return `${rows.length} lines read`;
