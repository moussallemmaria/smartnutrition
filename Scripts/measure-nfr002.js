// NFR-002: measures how long signed-in GET requests take against an API that is ALREADY running,
// either on this computer or at the project's own Azure address (HOSTED below). Any other address is refused.
//
// Read-only: it sends GET requests only, and only to the paths listed below. Endpoints whose GET can save something
// are left out on purpose (see Docs/implementation/performance-nfr002.md, section 5). It starts nothing.
// The API it calls reads the isolated Supabase project, so running it with --run needs the project owner's approval.
//
//   node Scripts/measure-nfr002.js --group user            prints the plan and contacts nothing
//   node Scripts/measure-nfr002.js --group user --run      measures (about one minute)
//
// Groups: user, user2, dietitian, clinic. Options: --calls 20, --workers 6, --base http://127.0.0.1:5237, --hosted (the Azure address)
// The access token of a demo account comes from the environment variable NFR002_ACCESS_TOKEN. It is never printed.
// The token must have been issued by the isolated project; any other token is refused.
const ISOLATED = 'oyfkgluxjnflnppkijyb';
const HOSTED = 'https://smartnutrition-api-awavahggefg7aaag.indiasouthcentral-01.azurewebsites.net';
const LIMIT_MS = 2000;
const TIMEOUT_MS = 15000;
const MAX_RUN_MS = 100000;

const GROUPS = {
  user: [
    '/api/account/payments?offset=0&limit=20',
    '/api/profile',
    '/api/account/nutrition-assessments/latest',
    '/api/account/grocery-lists/current',
    '/api/account/progress-analytics',
    '/api/account/activity-tracking?days=7',
    '/api/account/appointments',
    '/api/account/dietitians',
  ],
  user2: [
    '/api/account/favorites',
    '/api/account/workouts?days=30',
    '/api/account/weekly-nutrition-reports',
    '/api/account/water-reminders',
    '/api/account/notification-preferences',
    '/api/account/subscription',
    '/api/account/dietitian-directory',
    '/api/account/appointments/bookable',
  ],
  dietitian: [
    '/api/account/payments?offset=0&limit=20',
    '/api/account/dietitian/appointments',
    '/api/account/clients',
    '/api/account/availability',
    '/api/account/consultation-price',
  ],
  clinic: [
    '/api/account/payments?offset=0&limit=20',
    '/api/clinic-admin/clinics',
    '/api/clinic-admin/clinics/{clinic}',
    '/api/clinic-admin/clinics/{clinic}/statistics',
    '/api/clinic-admin/clinics/{clinic}/appointments',
    '/api/clinic-admin/clinics/{clinic}/dietitians',
    '/api/clinic-admin/clinics/{clinic}/availability',
  ],
};

function stop(message) {
  console.error(message);
  process.exit(2);
}

function options(argv) {
  const read = (name, fallback) => {
    const at = argv.indexOf(`--${name}`);
    return at < 0 ? fallback : argv[at + 1];
  };
  const result = {
    run: argv.includes('--run'),
    group: read('group', 'user'),
    calls: Number(read('calls', 20)),
    workers: Number(read('workers', 6)),
    base: argv.includes('--hosted') ? HOSTED : String(read('base', 'http://127.0.0.1:5237')).replace(/\/+$/, ''),
  };
  if (!Object.hasOwn(GROUPS, result.group)) stop(`Unknown group. Use one of: ${Object.keys(GROUPS).join(', ')}.`);
  if (!Number.isInteger(result.calls) || result.calls < 1 || result.calls > 60) stop('--calls must be 1 to 60.');
  if (!Number.isInteger(result.workers) || result.workers < 1 || result.workers > 6) stop('--workers must be 1 to 6.');
  if (result.base !== HOSTED && !/^http:\/\/(127\.0\.0\.1|localhost):\d+$/.test(result.base)) stop('--base must be an http address on this computer. Use --hosted for Azure.');
  return result;
}

/** The token names the project that issued it. Anything but the isolated project is refused before any request. */
function checkToken(token) {
  let issuer = '';
  try {
    issuer = new URL(JSON.parse(Buffer.from(token.split('.')[1], 'base64url').toString('utf8')).iss).hostname;
  } catch {
    stop('NFR002_ACCESS_TOKEN is missing or is not an access token. Nothing was sent.');
  }
  if (issuer !== `${ISOLATED}.supabase.co`) stop('The token was not issued by the isolated project. Nothing was sent.');
}

async function get(base, path, token) {
  const started = performance.now();
  try {
    const response = await fetch(base + path, {
      headers: { Authorization: `Bearer ${token}`, Accept: 'application/json' },
      redirect: 'error',
      signal: AbortSignal.timeout(TIMEOUT_MS),
    });
    const body = await response.text();
    return { status: response.status, ms: performance.now() - started, body };
  } catch {
    return { status: 0, ms: performance.now() - started, body: '' };
  }
}

// 404 is a normal answer here (for example "no plan yet").
const answered = (item) => item.status === 200 || item.status === 404;
const rank = (sorted, share) => sorted[Math.max(0, Math.ceil(sorted.length * share) - 1)];
const pad = (value, width) => String(value).padStart(width);
const ms = (value) => (value === undefined ? '-' : Math.round(value));

async function main() {
  const { run, group, calls, workers, base } = options(process.argv.slice(2));
  const templates = GROUPS[group];
  console.log(`NFR-002 group "${group}": GET only, ${templates.length} endpoints x ${calls} calls, ${workers} at a time, ${base}`);
  if (!run) {
    for (const path of templates) console.log(`  GET ${path}`);
    console.log('Plan only. Nothing was contacted. Add --run after the owner approves.');
    return;
  }

  const token = process.env.NFR002_ACCESS_TOKEN || '';
  checkToken(token);
  let paths = templates;
  if (templates.some((path) => path.includes('{clinic}'))) {
    const list = await get(base, '/api/clinic-admin/clinics', token);
    const id = /"clinicId"\s*:\s*"([0-9a-f-]{36})"/i.exec(list.body)?.[1];
    if (list.status !== 200 || !id) stop(`No clinic was found for this account (HTTP ${list.status}).`);
    paths = templates.map((path) => path.replace('{clinic}', id));
  }

  // The first call of each endpoint also pays for start-up work, so it is shown apart from the others.
  const first = await Promise.all(paths.map((path) => get(base, path, token)));
  // An endpoint that fails its first call is named and left out; if none answers, nothing more is sent.
  const usable = first.map(answered);
  templates.forEach((path, index) => {
    if (!usable[index]) console.log(`Not measured: ${path}, first call HTTP ${first[index].status} (0 means no answer).`);
  });
  if (!usable.includes(true)) stop('Stopped: no endpoint answered. Check the API, token and role.');

  const queue = [];
  for (let round = 0; round < calls; round += 1) paths.forEach((_, index) => usable[index] && queue.push(index));
  const results = paths.map(() => []);
  const started = performance.now();
  await Promise.all(Array.from({ length: workers }, async () => {
    while (queue.length && performance.now() - started < MAX_RUN_MS) {
      const index = queue.shift();
      results[index].push(await get(base, paths[index], token));
    }
  }));

  console.log(`${pad('first', 7)}${pad('median', 8)}${pad('p95', 8)}${pad('max', 8)}${pad('> 2 s', 8)}${pad('errors', 8)}  endpoint (ms)`);
  let slow = 0;
  let total = 0;
  templates.forEach((path, index) => {
    if (!usable[index]) return;
    const times = results[index].map((item) => item.ms).sort((a, b) => a - b);
    const errors = results[index].filter((item) => !answered(item)).length;
    const over = results[index].filter((item) => item.ms > LIMIT_MS || !answered(item)).length;
    slow += over;
    total += times.length;
    console.log(`${pad(ms(first[index].ms), 7)}${pad(ms(rank(times, 0.5)), 8)}${pad(ms(rank(times, 0.95)), 8)}${pad(ms(times.at(-1)), 8)}`
      + `${pad(`${over}/${times.length}`, 8)}${pad(errors, 8)}  ${path} (HTTP ${first[index].status})`);
  });
  const share = total ? (100 * (total - slow)) / total : 0;
  console.log(`Within 2 s: ${total - slow}/${total} (${share.toFixed(1)}%). Target: at least 95%. Errors count as slow.`);
  if (queue.length) console.log(`Time limit reached: ${queue.length} planned calls were not made. Treat the result as incomplete.`);
  console.log(`Finished in ${Math.round((performance.now() - started) / 1000)} s.`);
}

main();
