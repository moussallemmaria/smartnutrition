// FR-024 / FR-041. Pure shaping for food photo analysis screens.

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
  };
}

function pickAnalysis(raw) {
  return {
    analysisId: raw?.analysisId ?? '',
    mediaId: raw?.mediaId ?? '',
    createdAt: raw?.createdAt ?? null,
    status: raw?.status ?? 'PendingConfirmation',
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
      return "You've used the Free plan's food photo analyses. Premium removes the Free limit.";
    }
    return `${left} Free food photo analysis${left === 1 ? '' : 'es'} left on your plan.`;
  }
  return 'Free food photo analysis is limited by your plan.';
}

function canAnalyze(access) {
  return Boolean(access?.canAnalyze);
}

function subscriptionPrompt(access) {
  if (access?.canAnalyze) return null;
  return {
    title: 'Premium feature',
    body:
      access?.message ||
      "You've used the Free plan's food photo analysis allowance. More analyses need Premium. Premium can't be bought in the app yet.",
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
  subscriptionPrompt,
  formatMacro,
};
