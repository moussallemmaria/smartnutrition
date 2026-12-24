const test = require('node:test');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const {
  pickClientList,
  pickClientDetail,
  pickAssignableList,
  pickAssignmentAction,
  describeClientListState,
  describeClientDetailState,
  sectionEmptyLabel,
  clientDisplayName,
} = require('./dietitianClientUi');

const repoRoot = path.resolve(__dirname, '../..');

test('pick list maps assigned clients and never invents email', () => {
  const { items } = pickClientList({
    items: [
      {
        clientId: 'aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa',
        displayName: 'Maya Client',
        assignmentStatus: 'Active',
        assignedAt: '2026-12-01T10:00:00Z',
        goal: 'Maintain',
        activityLevel: 'Moderate',
      },
      {
        ClientId: 'bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbbb',
        Goal: 'Cut',
        AssignmentStatus: 'Active',
        AssignedAt: '2026-12-02T10:00:00Z',
      },
    ],
  });
  assert.equal(items.length, 2);
  assert.equal(items[0].displayName, 'Maya Client');
  assert.equal(items[0].goal, 'Maintain');
  assert.equal(items[1].displayName, 'Client · Cut');
  assert.equal(Object.prototype.hasOwnProperty.call(items[0], 'email'), false);
});

test('pick detail maps nested sections and empty arrays', () => {
  const detail = pickClientDetail({
    overview: {
      clientId: 'aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa',
      displayName: 'Maya Client',
      assignmentStatus: 'Active',
      assignedAt: '2026-12-01T10:00:00Z',
      allergies: ['Peanuts'],
      dietaryPreferences: ['Vegetarian'],
      cuisines: [],
    },
    assessments: [
      {
        assessmentId: 'cccccccc-cccc-cccc-cccc-cccccccccccc',
        assessedAt: '2026-12-03T10:00:00Z',
        calorieTarget: 1800,
        proteinTargetG: 120,
        carbTargetG: 180,
        fatTargetG: 60,
        waterTargetMl: 2500,
      },
    ],
    plans: [],
    appointments: [
      {
        appointmentId: 'dddddddd-dddd-dddd-dddd-dddddddddddd',
        startsAt: '2026-12-10T10:00:00Z',
        endsAt: '2026-12-10T11:00:00Z',
        mode: 'Online',
        status: 'Booked',
      },
    ],
    progress: [
      {
        progressId: 'eeeeeeee-eeee-eeee-eeee-eeeeeeeeeeee',
        recordedOn: '2026-12-05',
        weightKg: 69.5,
        notes: 'Check-in',
      },
    ],
  });
  assert.equal(detail.overview.displayName, 'Maya Client');
  assert.equal(detail.assessments.length, 1);
  assert.equal(detail.plans.length, 0);
  assert.equal(detail.appointments[0].mode, 'Online');
  assert.equal(detail.progress[0].weightKg, 69.5);
});

test('list state covers loading empty error forbidden and ready', () => {
  assert.equal(describeClientListState({ loading: true }).kind, 'loading');
  assert.equal(
    describeClientListState({ forbidden: { title: 'Dietitian only' } }).kind,
    'forbidden',
  );
  assert.equal(describeClientListState({ error: { title: 'Nope' } }).kind, 'error');
  assert.equal(describeClientListState({ items: [] }).kind, 'empty');
  assert.match(describeClientListState({ items: [], query: 'maya' }).title, /search/i);
  assert.equal(
    describeClientListState({
      items: [{ clientId: '1', displayName: 'A' }],
    }).kind,
    'ready',
  );
});

test('detail state covers loading empty sections and inaccessible clients', () => {
  assert.equal(describeClientDetailState({ loading: true }).kind, 'loading');
  assert.equal(
    describeClientDetailState({ notFound: { title: 'Missing' } }).kind,
    'notFound',
  );
  assert.equal(
    describeClientDetailState({
      detail: {
        overview: { clientId: '1', displayName: 'A' },
        assessments: [],
        plans: [],
        appointments: [],
        progress: [],
      },
    }).kind,
    'ready',
  );
  assert.match(sectionEmptyLabel('plans'), /meal plans/i);
  assert.match(sectionEmptyLabel('appointments'), /appointments/i);
  assert.equal(clientDisplayName({}), 'Assigned client');
});

test('assignable and assignment action picks stay privacy-safe', () => {
  const { items } = pickAssignableList({
    items: [
      {
        clientId: 'aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa',
        displayName: 'Eligible',
        latestCareAt: '2026-12-10T10:00:00Z',
        latestCareStatus: 'Booked',
      },
    ],
  });
  assert.equal(items[0].displayName, 'Eligible');
  assert.equal(Object.prototype.hasOwnProperty.call(items[0], 'email'), false);
  const action = pickAssignmentAction({
    clientId: 'aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa',
    displayName: 'Ended Client',
    assignmentStatus: 'Ended',
    assignedAt: '2026-12-01T10:00:00Z',
  });
  assert.equal(action.assignmentStatus, 'Ended');
  assert.match(sectionEmptyLabel('assignable'), /Booked or Completed/i);
});

test('clients API and screens are wired for FR-061', () => {
  const api = fs.readFileSync(path.join(repoRoot, 'src/api/dietitianClients.js'), 'utf8');
  const listScreen = fs.readFileSync(path.join(repoRoot, 'src/app/clients/index.js'), 'utf8');
  const detailScreen = fs.readFileSync(path.join(repoRoot, 'src/app/clients/[clientId].js'), 'utf8');
  const profile = fs.readFileSync(path.join(repoRoot, 'src/app/profile/index.js'), 'utf8');
  const home = fs.readFileSync(path.join(repoRoot, 'src/app/home.js'), 'utf8');
  const sql = fs.readFileSync(
    path.join(repoRoot, 'Scripts/ProposedAssignedClientPublicNames.sql'),
    'utf8',
  );
  assert.match(api, /\/api\/account\/clients/);
  assert.match(api, /listDietitianClients/);
  assert.match(api, /getDietitianClient/);
  assert.match(api, /createClientAssignment/);
  assert.match(api, /endClientAssignment/);
  assert.match(listScreen, /listDietitianClients/);
  assert.match(listScreen, /listAssignableClients/);
  assert.match(listScreen, /Add to my clients/);
  assert.match(detailScreen, /getDietitianClient/);
  assert.match(detailScreen, /End assignment/);
  assert.match(profile, /\/clients/);
  assert.match(profile, /My clients/);
  assert.match(home, /listDietitianClients/);
  assert.match(home, /status: 'dietitian'/);
  // 2026-12-23: the dietitian Home moved to components/DietitianHome.js, and My clients,
  // My appointments, My availability and Profile became dietitian bottom-bar tabs (lib/bottomNav.js).
  assert.match(home, /return <DietitianHome /);
  const { DIETITIAN_NAV_TABS } = require('./bottomNav');
  const hrefs = DIETITIAN_NAV_TABS.map((tab) => tab.href);
  for (const href of ['/clients', '/availability', '/profile']) {
    assert.ok(hrefs.includes(href), href);
  }
  assert.equal(/router\.replace\(\s*['"]\/clients['"]\s*\)/.test(home), false);
  assert.match(sql, /list_care_relationship_client_public_names/);
  assert.match(sql, /SECURITY DEFINER/);
  assert.equal(/["']Email["']/i.test(sql), false);
  assert.equal(/users\."Email"/i.test(sql), false);
});
