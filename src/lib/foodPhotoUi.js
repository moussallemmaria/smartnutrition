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
      access?.message ||
      "You've used this month's Free food photo analysis allowance. More analyses need Premium. Premium can't be bought in the app yet.",
  };
}

function formatMacro(value, unit) {
  if (value == null || !Number.isFinite(Number(value))) return '—';
  const n = Number(value);
  return `${n % 1 ? n.toFixed(1) : n} ${unit}`;
}

module.exports = {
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
