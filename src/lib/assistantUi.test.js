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

test('FR-023 usage label shows the server figures, limit reached, Premium and unknown', () => {
  const { usageLabel } = require('./assistantUi');
  assert.equal(usageLabel(null), null);
  assert.equal(usageLabel(pickAccess({ usageLimit: 5, usedCount: 0, remaining: 5, canAsk: true })), '0/5 questions used this month · 5 left');
  assert.equal(usageLabel(pickAccess({ usageLimit: 5, usedCount: 2, remaining: 3, canAsk: true })), '2/5 questions used this month · 3 left');
  assert.equal(usageLabel(pickAccess({ usageLimit: 5, usedCount: 5, remaining: 0, canAsk: false })), '5/5 questions used this month · limit reached');
  assert.equal(usageLabel(pickAccess({ isPremium: true, isUnlimited: true, canAsk: true })), 'Premium · unlimited questions');
  assert.equal(usageLabel(pickAccess({ canAsk: true })), null);
});

test('FR-023 asking never auto-retries, waits past the server AI timeout, and the composer clears on send', () => {
  const fs = require('node:fs');
  const path = require('node:path');
  const api = fs.readFileSync(path.join(__dirname, '../api/assistant.js'), 'utf8');
  const screen = fs.readFileSync(path.join(__dirname, '../app/assistant/index.js'), 'utf8');
  const ask = api.slice(api.indexOf('export async function askAssistant'));
  assert.match(ask, /retry: false/);
  assert.match(ask, /timeoutMs: ASK_TIMEOUT_MS/);
  assert.match(api, /const ASK_TIMEOUT_MS = 90000;/);
  assert.match(screen, /setDraft\(''\);\s+Keyboard\.dismiss\(\);/);
  assert.match(screen, /sendingRef\.current/);
  assert.match(screen, /setDraft\(\(current\) => \(current \? current : text\)\)/);
  assert.match(screen, /usageLabel\(state\.access\)/);
});

test('FR-023 screen: at the Free limit one green Get Premium button replaces the composer; below it the composer stays', () => {
  const fs = require('node:fs');
  const path = require('node:path');
  const screen = fs.readFileSync(path.join(__dirname, '../app/assistant/index.js'), 'utf8');
  // Shown only when asking is not allowed and a Premium action exists (5/5); 0-4/5 and Premium keep the composer.
  assert.match(screen, /const showLimitCta = !allowed && Boolean\(premiumAction\);/);
  const bottom = screen.slice(screen.indexOf('{showLimitCta ? ('));
  const cta = bottom.slice(0, bottom.indexOf(') : ('));
  const rest = bottom.slice(bottom.indexOf(') : ('));
  const composer = rest.slice(0, rest.indexOf('</View>'));
  assert.match(cta, /onPress=\{\(\) => router\.push\(premiumAction\.route\)\}/);
  assert.match(cta, /style=\{\(\{ pressed \}\) => \[styles\.limitCta/);
  assert.doesNotMatch(cta, /TextInput/);
  assert.match(composer, /<TextInput/);
  // Exactly one Get Premium button: the old upper PillButton is gone.
  assert.equal((screen.match(/router\.push\(premiumAction\.route\)/g) || []).length, 1);
  assert.doesNotMatch(screen, /<PillButton\s+title=\{premiumAction\.title\}/);
  // The usage indicator stays above the bottom area in both states.
  assert.ok(screen.indexOf('usageLabel(state.access) ?') < screen.indexOf('{showLimitCta ? ('));
  // App green, not black.
  const style = screen.slice(screen.indexOf('limitCta: {'), screen.indexOf('limitCtaText:'));
  assert.match(style, /backgroundColor: ui\.sageInk/);
  assert.doesNotMatch(style, /#000|black|ui\.ink\b/);
});

test('FR-023 access: 4/5 can ask, 5/5 cannot, Premium can', () => {
  assert.equal(canSend({ canAsk: true, usedCount: 4, remaining: 1, limit: 5 }), true);
  assert.equal(canSend({ canAsk: false, usedCount: 5, remaining: 0, limit: 5 }), false);
  assert.ok(subscriptionPrompt({ canAsk: false }).premiumAction.route);
  assert.equal(subscriptionPrompt({ canAsk: true }), null);
  assert.equal(canSend({ canAsk: true, isPremium: true }), true);
});

test('FR-023 side menu: history entries reuse the conversation summaries and mark the open chat', () => {
  const { historyEntries } = require('./assistantUi');
  const entries = historyEntries(
    [
      { conversationId: 'b', messageCount: 4, preview: ' Protein snacks? ' },
      { conversationId: 'a', messageCount: 0, preview: null },
      { conversationId: '', messageCount: 2 },
    ],
    'b',
  );
  assert.deepEqual(entries, [
    { conversationId: 'b', title: 'Protein snacks?', meta: '4 messages', current: true },
    { conversationId: 'a', title: 'New chat', meta: 'No messages yet', current: false },
  ]);
  assert.deepEqual(historyEntries(null, 'b'), []);
});

test('FR-023 side menu: right-side menu opens and closes; New chat, history and ideas reuse existing paths', () => {
  const fs = require('node:fs');
  const path = require('node:path');
  const screen = fs.readFileSync(path.join(__dirname, '../app/assistant/index.js'), 'utf8');
  const drawer = fs.readFileSync(path.join(__dirname, '../components/AssistantDrawer.js'), 'utf8');

  // Opening: the hamburger sits in the header's right slot and loads the existing conversation list.
  assert.match(screen, /right=\{\s*<Pressable[^>]*accessibilityLabel="Open assistant menu" onPress=\{openMenu\}/);
  assert.match(screen, /<Ionicons name="menu"/);
  const openMenu = screen.slice(screen.indexOf('const openMenu'), screen.indexOf('const closeMenu'));
  assert.match(openMenu, /open: true/);
  assert.match(openMenu, /listAssistantConversations\(state\.session\.accessToken\)/);

  // Closing: the close button, a tap outside (backdrop) and the system back all call onClose.
  assert.match(screen, /const closeMenu = \(\) => setMenu\(\(current\) => \(\{ \.\.\.current, open: false \}\)\);/);
  assert.match(drawer, /<Pressable style=\{styles\.backdrop\} onPress=\{onClose\}/);
  assert.match(drawer, /accessibilityLabel="Close" onPress=\{onClose\}/);
  assert.match(drawer, /onRequestClose=\{onClose\}/);
  // Slides in from the right.
  assert.match(drawer, /justifyContent: 'flex-end'/);
  assert.match(drawer, /translateX: slide/);
  // Compact: about 75% of the screen, at most 290 pt; ideas are small wrapping chips.
  assert.match(drawer, /Math\.min\(290, Math\.round\(width \* 0\.75\)\)/);
  assert.match(drawer, /ideas: \{[^}]*flexWrap: 'wrap'/);
  assert.match(drawer, /backdrop: \{[^}]*rgba\(37,37,37,0\.55\)/);
  assert.match(drawer, /statusBarTranslucent/);
  // The drawer is rendered beside the screen shell, not inside its layout.
  assert.ok(screen.indexOf('</ScreenShell>') < screen.indexOf('<AssistantDrawer'));
  assert.match(drawer, /paddingTop: insets\.top/);

  // New chat only creates a conversation: nothing is deleted.
  const newChat = screen.slice(screen.indexOf('const newChat'), screen.indexOf('const openConversation'));
  assert.match(newChat, /createAssistantConversation\(state\.session\.accessToken\)/);
  assert.doesNotMatch(newChat, /delete|remove|DELETE/i);
  assert.doesNotMatch(screen, /deleteAssistant|removeConversation|method: 'DELETE'/);

  // History reopens a saved conversation with its messages through the existing API.
  const openConversation = screen.slice(screen.indexOf('const openConversation'), screen.indexOf('const askIdea'));
  assert.match(openConversation, /getAssistantConversation\(state\.session\.accessToken, conversationId\)/);
  const show = screen.slice(screen.indexOf('const showConversation'), screen.indexOf('const newChat'));
  assert.match(show, /messages: conversation\.messages/);
  assert.match(show, /blocked: !conversation\.access\.canAsk/);

  // Ideas use the normal send path (with its canSend / limit / refusal handling).
  assert.match(screen, /const askIdea = \(text\) => \{\s*closeMenu\(\);\s*send\(text\);\s*\};/);
  assert.match(drawer, /onPress=\{\(\) => onAskIdea\(idea\)\}/);

  // Palette: green New chat, pastel-pink ideas.
  assert.match(drawer, /header: \{[^}]*backgroundColor: ui\.sage\b/);
  assert.match(drawer, /newChat: \{[^}]*backgroundColor: colors\.pink/);
  assert.match(drawer, />SmartNutrition AI</);
  // User bubbles: pastel green with dark text.
  assert.match(screen, /userBubble: \{[^}]*backgroundColor: ui\.sage\b/);
  assert.match(screen, /userText: \{[^}]*color: ui\.ink/);
  assert.match(drawer, /ideasPanel: \{[^}]*backgroundColor: ui\.card, borderTopWidth/);
  // Ideas sit below the scrolling history, anchored at the bottom.
  assert.ok(drawer.indexOf('</ScrollView>') < drawer.indexOf('Need inspiration?'));
});
