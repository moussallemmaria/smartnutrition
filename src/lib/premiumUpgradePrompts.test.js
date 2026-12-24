// FR-083 (proposed) regression: Free-limit prompts on the AI assistant, food photo and weekly report screens use
// current wording and open the existing Premium screen; the blocked action itself stays refused.
// Pure helpers plus source checks. No network, payment or AI call.
const test = require('node:test');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const premium = require('./premiumSubscriptionUi');
const assistant = require('./assistantUi');
const foodPhoto = require('./foodPhotoUi');

const appDir = path.join(__dirname, '..', 'app');
const read = (file) => fs.readFileSync(path.join(appDir, file), 'utf8');
const OUTDATED = /can['’]t be bought/;
const SERVER_ASSISTANT =
  "You've used this month's Free AI nutrition assistant allowance. More questions need Premium. Premium can't be bought in the app yet.";
const SERVER_PHOTO =
  "You've used this month's Free food photo analysis allowance. More analyses need Premium. Premium can't be bought in the app yet.";

test('the Get Premium action opens the existing Premium screen', () => {
  assert.deepEqual({ ...premium.PREMIUM_UPGRADE_ACTION }, { title: 'Get Premium', route: '/profile/subscription' });
  assert.equal(premium.PREMIUM_SCREEN_ROUTE, '/profile/subscription');
});

test('the outdated purchase sentence is removed; other server text is kept', () => {
  assert.equal(
    premium.withCurrentPremiumWording(SERVER_ASSISTANT),
    "You've used this month's Free AI nutrition assistant allowance. More questions need Premium.",
  );
  assert.equal(premium.withCurrentPremiumWording("Premium can’t be bought in the app yet."), null);
  assert.equal(
    premium.withCurrentPremiumWording('The AI nutrition assistant is not included on your current plan.'),
    'The AI nutrition assistant is not included on your current plan.',
  );
  assert.equal(premium.withCurrentPremiumWording(undefined), undefined);
});

test('AI assistant: at the Free monthly limit the prompt is current and offers Get Premium; asking stays blocked', () => {
  const access = { canAsk: false, usageLimit: 5, usedCount: 5, remaining: 0, message: SERVER_ASSISTANT };
  assert.equal(assistant.canSend(access), false);
  const prompt = assistant.subscriptionPrompt(access);
  assert.doesNotMatch(prompt.body, OUTDATED);
  assert.match(prompt.body, /^You've used this month's Free AI nutrition assistant allowance\. More questions need Premium\.$/);
  assert.equal(prompt.premiumAction.route, '/profile/subscription');
  assert.doesNotMatch(assistant.subscriptionPrompt({ canAsk: false }).body, OUTDATED);
  assert.equal(assistant.subscriptionPrompt({ canAsk: true }), null);

  const notice = assistant.limitReachedNotice({ ok: false, subscriptionRequired: true, kind: 'warning', title: SERVER_ASSISTANT });
  assert.equal(notice.ok, false);
  assert.equal(notice.subscriptionRequired, true);
  assert.doesNotMatch(notice.title, OUTDATED);
  assert.equal(notice.premiumAction.route, '/profile/subscription');
  assert.doesNotMatch(assistant.limitReachedNotice({ ok: false }).title, OUTDATED);
  assert.match(assistant.describeAccess(access), /Premium removes the Free monthly limit/);
});

test('food photo: at the Free monthly limit the prompt is current and offers Get Premium; analysis stays blocked', () => {
  const access = { canAnalyze: false, usageLimit: 3, usedCount: 3, remaining: 0, message: SERVER_PHOTO };
  assert.equal(foodPhoto.canAnalyze(access), false);
  const prompt = foodPhoto.subscriptionPrompt(access);
  assert.doesNotMatch(prompt.body, OUTDATED);
  assert.match(prompt.body, /^You've used this month's Free food photo analysis allowance\. More analyses need Premium\.$/);
  assert.equal(prompt.premiumAction.route, '/profile/subscription');
  assert.equal(foodPhoto.subscriptionPrompt({ canAnalyze: true }), null);

  const notice = foodPhoto.limitReachedNotice({ ok: false, subscriptionRequired: true, title: SERVER_PHOTO });
  assert.doesNotMatch(notice.title, OUTDATED);
  assert.equal(notice.premiumAction.route, '/profile/subscription');
});

test('AI assistant screen: refused questions are not sent or added, and the link only navigates', () => {
  const screen = read('assistant/index.js');
  const send = screen.slice(screen.indexOf('const send = async'), screen.indexOf('const back ='));
  // Blocked before the request when the allowance is used.
  assert.match(send, /if \(!canSend\(state\.access\)\) \{\s*setNotice\(\{ kind: 'warning', \.\.\.subscriptionPrompt\(state\.access\) \}\);\s*return;/);
  // A 402 is shown with the link and returns before any message is added.
  const failure = send.slice(send.indexOf('if (!result.ok)'), send.indexOf("setDraft('')"));
  assert.match(failure, /setNotice\(\s*result\.subscriptionRequired\s*\?\s*limitReachedNotice\(result\)\s*:\s*result\s*\);/);
  assert.match(failure, /canAsk: false, remaining: 0/);
  assert.match(failure, /return;\s*\}\s*$/);
  assert.doesNotMatch(failure, /messages:/);
  assert.match(screen, /setNotice\(\s*conversationResult\.subscriptionRequired\s*\?\s*limitReachedNotice\(conversationResult\)\s*:\s*conversationResult\s*\);/);
  assert.match(screen, /const premiumAction = notice\?\.premiumAction \?\? \(prompt && state\.blocked \? prompt\.premiumAction : null\);/);
  assert.match(screen, /onPress=\{\(\) => router\.push\(premiumAction\.route\)\}/);
  assert.doesNotMatch(screen, /premiumSubscription'|startPremiumCheckout|confirmPremiumCheckout/);
});

test('food photo screen: refused analyses are not shown, the picker stays disabled, and the link only navigates', () => {
  const screen = read('food-photo/index.js');
  assert.match(screen, /if \(!canAnalyze\(state\.access\)\) \{[\s\S]*?setNotice\(\{ kind: 'warning', \.\.\.subscriptionPrompt\(state\.access\) \}\);\s*return;/);
  const start = screen.indexOf('const result = await analyzeFoodPhoto');
  const analyze = screen.slice(start, screen.indexOf('setDrafts(draftsFromAnalysis', start));
  assert.ok(start > 0 && analyze.length > 0);
  const failure = analyze.slice(analyze.indexOf('if (!result.ok)'));
  assert.match(failure, /setNotice\(result\.subscriptionRequired \? limitReachedNotice\(result\) : result\);/);
  assert.match(failure, /canAnalyze: false, remaining: 0/);
  assert.match(screen, /disabled=\{anyBusy \|\| lockedOut\}/);
  assert.equal((screen.match(/router\.push\((prompt|notice)\.premiumAction\.route\)/g) || []).length, 2);
  assert.doesNotMatch(screen, /premiumSubscription'|startPremiumCheckout|confirmPremiumCheckout/);
});

test('weekly report: the Premium card offers Get Premium to the Premium screen, not View plan to Profile', () => {
  const screen = read('weekly-report/index.js');
  const card = screen.slice(screen.indexOf("if (view === 'premium')"));
  const premiumCard = card.slice(0, card.indexOf('</ScreenShell>'));
  assert.match(premiumCard, /<(?:PrimaryButton|PillButton) title=\{PREMIUM_UPGRADE_ACTION\.title\} onPress=\{\(\) => router\.push\(PREMIUM_UPGRADE_ACTION\.route\)\}/);
  assert.doesNotMatch(premiumCard, /View plan|router\.push\('\/profile'\)/);
  // Still locked: a 402 sets the Premium view and returns without a report.
  assert.match(screen, /if \(result\.premiumRequired\) \{\s*hasReadyRef\.current = true;\s*setState\(\{ status: 'premium', message: result \}\);\s*return;/);
  assert.doesNotMatch(screen, /startPremiumCheckout|confirmPremiumCheckout/);
});

test('no app text still says Premium cannot be bought in the app', () => {
  const offenders = [];
  const walk = (dir) => {
    for (const entry of fs.readdirSync(dir, { withFileTypes: true })) {
      const full = path.join(dir, entry.name);
      if (entry.isDirectory()) walk(full);
      else if (entry.name.endsWith('.js') && !entry.name.endsWith('.test.js')
        && /Premium can['’]t be bought in the app yet/.test(fs.readFileSync(full, 'utf8'))) {
        offenders.push(path.relative(path.join(__dirname, '..'), full));
      }
    }
  };
  walk(path.join(__dirname, '..'));
  // premiumSubscriptionUi.js holds the pattern that removes the sentence from older server texts.
  assert.deepEqual(offenders.filter((file) => !/premiumSubscriptionUi\.js$/.test(file)), []);
});
