const { test } = require('node:test');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const {
  CONSENT_VERSION,
  normalizeProvider,
  consentCopy,
  analyzeButtonTitle,
  formatRange,
  describeAnalysis,
} = require('./bodyAssessmentAiUi.js');

test('provider mode: simulated only when the server says so; unknown asks for consent', () => {
  assert.deepEqual(normalizeProvider({ mode: 'Simulated', externalAiConsentRequired: false }), {
    external: false,
    displayName: null,
    country: null,
    known: true,
  });
  const external = normalizeProvider({ mode: 'External', externalAiConsentRequired: true, providerDisplayName: 'OpenAI' });
  assert.equal(external.external, true);
  assert.equal(external.displayName, 'OpenAI');
  assert.equal(external.country, 'the United States');
  assert.equal(normalizeProvider({ mode: 'External', providerDisplayName: 'X', providerCountry: 'Ireland' }).country, 'Ireland');
  assert.equal(normalizeProvider(null).country, 'the United States');
  // Not loaded or failed: never skip consent by mistake.
  assert.equal(normalizeProvider(null).external, true);
  // A "Simulated" label that still demands consent is treated as external.
  assert.equal(normalizeProvider({ mode: 'Simulated', externalAiConsentRequired: true }).external, true);
});

test('consent wording v3: provider, US processing, transfer, retention limits, inaccuracy and declining', () => {
  assert.equal(CONSENT_VERSION, 'fr006-consent-v3');
  const copy = consentCopy('OpenAI', 'the United States');
  assert.equal(copy.version, 'fr006-consent-v3');
  assert.equal(copy.title, 'Send your photos to OpenAI for AI analysis?');
  const text = copy.points.join(' ');
  assert.match(text, /sent to OpenAI, an external AI provider based in the United States/);
  assert.match(text, /transferred outside your country and processed by OpenAI/);
  assert.match(text, /SmartNutrition sends store: false, asking OpenAI not to store the response as application state\./);
  assert.match(text, /However, this does not guarantee zero retention\./);
  assert.match(text, /inputs, including photos, may be retained in abuse-monitoring logs for up to 30 days by default\./);
  assert.match(text, /Longer retention may apply in limited circumstances, such as legal requirements or safety investigations\./);
  assert.match(text, /Images flagged by safety systems may be retained for manual review\./);
  // 30 days is the default, not presented as an absolute maximum.
  assert.doesNotMatch(text, /for a limited time, up to 30 days|at most 30 days|no longer than 30 days/i);
  assert.match(text, /approximate AI estimate/);
  assert.match(text, /can be inaccurate/);
  assert.match(text, /not a medical, clinical or laboratory measurement or a diagnosis/);
  assert.match(text, /keep or delete the photos in SmartNutrition is not affected/);
  assert.match(text, /If you choose Don’t send, nothing is sent/);
  assert.equal(copy.agree, 'I agree, send my photos to OpenAI');
  assert.equal(copy.decline, 'Don’t send');
  // Never claims zero retention or that nothing is stored.
  assert.doesNotMatch(text, /not stored|never stored|zero retention is guaranteed/i);

  const generic = consentCopy(null, null);
  assert.match(generic.points[0], /the AI provider, an external AI provider based in the United States/);
  assert.match(consentCopy('Acme AI', 'Ireland').points[0], /based in Ireland/);
});

test('the consent version matches the server constant', () => {
  const server = fs.readFileSync(path.join(__dirname, '../../Assessments/BodyAssessmentConsent.cs'), 'utf8');
  const match = server.match(/CurrentVersion = "([^"]+)"/);
  assert.ok(match);
  assert.equal(match[1], CONSENT_VERSION);
});

test('button wording distinguishes the AI estimate from the simulated demo', () => {
  assert.equal(analyzeButtonTitle({ external: true }, false), 'Get AI estimate');
  assert.equal(analyzeButtonTitle({ external: false }, false), 'Run simulated demonstration');
  assert.equal(analyzeButtonTitle({ external: true }, true), 'Analyzing…');
});

test('a real AI result is shown as a qualified estimate with its limitations', () => {
  const view = describeAnalysis({
    estimateSummary: 'AI ESTIMATE — not a medical or laboratory measurement.',
    isSimulated: false,
    estimate: {
      bodyFatPercentLow: 18,
      bodyFatPercentHigh: 24,
      bodyCompositionNotes: 'Moderate muscle definition.',
      visibleCharacteristics: ['Upright posture'],
      confidence: 'medium',
      limitations: ['AI visual estimate from photographs only.'],
      imageQuality: [
        { view: 'Front', usable: true, issue: null },
        { view: 'Back', usable: false, issue: 'too dark' },
      ],
    },
  });
  assert.equal(view.kind, 'ai');
  assert.equal(view.heading, 'AI estimate (not a medical measurement)');
  assert.equal(view.estimate.bodyFat, '18–24%');
  assert.equal(view.estimate.confidence, 'Medium');
  assert.deepEqual(view.estimate.unusableViews, ['Back: too dark']);
  assert.deepEqual(view.estimate.limitations, ['AI visual estimate from photographs only.']);
});

test('no number is shown when the server did not support one', () => {
  const view = describeAnalysis({
    estimateSummary: 'AI ESTIMATE',
    isSimulated: false,
    estimate: { bodyFatPercentLow: null, bodyFatPercentHigh: null, confidence: 'high', visibleCharacteristics: [], limitations: [] },
  });
  assert.equal(view.estimate.bodyFat, null);
  // Anything other than "medium" is shown as Low; the screen never shows "High".
  assert.equal(view.estimate.confidence, 'Low');
  assert.equal(formatRange(20, undefined), null);
  assert.equal(formatRange(Number.NaN, 20), null);
});

test('simulated and reloaded results keep their own labels', () => {
  const simulated = describeAnalysis({ estimateSummary: 'SIMULATED DEMONSTRATION — not a genuine AI body assessment.', isSimulated: true });
  assert.equal(simulated.kind, 'simulated');
  assert.equal(simulated.heading, 'Simulated demonstration result');
  assert.equal(simulated.estimate, null);

  // A stored simulated row without the flag is still recognised from its text.
  assert.equal(describeAnalysis({ estimateSummary: 'SIMULATED DEMONSTRATION — x' }).kind, 'simulated');

  const reloaded = describeAnalysis({ estimateSummary: 'AI ESTIMATE — not a medical or laboratory measurement.\nEstimated body fat: 18–24%', isSimulated: false });
  assert.equal(reloaded.kind, 'ai');
  assert.equal(reloaded.estimate, null);
  assert.match(reloaded.summary, /18–24%/);
  assert.equal(describeAnalysis(null), null);
});

test('the screen sends photos only from the consent step, and the client never retries the analysis', () => {
  const read = (rel) => fs.readFileSync(path.join(__dirname, rel), 'utf8');
  const api = read('../api/bodyAssessment.js');
  // Consent and its wording version are sent together; without consent no version is sent.
  assert.match(api, /consented && consentVersion\s*\? \{ externalAiConsent: true, consentVersion: String\(consentVersion\) \}\s*: \{ externalAiConsent: consented \}/);
  assert.match(api, /retry: false/);
  assert.match(api, /timeoutMs: 120000/);
  assert.match(api, /status === 409[\s\S]*consentRequired: true/);
  assert.match(api, /\/api\/account\/body-assessments\/provider/);

  const screen = read('../app/assessment/index.js');
  // The main button never passes consent.
  assert.match(screen, /onPress=\{\(\) => onAnalyze\(false\)\}/);
  // Only the consent panel's agree button passes consent = true.
  assert.match(screen, /onAgree=\{\(\) => onAnalyze\(true\)\}/);
  assert.equal((screen.match(/onAnalyze\(true\)/g) || []).length, 1);
  assert.match(screen, /if \(provider\.external && consent !== true\) \{[\s\S]*?setConsentOpen\(true\);[\s\S]*?return;/);
  assert.match(screen, /externalAiConsent: consent === true/);
  assert.match(screen, /consentVersion: consent === true \? CONSENT_VERSION : null/);
  assert.match(screen, /consentCopy\(provider\.displayName, provider\.country\)/);
  // Declining only closes the panel.
  assert.match(screen, /onDecline=\{\(\) => setConsentOpen\(false\)\}/);
});
