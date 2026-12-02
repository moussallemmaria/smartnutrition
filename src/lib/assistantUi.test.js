const test = require('node:test');
const assert = require('node:assert/strict');
const {
  pickAccess,
  pickAskResult,
  pickConversationSummaries,
  chooseConversationToOpen,
  describeAccess,
  canSend,
  subscriptionPrompt,
} = require('./assistantUi');

test('access defaults safely', () => {
  const access = pickAccess(null);
  assert.equal(access.canAsk, false);
  assert.equal(access.providerConfigured, false);
  assert.equal(canSend(access), false);
});

test('premium unlimited access reads clearly', () => {
  const access = pickAccess({
    planCode: 'Premium',
    isPremium: true,
    canAsk: true,
    isUnlimited: true,
    usedCount: 12,
    providerConfigured: true,
  });
  assert.match(describeAccess(access), /Premium/);
  assert.equal(canSend(access), true);
  assert.equal(subscriptionPrompt(access), null);
});

test('free exhausted allowance shows a Premium prompt', () => {
  const access = pickAccess({
    planCode: 'Free',
    canAsk: false,
    isUnlimited: false,
    usageLimit: 2,
    usedCount: 2,
    remaining: 0,
    message: 'Limit reached',
  });
  assert.equal(canSend(access), false);
  assert.match(describeAccess(access), /this month/);
  assert.match(subscriptionPrompt(access).body, /Limit reached|Premium/);
});

test('free remaining usage uses monthly wording', () => {
  const access = pickAccess({
    planCode: 'Free',
    canAsk: true,
    usageLimit: 5,
    usedCount: 2,
    remaining: 3,
  });
  assert.equal(describeAccess(access), '3 of 5 questions remaining this month');
});

test('ask result maps live provider flag without inventing text', () => {
  const result = pickAskResult({
    conversationId: 'c1',
    userMessage: { messageId: 'u1', sender: 'User', outcome: 'Answered', body: 'How much protein?' },
    assistantMessage: {
      messageId: 'a1',
      sender: 'Assistant',
      outcome: 'Answered',
      body: 'Protein needs vary.',
    },
    access: { canAsk: true, isUnlimited: true, planCode: 'Premium' },
    providerIsLive: true,
  });
  assert.equal(result.providerIsLive, true);
  assert.equal(result.assistantMessage.body, 'Protein needs vary.');
});

test('reopen prefers the newest conversation that already has messages', () => {
  const summaries = pickConversationSummaries([
    { conversationId: 'empty-new', messageCount: 0, createdAt: '2026-11-15T18:00:00Z' },
    { conversationId: 'with-refusal', messageCount: 2, createdAt: '2026-11-15T17:00:00Z', preview: 'Write code' },
    { conversationId: 'older', messageCount: 4, createdAt: '2026-11-15T16:00:00Z' },
  ]);
  assert.equal(chooseConversationToOpen(summaries).conversationId, 'with-refusal');
});

test('reopen with only empty threads reuses the newest empty one', () => {
  const summaries = pickConversationSummaries([
    { conversationId: 'empty-a', messageCount: 0 },
    { conversationId: 'empty-b', messageCount: 0 },
  ]);
  assert.equal(chooseConversationToOpen(summaries).conversationId, 'empty-a');
});

test('reopen with no summaries creates a new conversation', () => {
  assert.equal(chooseConversationToOpen([]), null);
  assert.equal(chooseConversationToOpen(null), null);
});
