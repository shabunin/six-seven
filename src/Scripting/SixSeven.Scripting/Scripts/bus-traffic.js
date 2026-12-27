/**
 * @name Bus: traffic statistics
 * Records telegrams and counts them by device and by group address. Lists the read requests without a response.
 * @param {number} seconds=60 - Recording time in seconds
 */

const heard = bus.listen(params.seconds);
if (heard.length === 0) return "No telegrams received.";

const count = (all, key) => Object.entries(all.reduce((sum, t) => ({ ...sum, [key(t)]: (sum[key(t)] ?? 0) + 1 }), {})).sort((a, b) => b[1] - a[1]).slice(0, 15);
log("Telegrams by device:");
table(count(heard, t => `${t.device ?? t.source}`).map(([device, telegrams]) => ({ device, telegrams })));
log("Telegrams by group address:");
table(count(heard.filter(t => t.kind !== "other"), t => `${t.address ?? t.destination}`).map(([address, telegrams]) => ({ address, telegrams })));

const answered = new Set(heard.filter(t => t.kind === "answer").map(t => t.destination));
for (const address of new Set(heard.filter(t => t.kind === "read").map(t => t.destination)))
  if (!answered.has(address)) warn(`No response to the read request for ${address}.`);
return `${heard.length} telegrams, ${(heard.length / params.seconds).toFixed(1)} per second.`;
