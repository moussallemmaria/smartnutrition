// FR-006 body assessment: provider mode, consent wording and result display.
// Pure helpers so the screen logic can be tested without React Native.

// The consent wording version below. The server accepts consent only for its current version
// (Assessments/BodyAssessmentConsent.cs), so change both together whenever consentCopy changes.
const CONSENT_VERSION = 'fr006-consent-v3';

const DEFAULT_COUNTRY = 'the United States';

const SIMULATED = Object.freeze({ external: false, displayName: null, country: null, known: true });

function text(value) {
  return value && String(value).trim() ? String(value).trim() : null;
}

// Unknown (not loaded yet / failed) is treated as external, so the consent step is never skipped
// by mistake; the server refuses to send photos without consent anyway.
function normalizeProvider(body) {
  if (!body) return { external: true, displayName: 'the AI provider', country: DEFAULT_COUNTRY, known: false };
  const mode = body.mode ?? body.Mode;
  const required = body.externalAiConsentRequired ?? body.ExternalAiConsentRequired;
  if (mode === 'Simulated' && required !== true) return SIMULATED;
  return {
    external: true,
    displayName: text(body.providerDisplayName ?? body.ProviderDisplayName) ?? 'the AI provider',
    country: text(body.providerCountry ?? body.ProviderCountry) ?? DEFAULT_COUNTRY,
    known: true,
  };
}

// Consent wording version fr006-consent-v3.
function consentCopy(displayName, country) {
  const who = text(displayName) ?? 'the AI provider';
  const where = text(country) ?? DEFAULT_COUNTRY;
  return {
    version: CONSENT_VERSION,
    title: `Send your photos to ${who} for AI analysis?`,
    points: [
      `Your Front, Side and Back photos for this assessment will be sent to ${who}, an external AI provider based in ${where}, to produce an estimate. This means your photos are transferred outside your country and processed by ${who}.`,
      `SmartNutrition sends store: false, asking ${who} not to store the response as application state. However, this does not guarantee zero retention. Under ${who}’s standard API policy, inputs, including photos, may be retained in abuse-monitoring logs for up to 30 days by default. Longer retention may apply in limited circumstances, such as legal requirements or safety investigations. Images flagged by safety systems may be retained for manual review.`,
      'The result is an approximate AI estimate. It can be inaccurate, and it is not a medical, clinical or laboratory measurement or a diagnosis.',
      'Your choice to keep or delete the photos in SmartNutrition is not affected.',
      'If you choose Don’t send, nothing is sent.',
    ],
    agree: `I agree, send my photos to ${who}`,
    decline: 'Don’t send',
  };
}

function analyzeButtonTitle(provider, busy) {
  if (busy) return provider?.external ? 'Analyzing…' : 'Working…';
  return provider?.external ? 'Get AI estimate' : 'Run simulated demonstration';
}

// NFR-003: shown in place of the button while the analysis runs.
function analyzingText(provider) {
  return provider?.external ? 'Analyzing your photos…' : 'Running the simulated demonstration…';
}

function formatRange(low, high) {
  if (typeof low !== 'number' || typeof high !== 'number' || !Number.isFinite(low) || !Number.isFinite(high)) return null;
  return `${Math.round(low)}–${Math.round(high)}%`;
}

// analysis: the analyze response, or a stored assessment ({ estimateSummary, isSimulated }).
function describeAnalysis(analysis) {
  if (!analysis) return null;
  const summary = analysis.estimateSummary ?? analysis.EstimateSummary ?? '';
  const isSimulated = (analysis.isSimulated ?? analysis.IsSimulated) === true
    || /SIMULATED/i.test(summary);
  if (isSimulated) {
    return { kind: 'simulated', heading: 'Simulated demonstration result', summary, estimate: null };
  }

  const raw = analysis.estimate ?? analysis.Estimate ?? null;
  if (!raw) {
    // A stored AI estimate reloaded later: only the saved summary text is available.
    return { kind: 'ai', heading: 'AI estimate (not a medical measurement)', summary, estimate: null };
  }

  const list = (value) => (Array.isArray(value) ? value.filter((item) => typeof item === 'string' && item.trim()) : []);
  const quality = Array.isArray(raw.imageQuality ?? raw.ImageQuality) ? (raw.imageQuality ?? raw.ImageQuality) : [];
  return {
    kind: 'ai',
    heading: 'AI estimate (not a medical measurement)',
    summary,
    estimate: {
      bodyFat: formatRange(raw.bodyFatPercentLow ?? raw.BodyFatPercentLow, raw.bodyFatPercentHigh ?? raw.BodyFatPercentHigh),
      confidence: (raw.confidence ?? raw.Confidence) === 'medium' ? 'Medium' : 'Low',
      notes: raw.bodyCompositionNotes ?? raw.BodyCompositionNotes ?? null,
      characteristics: list(raw.visibleCharacteristics ?? raw.VisibleCharacteristics),
      limitations: list(raw.limitations ?? raw.Limitations),
      unusableViews: quality
        .filter((item) => (item.usable ?? item.Usable) === false)
        .map((item) => {
          const view = item.view ?? item.View;
          const issue = item.issue ?? item.Issue;
          return issue ? `${view}: ${issue}` : view;
        }),
    },
  };
}

module.exports = {
  CONSENT_VERSION,
  normalizeProvider,
  consentCopy,
  analyzeButtonTitle,
  analyzingText,
  formatRange,
  describeAnalysis,
};
