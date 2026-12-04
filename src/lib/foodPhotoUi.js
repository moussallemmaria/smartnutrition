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

function describeConfirmState(analysis, busy) {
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
        'One or more foods have no valid portion in grams. Analyze again for a clearer estimate. Editing portions is not available yet.',
    };
  }
  if (!canConfirm(analysis)) {
    return { title: 'Nothing to confirm', disabled: true };
  }
  return { title: 'Confirm into daily log', disabled: false };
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
  hasValidConfirmableQuantities,
  describeConfirmState,
  subscriptionPrompt,
  formatMacro,
};
