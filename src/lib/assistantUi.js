const { PREMIUM_UPGRADE_ACTION, withCurrentPremiumWording } = require('./premiumSubscriptionUi');

// FR-023 / FR-058 / FR-059. Pure shaping for the AI nutrition assistant screens.

function pickAccess(raw) {
  if (!raw) {
    return {
      planCode: 'Free',
      isPremium: false,
      canAsk: false,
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
    canAsk: raw.canAsk === true,
    isUnlimited: raw.isUnlimited === true,
    usageLimit: raw.usageLimit ?? null,
    usedCount: Number.isFinite(raw.usedCount) ? raw.usedCount : 0,
    remaining: raw.remaining ?? null,
    providerConfigured: raw.providerConfigured === true,
    message: raw.message ?? null,
  };
}

function pickMessage(raw) {
  return {
    messageId: raw?.messageId ?? '',
    sender: raw?.sender === 'Assistant' ? 'Assistant' : 'User',
    outcome: raw?.outcome === 'Refused' ? 'Refused' : 'Answered',
    body: raw?.body ?? '',
    createdAt: raw?.createdAt ?? null,
  };
}

function pickConversation(raw) {
  return {
    conversationId: raw?.conversationId ?? '',
    createdAt: raw?.createdAt ?? null,
    messages: Array.isArray(raw?.messages) ? raw.messages.map(pickMessage) : [],
    access: pickAccess(raw?.access),
  };
}

function pickConversationSummary(raw) {
  return {
    conversationId: raw?.conversationId ?? '',
    createdAt: raw?.createdAt ?? null,
    messageCount: Number.isFinite(raw?.messageCount) ? raw.messageCount : 0,
    preview: raw?.preview ?? null,
  };
}

function pickConversationSummaries(raw) {
  if (!Array.isArray(raw)) return [];
  return raw.map(pickConversationSummary);
}

/**
 * Prefer the newest thread that already has messages (so reopen shows history).
 * Fall back to the newest empty thread, otherwise null → create a new one.
 * Summaries must be newest-first (API order).
 */
function chooseConversationToOpen(summaries) {
  if (!Array.isArray(summaries) || summaries.length === 0) return null;
  const withMessages = summaries.find((item) => item.messageCount > 0);
  return withMessages ?? summaries[0] ?? null;
}

function pickAskResult(raw) {
  return {
    conversationId: raw?.conversationId ?? '',
    userMessage: pickMessage(raw?.userMessage),
    assistantMessage: pickMessage(raw?.assistantMessage),
    access: pickAccess(raw?.access),
    providerIsLive: raw?.providerIsLive === true,
  };
}

function describeAccess(access) {
  if (!access) return 'Checking your plan…';
  if (access.isUnlimited) return 'Premium: ask as many nutrition questions as you need.';
  if (access.usageLimit != null) {
    const left = access.remaining ?? Math.max(0, access.usageLimit - access.usedCount);
    if (left <= 0) {
      return "You've used this month's Free AI nutrition assistant allowance. Premium removes the Free monthly limit.";
    }
    return `${left} of ${access.usageLimit} questions remaining this month`;
  }
  return 'Free AI nutrition assistant access is limited by your plan.';
}

// FR-023: the monthly allowance as the server reports it (null while unknown, so nothing misleading shows).
function usageLabel(access) {
  if (!access) return null;
  if (access.isUnlimited) return 'Premium · unlimited questions';
  if (access.usageLimit == null) return null;
  const limit = access.usageLimit;
  const left = Math.max(0, access.remaining ?? limit - (access.usedCount ?? 0));
  const used = Math.min(limit, Math.max(0, access.usedCount ?? limit - left));
  return left <= 0
    ? `${used}/${limit} questions used this month · limit reached`
    : `${used}/${limit} questions used this month · ${left} left`;
}

function canSend(access) {
  return Boolean(access?.canAsk);
}

function subscriptionPrompt(access) {
  if (access?.canAsk) return null;
  return {
    title: 'Premium feature',
    body:
      withCurrentPremiumWording(access?.message) ||
      "You've used this month's Free AI nutrition assistant allowance. More questions need Premium.",
    premiumAction: PREMIUM_UPGRADE_ACTION,
  };
}

/** FR-083: a 402 from the server, worded for today and with the Get Premium link. Still a refusal. */
function limitReachedNotice(result) {
  return {
    ...result,
    title: withCurrentPremiumWording(result?.title) || "You've used this month's Free AI nutrition assistant allowance. More questions need Premium.",
    premiumAction: PREMIUM_UPGRADE_ACTION,
  };
}

/** FR-023 side menu: past chats newest first, titled by their preview, with the open one marked. */
function historyEntries(summaries, currentId) {
  if (!Array.isArray(summaries)) return [];
  return summaries
    .filter((item) => item?.conversationId)
    .map((item) => {
      const count = Number.isFinite(item.messageCount) ? item.messageCount : 0;
      const preview = typeof item.preview === 'string' ? item.preview.trim() : '';
      return {
        conversationId: item.conversationId,
        title: preview || (count > 0 ? 'Earlier chat' : 'New chat'),
        meta: count === 0 ? 'No messages yet' : `${count} message${count === 1 ? '' : 's'}`,
        current: item.conversationId === currentId,
      };
    });
}

module.exports = {
  historyEntries,
  limitReachedNotice,
  pickAccess,
  pickMessage,
  pickConversation,
  pickConversationSummary,
  pickConversationSummaries,
  chooseConversationToOpen,
  pickAskResult,
  describeAccess,
  usageLabel,
  canSend,
  subscriptionPrompt,
};
