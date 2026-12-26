// NFR-011 load test. Only for an API on this computer with a throwaway local database.
// Env: LOAD_KEY (signing key of that API). node load.mjs <base url> <seconds per step> <users at the same time, e.g. 10,25,50> [generate]
import crypto from 'node:crypto';
const [base, seconds, steps, mode] = process.argv.slice(2);
if (!/^http:\/\/127\.0\.0\.1:\d+$/.test(base)) throw new Error('Only an API on this computer (http://127.0.0.1:port).');
const id = (t) => crypto.createHash('md5').update(t).digest('hex').replace(/^(.{8})(.{4})(.{4})(.{4})(.{12})$/, '$1-$2-$3-$4-$5');
const b64 = (o) => Buffer.from(JSON.stringify(o)).toString('base64url');
const token = (who) => {
  const now = Math.floor(Date.now() / 1000);
  const body = `${b64({ alg: 'HS256', typ: 'JWT' })}.${b64({ iss: 'https://loadtest.invalid/auth/v1', aud: 'authenticated', role: 'authenticated', sub: id(who), email: `${who}@example.test`, iat: now - 5, exp: now + 3600 })}`;
  return `${body}.${crypto.createHmac('sha256', process.env.LOAD_KEY).update(body).digest('base64url')}`;
};
const sleep = (ms) => new Promise((r) => setTimeout(r, ms));
const pick = (list) => list[Math.floor(Math.random() * list.length)];
let results = [];
async function call(auth, name, path, method = 'GET', body) {
  const start = performance.now();
  let status = 0; let data = null; let detail = '';
  try {
    const r = await fetch(base + path, { method, headers: { authorization: `Bearer ${auth}`, ...(body ? { 'content-type': 'application/json' } : {}) }, body: body && JSON.stringify(body), signal: AbortSignal.timeout(30000) });
    status = r.status; const text = await r.text();
    try { data = JSON.parse(text); } catch { /* not JSON */ }
    if (status >= 400) detail = data?.code || data?.title || text.slice(0, 80);
  } catch (e) { detail = e.name; }
  results.push({ name, ms: performance.now() - start, status, detail, page: null });
  return data;
}
const today = new Date(Date.now() + 2 * 3600e3).toISOString().slice(0, 10); // Beirut
async function user(n, until) {
  const auth = token(`u${n}`);
  await sleep(Math.random() * 5000);
  while (Date.now() < until) {
    const start = performance.now();
    const [, , plan] = await Promise.all([
      call(auth, 'Home: summary', '/api/sync'), call(auth, 'Home: readiness', '/api/account/nutrition-assessments/readiness'),
      call(auth, 'Home: meal plan', '/api/account/meal-plans/current'), call(auth, 'Home: planning review', '/api/account/planning-review'),
      call(auth, 'Home: Premium', '/api/account/subscription'),
    ]);
    results.push({ name: 'Home page (all 5)', ms: performance.now() - start, status: 200, page: true });
    const day = plan?.days?.find((d) => (d.planDate ?? d.date) === today);
    for (let step = 0; step < 3 && Date.now() < until; step++) {
      await sleep(3000 + Math.random() * 4000);
      const r = Math.random();
      if (r < 0.2 && day) {
        const glass = pick(day.water.intakes ?? day.water);
        await call(auth, 'Save: glass of water', `/api/account/meal-plans/days/${day.planDayId}/water/${glass.scheduledWaterId}/status`, 'PUT', { status: pick(['Completed', 'Planned']) });
      } else if (r < 0.4 && day) {
        const slot = pick(day.slots);
        await call(auth, 'Save: choose a meal', `/api/account/meal-plans/slots/${slot.slotId}/selection`, 'PUT', { mealId: pick(slot.options).mealId });
      } else if (r < 0.5) await call(auth, 'Save: workout', '/api/account/workouts', 'POST', { workoutType: 'Cardio', workoutDate: today });
      else if (r < 0.65) await call(auth, 'Progress', '/api/account/progress-analytics?days=30');
      else if (r < 0.75) await call(auth, 'Activity', '/api/account/activity-tracking?days=7');
      else if (r < 0.9) await call(auth, 'Dietitians', '/api/account/dietitian-directory');
      else await call(auth, 'My appointments', '/api/account/appointments');
    }
    await sleep(3000 + Math.random() * 4000);
  }
}
async function dietitian(n, until) {
  const auth = token(`d${n}`);
  await sleep(Math.random() * 5000);
  while (Date.now() < until) {
    await call(auth, 'Dietitian: appointments', '/api/account/dietitian/appointments');
    await sleep(3000 + Math.random() * 4000);
    await call(auth, 'Dietitian: clients', '/api/account/clients');
    await sleep(3000 + Math.random() * 4000);
    await call(auth, 'Dietitian: times', '/api/account/availability');
    await sleep(3000 + Math.random() * 4000);
  }
}
const at = (list, p) => list.length ? list[Math.min(list.length - 1, Math.ceil(list.length * p) - 1)] : 0;
function report(title, took) {
  const calls = results.filter((r) => !r.page);
  const bad = calls.filter((r) => r.status === 0 || r.status >= 400);
  const all = calls.map((r) => r.ms).sort((a, b) => a - b);
  console.log(`\n## ${title}: ${calls.length} requests, ${(calls.length / took).toFixed(1)}/s, median ${at(all, 0.5).toFixed(0)} ms, p95 ${at(all, 0.95).toFixed(0)} ms, within 2 s ${(100 * all.filter((m) => m <= 2000).length / all.length).toFixed(1)}%, failed ${bad.length}`);
  for (const name of [...new Set(results.map((r) => r.name))].sort()) {
    const list = results.filter((r) => r.name === name).map((r) => r.ms).sort((a, b) => a - b);
    console.log(`${name.padEnd(26)} n=${String(list.length).padStart(4)}  median ${at(list, 0.5).toFixed(0).padStart(6)}  p95 ${at(list, 0.95).toFixed(0).padStart(6)}`);
  }
  const why = {}; for (const b of bad) { const k = `${b.name}: ${b.status} ${b.detail}`; why[k] = (why[k] ?? 0) + 1; }
  if (bad.length) console.log('Failed:', JSON.stringify(why, null, 1));
}
let next = 1;
for (const size of steps.split(',').map(Number)) {
  results = [];
  const start = Date.now();
  if (mode === 'generate') { // new meal plans for users without one, all started at the same moment
    const first = 801 + next - 1; next += size;
    await Promise.all(Array.from({ length: size }, async (_, i) => {
      const auth = token(`u${first + i}`);
      await call(auth, 'Create an assessment', '/api/account/nutrition-assessments', 'POST', {});
      await call(auth, 'Create a meal plan', '/api/account/meal-plans', 'POST', { days: 7 });
    }));
  } else {
    const until = start + Number(seconds) * 1000; const staff = Math.max(1, Math.round(size * 0.05));
    await Promise.all([
      ...Array.from({ length: size - staff }, (_, i) => user(((next + i - 1) % 800) + 1, until)),
      ...Array.from({ length: staff }, (_, i) => dietitian((i % 50) + 1, until))]);
    next += size;
  }
  report(`${size} at the same time`, (Date.now() - start) / 1000);
}
