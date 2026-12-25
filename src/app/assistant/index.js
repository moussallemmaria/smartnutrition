
import { router, useFocusEffect } from 'expo-router';
import { useCallback, useRef, useState } from 'react';
import Ionicons from '@expo/vector-icons/Ionicons';
import { ActivityIndicator, FlatList, Keyboard, Pressable, StyleSheet, Text, TextInput, View } from 'react-native';
import {
  askAssistant,
  createAssistantConversation,
  getAssistantAccess,
  getAssistantConversation,
  listAssistantConversations,
} from '../../api/assistant';
import { AssistantDrawer } from '../../components/AssistantDrawer';
import { ScreenShell } from '../../components/ScreenShell';
import { Footnote, SoftNote, TopTitle, calmPageStyles as page } from '../../components/calmPage';
import { IconBadge, PillButton, TileLabel } from '../../components/modern';
import { MessageBox } from '../../components/ui';
import {
  canSend,
  chooseConversationToOpen,
  limitReachedNotice,
  subscriptionPrompt,
  usageLabel,
} from '../../lib/assistantUi';
import { clearSession, loadSession } from '../../session';
import { font, ui } from '../../theme';

const SUGGESTIONS = ['A high-protein snack?', 'Am I drinking enough water?', 'Swap for tonight\'s dinner', 'Is my plan balanced?'];
// Display only: an icon and tone for each suggested question, in the same order.
// FR-023 side menu ideas; tapping one asks it through the normal send path.
const IDEAS = [
  'Plan my meals for today',
  'Good protein sources?',
  'How much water a day?',
  'What is a balanced plate?',
];

const SUGGESTION_LOOK = [
  { iconName: 'barbell-outline', tone: 'sage' },
  { iconName: 'water-outline', tone: 'mist' },
  { iconName: 'swap-horizontal-outline', tone: 'sand' },
  { iconName: 'pie-chart-outline', tone: 'lavender' },
];

function firstName(session) {
  const name = String(session?.user?.fullName ?? '').trim().split(/\s+/)[0] ?? '';
  return name ? name.charAt(0).toUpperCase() + name.slice(1) : '';
}

export default function AssistantScreen() {
  const [state, setState] = useState({ status: 'loading' });
  const [draft, setDraft] = useState('');
  const [busy, setBusy] = useState(false);
  // Blocks a second send before the busy state has re-rendered (fast double tap).
  const sendingRef = useRef(false);
  const [notice, setNotice] = useState(null);
  const [menu, setMenu] = useState({ open: false, loading: false, conversations: [] });

  const expired = useCallback(async () => {
    await clearSession();
    router.replace('/sign-in?expired=1');
  }, []);

  const load = useCallback(async () => {
    const session = await loadSession();
    if (!session) {
      router.replace('/sign-in?expired=1');
      return;
    }
    setState({ status: 'loading' });
    setNotice(null);
    const accessResult = await getAssistantAccess(session.accessToken);
    if (accessResult.unauthorized) {
      await expired();
      return;
    }
    if (!accessResult.ok) {
      setState({ status: 'error', message: accessResult });
      return;
    }

    // Reopen the caller's newest thread with messages when possible.
    // Creating a new conversation on every focus was wiping visible history.
    let conversationResult = null;
    const listed = await listAssistantConversations(session.accessToken);
    if (listed.unauthorized) {
      await expired();
      return;
    }
    if (listed.ok) {
      const chosen = chooseConversationToOpen(listed.conversations);
      if (chosen?.conversationId) {
        const existing = await getAssistantConversation(session.accessToken, chosen.conversationId);
        if (existing.unauthorized) {
          await expired();
          return;
        }
        if (existing.ok) {
          conversationResult = existing;
        }
      }
    }

    if (!conversationResult) {
      conversationResult = await createAssistantConversation(session.accessToken);
    }

    if (conversationResult.unauthorized) {
      await expired();
      return;
    }
    if (!conversationResult.ok) {
      setState({
        status: 'ready',
        session,
        access: accessResult.access,
        conversationId: null,
        messages: [],
        blocked: conversationResult.subscriptionRequired === true,
      });
      setNotice(
        conversationResult.subscriptionRequired
          ? limitReachedNotice(conversationResult)
          : conversationResult
      );
      return;
    }

    const conversation = conversationResult.conversation;
    setState({
      status: 'ready',
      session,
      access: conversation.access,
      conversationId: conversation.conversationId,
      messages: conversation.messages,
      blocked: !conversation.access.canAsk,
    });
  }, [expired]);

  useFocusEffect(
    useCallback(() => {
      load();
    }, [load]),
  );

  const clearComposer = () => {
    setDraft('');
    Keyboard.dismiss();
  };

  const send = async (typed) => {
    if (state.status !== 'ready' || busy || sendingRef.current) return;
    const text = (typeof typed === 'string' ? typed : draft).trim();
    if (!text) {
      setNotice({ kind: 'warning', title: 'Write a nutrition question first.' });
      return;
    }
    if (!canSend(state.access)) {
      setNotice({ kind: 'warning', ...subscriptionPrompt(state.access) });
      return;
    }

    sendingRef.current = true;
    setBusy(true);
    setNotice(null);
    // Clear the composer and close the keyboard straight away; the question is restored if sending fails.
    clearComposer();
    let result;
    try {
      result = await askAssistant(state.session.accessToken, {
        conversationId: state.conversationId,
        body: text,
      });
    } finally {
      sendingRef.current = false;
      setBusy(false);
    }
    if (result.unauthorized) {
      await expired();
      return;
    }
    if (!result.ok) {
      // Give the question back so the user can try again (unless they already started typing a new one).
      setDraft((current) => (current ? current : text));
      setNotice(
        result.subscriptionRequired
          ? limitReachedNotice(result)
          : result
      );
      if (result.subscriptionRequired) {
        setState((current) => ({
          ...current,
          access: { ...current.access, canAsk: false, remaining: 0 },
          blocked: true,
        }));
      }
      return;
    }

    setDraft('');
    setState((current) => ({
      ...current,
      conversationId: result.conversationId,
      access: result.access,
      messages: [...current.messages, result.userMessage, result.assistantMessage],
      blocked: !result.access.canAsk,
    }));
  };

  const back = () => (router.canGoBack() ? router.back() : router.replace('/home'));

  if (state.status === 'loading') {
    return (
      <ScreenShell variant="modern" topTitle={<TopTitle>Ask SmartNutrition</TopTitle>} onBack={back}>
        <View style={page.center}>
          <ActivityIndicator color={ui.ink} />
        </View>
      </ScreenShell>
    );
  }

  if (state.status === 'error') {
    return (
      <ScreenShell variant="modern" topTitle={<TopTitle>Ask SmartNutrition</TopTitle>} onBack={back}>
        <MessageBox {...state.message} />
        <PillButton title="Try again" onPress={load} />
      </ScreenShell>
    );
  }

  // FR-023 side menu. Only the existing conversation APIs: New chat creates one (older chats stay),
  // a history entry reopens one with its messages, an idea goes through send() and its usage checks.
  const openMenu = async () => {
    setMenu((current) => ({ ...current, open: true, loading: true }));
    const listed = await listAssistantConversations(state.session.accessToken);
    if (listed.unauthorized) {
      await expired();
      return;
    }
    setMenu((current) => ({ ...current, loading: false, conversations: listed.ok ? listed.conversations : current.conversations }));
  };
  const closeMenu = () => setMenu((current) => ({ ...current, open: false }));
  const showConversation = (result) => {
    if (result.unauthorized) {
      expired();
      return;
    }
    if (!result.ok) {
      setNotice(result.subscriptionRequired ? limitReachedNotice(result) : result);
      return;
    }
    const conversation = result.conversation;
    setNotice(null);
    setDraft('');
    setState((current) => ({
      ...current,
      access: conversation.access,
      conversationId: conversation.conversationId,
      messages: conversation.messages,
      blocked: !conversation.access.canAsk,
    }));
  };
  const newChat = async () => {
    if (busy) return;
    closeMenu();
    showConversation(await createAssistantConversation(state.session.accessToken));
  };
  const openConversation = async (conversationId) => {
    if (busy) return;
    closeMenu();
    if (conversationId === state.conversationId) return;
    showConversation(await getAssistantConversation(state.session.accessToken, conversationId));
  };
  const askIdea = (text) => {
    closeMenu();
    send(text);
  };

  const prompt = subscriptionPrompt(state.access);
  const name = firstName(state.session);
  const allowed = canSend(state.access);
  const empty = state.messages.length === 0;
  const premiumAction = notice?.premiumAction ?? (prompt && state.blocked ? prompt.premiumAction : null);
  // FR-023: once the Free allowance is used, the composer is replaced by one Get Premium button in its place.
  const showLimitCta = !allowed && Boolean(premiumAction);

  // FlatList is the only vertical scroller. ScreenShell ScrollView stays off
  // (disableContentScroll) so VirtualizedList is not nested.
  return (
    <>
    <ScreenShell
      variant="modern"
      topTitle={<TopTitle>Ask SmartNutrition</TopTitle>}
      onBack={back}
      disableContentScroll
      right={
        <Pressable accessibilityRole="button" accessibilityLabel="Open assistant menu" onPress={openMenu} hitSlop={8} style={styles.menuButton}>
          <Ionicons name="menu" size={20} color={ui.ink} />
        </Pressable>
      }
    >

      <View style={styles.chatRoot}>
        {empty ? (
          <View style={styles.hello}>
            <View style={styles.helloMark}>
              <Ionicons name="sparkles" size={26} color={ui.sageInk} />
            </View>
            <View style={styles.grow}>
              <TileLabel tone="lavender">AI NUTRITION ASSISTANT</TileLabel>
              <Text style={styles.helloTitle}>{name ? `Hi ${name}` : 'Hi there'}</Text>
              <Text style={styles.helloText}>Ask me about meals, swaps, water or your targets.</Text>
            </View>
          </View>
        ) : null}

        {prompt && state.blocked ? (
          <SoftNote iconName="lock-closed-outline" tone="sand">{prompt.title}</SoftNote>
        ) : null}
        {notice ? (
          <MessageBox
            kind={notice.kind}
            title={notice.title}
            errors={notice.errors || (notice.body ? [notice.body] : [])}
          />
        ) : null}

        <FlatList
          style={styles.chatList}
          data={state.messages}
          keyExtractor={(item) => item.messageId}
          contentContainerStyle={styles.list}
          keyboardShouldPersistTaps="handled"
          ListEmptyComponent={
            allowed ? (
              <View style={styles.suggest}>
                <Text style={styles.suggestTitle}>Try asking</Text>
                <View style={styles.suggestions}>
                  {SUGGESTIONS.map((text, index) => (
                    <Pressable
                      key={text}
                      accessibilityRole="button"
                      disabled={busy}
                      onPress={() => send(text)}
                      style={({ pressed }) => [styles.suggestion, pressed && page.pressed]}
                    >
                      <IconBadge iconName={SUGGESTION_LOOK[index]?.iconName ?? 'chatbubble-outline'} tone={SUGGESTION_LOOK[index]?.tone ?? 'sage'} size={32} />
                      <Text style={styles.suggestionText}>{text}</Text>
                      <Ionicons name="arrow-forward" size={14} color={ui.muted} style={styles.suggestionArrow} />
                    </Pressable>
                  ))}
                </View>
              </View>
            ) : null
          }
          renderItem={({ item }) => {
            const mine = item.sender === 'User';
            const bubble = (
              <View
                style={[
                  styles.bubble,
                  mine ? styles.userBubble : styles.assistantBubble,
                  item.outcome === 'Refused' && styles.refusedBubble,
                ]}
              >
                <Text style={[styles.bubbleText, mine && styles.userText]}>{item.body}</Text>
              </View>
            );
            if (mine) return bubble;
            return (
              <View style={styles.aiRow}>
                <View style={styles.avatar}>
                  <Ionicons name="sparkles" size={13} color={ui.sageInk} />
                </View>
                {bubble}
              </View>
            );
          }}
          ListFooterComponent={
            busy ? (
              <View style={styles.aiRow} accessibilityLabel="SmartNutrition is answering">
                <View style={styles.avatar}>
                  <Ionicons name="sparkles" size={13} color={ui.sageInk} />
                </View>
                <View style={[styles.bubble, styles.assistantBubble, styles.typing]}>
                  <ActivityIndicator size="small" color={ui.sageInk} />
                  <Text style={styles.typingText}>Thinking…</Text>
                </View>
              </View>
            ) : null
          }
        />

        {usageLabel(state.access) ? (
          <Text style={styles.usage} accessibilityLiveRegion="polite">
            {usageLabel(state.access)}
          </Text>
        ) : null}
        {showLimitCta ? (
          <Pressable
            accessibilityRole="button"
            accessibilityLabel={premiumAction.title}
            onPress={() => router.push(premiumAction.route)}
            style={({ pressed }) => [styles.limitCta, pressed && page.pressed]}
          >
            <Ionicons name="sparkles-outline" size={18} color={ui.card} />
            <Text style={styles.limitCtaText}>{premiumAction.title}</Text>
          </Pressable>
        ) : (
        <View style={styles.composer}>
          <TextInput
            style={styles.input}
            value={draft}
            onChangeText={setDraft}
            placeholder="Ask about food or your plan"
            placeholderTextColor={ui.faint}
            editable={!busy && allowed}
            multiline
            maxLength={2000}
            accessibilityLabel="Nutrition question"
          />
          <Pressable
            accessibilityRole="button"
            accessibilityLabel="Send"
            disabled={busy || !allowed || !draft.trim()}
            onPress={() => send()}
            style={({ pressed }) => [styles.send, (busy || !allowed || !draft.trim()) && styles.sendOff, pressed && page.pressed]}
          >
            <Ionicons name="send" size={17} color={ui.card} />
          </Pressable>
        </View>
        )}
        <Footnote>
          {state.access.providerConfigured ? 'General guidance, not medical advice' : 'Live answers are off right now · general guidance only'}
        </Footnote>
      </View>
    </ScreenShell>
    <AssistantDrawer
        open={menu.open}
        onClose={closeMenu}
        onNewChat={newChat}
        onOpenConversation={openConversation}
        onAskIdea={askIdea}
        conversations={menu.conversations}
        currentId={state.conversationId}
        loading={menu.loading}
        ideas={IDEAS}
        disabled={busy}
      />
    </>
  );
}

const styles = StyleSheet.create({
  menuButton: { width: 40, height: 40, borderRadius: 20, alignItems: 'center', justifyContent: 'center', backgroundColor: ui.card, borderWidth: 1, borderColor: ui.line },
  usage: { alignSelf: 'center', fontFamily: font.medium, fontSize: 12, color: ui.inkSoft, marginBottom: 4 },
  chatRoot: { flex: 1, gap: 10 },
  chatList: { flex: 1 },
  grow: { flex: 1, minWidth: 0 },
  hello: {
    flexDirection: 'row',
    alignItems: 'center',
    gap: 14,
    padding: 16,
    borderRadius: 24,
    backgroundColor: ui.lavender,
  },
  helloMark: {
    width: 54,
    height: 54,
    borderRadius: 27,
    alignItems: 'center',
    justifyContent: 'center',
    backgroundColor: ui.sage,
    borderWidth: 3,
    borderColor: ui.card,
  },
  helloTitle: { fontFamily: font.bold, fontSize: 20, color: ui.ink, letterSpacing: -0.3, marginTop: 2 },
  helloText: { fontFamily: font.regular, fontSize: 13, lineHeight: 19, color: ui.ink, opacity: 0.8 },
  list: { gap: 12, paddingVertical: 6, flexGrow: 1 },
  suggest: { gap: 10, paddingTop: 4 },
  suggestTitle: { fontFamily: font.semibold, fontSize: 14, color: ui.ink },
  suggestions: { flexDirection: 'row', flexWrap: 'wrap', justifyContent: 'space-between', rowGap: 10 },
  suggestion: {
    width: '48.5%',
    minHeight: 104,
    padding: 12,
    gap: 8,
    borderRadius: 20,
    backgroundColor: ui.card,
    borderWidth: 1,
    borderColor: ui.line,
  },
  suggestionText: { fontFamily: font.medium, fontSize: 13, lineHeight: 18, color: ui.ink, flex: 1 },
  suggestionArrow: { alignSelf: 'flex-end' },
  aiRow: { flexDirection: 'row', alignItems: 'flex-end', gap: 8, maxWidth: '92%' },
  avatar: {
    width: 26,
    height: 26,
    borderRadius: 13,
    alignItems: 'center',
    justifyContent: 'center',
    backgroundColor: ui.sage,
    marginBottom: 2,
  },
  bubble: { borderRadius: 20, paddingHorizontal: 14, paddingVertical: 11, maxWidth: '85%' },
  userBubble: { alignSelf: 'flex-end', backgroundColor: ui.sage, borderBottomRightRadius: 6 },
  assistantBubble: { flexShrink: 1, maxWidth: '100%', backgroundColor: ui.card, borderWidth: 1, borderColor: ui.line, borderBottomLeftRadius: 6 },
  refusedBubble: { backgroundColor: ui.blush, borderColor: ui.blush },
  bubbleText: { fontFamily: font.regular, fontSize: 14, lineHeight: 21, color: ui.ink },
  userText: { fontFamily: font.medium, color: ui.ink },
  typing: { flexDirection: 'row', alignItems: 'center', gap: 8 },
  typingText: { fontFamily: font.medium, fontSize: 13, color: ui.muted },
  composer: {
    flexDirection: 'row',
    alignItems: 'flex-end',
    gap: 10,
    backgroundColor: ui.card,
    borderRadius: 26,
    borderWidth: 1,
    borderColor: ui.line,
    paddingLeft: 18,
    padding: 6,
    shadowColor: '#000',
    shadowOpacity: 0.06,
    shadowRadius: 10,
    shadowOffset: { width: 0, height: 3 },
    elevation: 2,
  },
  input: { flex: 1, minHeight: 40, maxHeight: 110, fontFamily: font.regular, fontSize: 15, color: ui.ink, paddingVertical: 9 },
  send: { width: 42, height: 42, borderRadius: 21, backgroundColor: ui.sageInk, alignItems: 'center', justifyContent: 'center' },
  sendOff: { opacity: 0.35 },
  limitCta: {
    minHeight: 54,
    flexDirection: 'row',
    alignItems: 'center',
    justifyContent: 'center',
    gap: 8,
    borderRadius: 26,
    backgroundColor: ui.sageInk,
    paddingHorizontal: 18,
  },
  limitCtaText: { fontFamily: font.semibold, fontSize: 16, color: ui.card },
});
