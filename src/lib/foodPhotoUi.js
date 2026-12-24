const { PREMIUM_UPGRADE_ACTION, withCurrentPremiumWording } = require('./premiumSubscriptionUi');

// FR-024 / FR-040 / FR-041. Pure shaping for food photo analysis and confirmation screens.

function pickAccess(raw) {
  if (!raw) {
    return {
      planCode: 'Free',
      isPremium: false,
      canAnalyze: false,
      isUnlimited: false,
      usageLimit: null,
      usedCount: 0,
      remaining: null,
      providerConfigured: false,
      message: null,
    };
  }
  return {
    planCode: raw.planCode ?? 'Free',
    isPremium: raw.isPremium === true,
    canAnalyze: raw.canAnalyze === true,
    isUnlimited: raw.isUnlimited === true,
    usageLimit: raw.usageLimit ?? null,
    usedCount: Number.isFinite(raw.usedCount) ? raw.usedCount : 0,
    remaining: raw.remaining ?? null,
    providerConfigured: raw.providerConfigured === true,
    message: raw.message ?? null,
  };
}

function pickItem(raw) {
  return {
    itemId: raw?.itemId ?? '',
    description: raw?.description ?? '',
    quantityGrams: raw?.quantityGrams ?? null,
    estimatedCalories: raw?.estimatedCalories ?? null,
    proteinG: raw?.proteinG ?? null,
    carbsG: raw?.carbsG ?? null,
    fatG: raw?.fatG ?? null,
    isUserCorrected: raw?.isUserCorrected === true,
    sortOrder: Number.isFinite(raw?.sortOrder) ? raw.sortOrder : 0,
    foodLogItemId: raw?.foodLogItemId ?? null,
    nutritionSource: raw?.nutritionSource ?? null,
    nutritionNote: raw?.nutritionNote ?? null,
  };
}

function pickAnalysis(raw) {
  return {
    analysisId: raw?.analysisId ?? '',
    mediaId: raw?.mediaId ?? '',
    createdAt: raw?.createdAt ?? null,
    status: raw?.status ?? 'PendingConfirmation',
    confirmedAt: raw?.confirmedAt ?? null,
    foodLogId: raw?.foodLogId ?? null,
    previewUrl: raw?.previewUrl ?? null,
    previewExpiresAt: raw?.previewExpiresAt ?? null,
    items: Array.isArray(raw?.items) ? raw.items.map(pickItem) : [],
    access: pickAccess(raw?.access),
    providerIsLive: raw?.providerIsLive === true,
  };
}

function pickSummaries(raw) {
  if (!Array.isArray(raw)) return [];
  return raw.map((item) => ({
    analysisId: item?.analysisId ?? '',
    createdAt: item?.createdAt ?? null,
    status: item?.status ?? 'PendingConfirmation',
    itemCount: Number.isFinite(item?.itemCount) ? item.itemCount : 0,
    preview: item?.preview ?? null,
  }));
}

function describeAccess(access) {
  if (!access) return 'Checking your plan…';
  if (access.isUnlimited) return 'Premium: analyze food photos as needed.';
  if (access.usageLimit != null) {
    const left = access.remaining ?? Math.max(0, access.usageLimit - access.usedCount);
    if (left <= 0) {
      return "You've used this month's Free food photo analyses. Premium removes the Free monthly limit.";
    }
    return `${left} of ${access.usageLimit} analyses remaining this month`;
  }
  return 'Free food photo analysis is limited by your plan.';
}

function canAnalyze(access) {
  return Boolean(access?.canAnalyze);
}

function hasValidConfirmableQuantities(analysis) {
  if (!Array.isArray(analysis?.items) || analysis.items.length === 0) {
    return false;
  }
  return analysis.items.every((item) => {
    const grams = Number(item?.quantityGrams);
    return Number.isFinite(grams) && grams > 0;
  });
}

function canConfirm(analysis) {
  return (
    analysis?.status === 'PendingConfirmation' &&
    Array.isArray(analysis.items) &&
    analysis.items.length > 0 &&
    hasValidConfirmableQuantities(analysis)
  );
}

function describeConfirmState(analysis, busy, drafts) {
  if (busy) return { title: 'Adding to your daily log…', disabled: true };
  if (!analysis) return { title: 'Confirm into daily log', disabled: true };
  if (analysis.status === 'Confirmed') {
    return { title: 'Already in your daily log', disabled: true };
  }
  if (analysis.status === 'Discarded') {
    return { title: 'Discarded — cannot confirm', disabled: true };
  }
  if (
    analysis.status === 'PendingConfirmation' &&
    Array.isArray(analysis.items) &&
    analysis.items.length > 0 &&
    !hasValidConfirmableQuantities(analysis)
  ) {
    return {
      title: 'Missing portion size — cannot confirm',
      disabled: true,
      hint:
        'One or more foods have no valid portion in grams. Enter a positive portion below, then save corrections before confirming.',
    };
  }
  if (canCorrect(analysis) && drafts != null && correctionDraftsAreDirty(analysis, drafts)) {
    return {
      title: 'Save corrections before confirming',
      disabled: true,
      hint:
        'You have unsaved food or portion edits. Save corrections so nutrition and the daily log use your latest values.',
    };
  }
  if (!canConfirm(analysis)) {
    return { title: 'Nothing to confirm', disabled: true };
  }
  return { title: 'Confirm into daily log', disabled: false };
}

function canCorrect(analysis) {
  return analysis?.status === 'PendingConfirmation' && Array.isArray(analysis.items) && analysis.items.length > 0;
}

function draftsFromAnalysis(analysis) {
  if (!Array.isArray(analysis?.items)) return [];
  return analysis.items.map((item) => ({
    itemId: item.itemId,
    description: item.description ?? '',
    quantityGrams:
      item.quantityGrams == null || !Number.isFinite(Number(item.quantityGrams))
        ? ''
        : String(item.quantityGrams),
  }));
}

function validateCorrectionDrafts(drafts) {
  const errors = {};
  if (!Array.isArray(drafts) || drafts.length === 0) {
    return { ok: false, errors: { items: 'Nothing to correct.' }, payload: null };
  }
  const payload = [];
  drafts.forEach((draft, index) => {
    const description = String(draft?.description ?? '').trim();
    const rawGrams = String(draft?.quantityGrams ?? '').trim();
    const grams = Number(rawGrams);
    if (!description) {
      errors[`description-${index}`] = 'Enter a food name.';
    }
    if (!rawGrams || !Number.isFinite(grams) || grams <= 0) {
      errors[`quantity-${index}`] = 'Enter a positive portion in grams.';
    }
    if (description && Number.isFinite(grams) && grams > 0) {
      payload.push({
        itemId: draft.itemId,
        description,
        quantityGrams: grams,
      });
    }
  });
  return {
    ok: Object.keys(errors).length === 0 && payload.length === drafts.length,
    errors,
    payload,
  };
}

function canSaveCorrections(analysis, drafts, busy) {
  if (busy || !canCorrect(analysis)) return false;
  return validateCorrectionDrafts(drafts).ok;
}

function normalizeDraftText(value) {
  return String(value ?? '').trim();
}

function correctionDraftsAreDirty(analysis, drafts) {
  if (!canCorrect(analysis)) return false;
  const baseline = draftsFromAnalysis(analysis);
  if (!Array.isArray(drafts) || drafts.length !== baseline.length) return true;
  return drafts.some((draft, index) => {
    const saved = baseline[index];
    return (
      normalizeDraftText(draft?.description) !== normalizeDraftText(saved.description) ||
      normalizeDraftText(draft?.quantityGrams) !== normalizeDraftText(saved.quantityGrams)
    );
  });
}

function subscriptionPrompt(access) {
  if (access?.canAnalyze) return null;
  return {
    title: 'Premium feature',
    body:
      withCurrentPremiumWording(access?.message) ||
      "You've used this month's Free food photo analysis allowance. More analyses need Premium.",
    premiumAction: PREMIUM_UPGRADE_ACTION,
  };
}

/** FR-083: a 402 from the server, worded for today and with the Get Premium link. Still a refusal. */
function limitReachedNotice(result) {
  return {
    ...result,
    title: withCurrentPremiumWording(result?.title) || "You've used this month's Free food photo analysis allowance. More analyses need Premium.",
    premiumAction: PREMIUM_UPGRADE_ACTION,
  };
}

function formatMacro(value, unit) {
  if (value == null || !Number.isFinite(Number(value))) return '—';
  const n = Number(value);
  return `${n % 1 ? n.toFixed(1) : n} ${unit}`;
}


// ---- Food photo redesign (2026-12-08): small helpers for the three-step screen ----------

// Plan allowance as a short chip ("2 of 5 left", "Premium"), or null when unknown.
function allowanceChip(access) {
  if (!access) return null;
  if (access.isUnlimited) return 'Premium';
  if (access.usageLimit != null) {
    const left = access.remaining ?? Math.max(0, access.usageLimit - (access.usedCount ?? 0));
    return `${Math.max(0, left)} of ${access.usageLimit} left`;
  }
  return null;
}

// Total of the detected foods (missing values count as 0).
function analysisTotals(items) {
  const sum = (key) => (items ?? []).reduce((total, item) => total + (Number(item?.[key]) || 0), 0);
  return {
    calories: Math.round(sum('estimatedCalories')),
    proteinG: Math.round(sum('proteinG')),
    carbsG: Math.round(sum('carbsG')),
    fatG: Math.round(sum('fatG')),
  };
}

// Quick portion sizes around the estimated grams (never below 1 g).
function portionPresets(estimatedGrams) {
  const base = Number(estimatedGrams);
  if (!Number.isFinite(base) || base <= 0) return [];
  const size = (factor) => Math.max(1, Math.round((base * factor) / 5) * 5);
  return [
    { key: 'small', label: 'Small', grams: size(0.75) },
    { key: 'medium', label: 'Medium', grams: size(1) },
    { key: 'large', label: 'Large', grams: size(1.25) },
  ];
}

// The − / + buttons: change grams by a step, never below 1 g.
function stepGrams(value, delta) {
  const current = Number(String(value ?? '').trim());
  const start = Number.isFinite(current) && current > 0 ? current : 0;
  return String(Math.max(1, Math.round(start + delta)));
}

// Recent list chip.
function historyStatusChip(status) {
  if (status === 'Confirmed') return { label: 'Logged', tone: 'sage' };
  if (status === 'Discarded') return { label: 'Discarded', tone: 'white' };
  return { label: 'Not logged', tone: 'sand' };
}

module.exports = {
  limitReachedNotice,
  allowanceChip,
  analysisTotals,
  portionPresets,
  stepGrams,
  historyStatusChip,
  pickAccess,
  pickItem,
  pickAnalysis,
  pickSummaries,
  describeAccess,
  canAnalyze,
  canConfirm,
  canCorrect,
  canSaveCorrections,
  correctionDraftsAreDirty,
  draftsFromAnalysis,
  validateCorrectionDrafts,
  hasValidConfirmableQuantities,
  describeConfirmState,
  subscriptionPrompt,
  formatMacro,
};
