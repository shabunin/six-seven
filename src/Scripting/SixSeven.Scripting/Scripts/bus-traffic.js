/**
 * @name Bus: who talks how much
 * Listens for a while and counts: which devices send most, to which group addresses, and which questions nobody answers.
 * @param {number} seconds=60 - How long to listen
 */

const heard = bus.listen(params.seconds);
if (heard.length === 0) return "Nothing was heard.";

const count = (all, key) => Object.entries(all.reduce((sum, t) => ({ ...sum, [key(t)]: (sum[key(t)] ?? 0) + 1 }), {})).sort((a, b) => b[1] - a[1]).slice(0, 15);
log("Devices that send most:");
table(count(heard, t => `${t.device ?? t.source}`).map(([device, telegrams]) => ({ device, telegrams })));
log("Group addresses with most telegrams:");
table(count(heard.filter(t => t.kind !== "other"), t => `${t.address ?? t.destination}`).map(([address, telegrams]) => ({ address, telegrams })));

const answered = new Set(heard.filter(t => t.kind === "answer").map(t => t.destination));
for (const address of new Set(heard.filter(t => t.kind === "read").map(t => t.destination)))
  if (!answered.has(address)) warn(`Nobody has answered to a question for ${address}.`);
return `${heard.length} telegrams, ${(heard.length / params.seconds).toFixed(1)} each second.`;
