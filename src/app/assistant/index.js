
import { router, useFocusEffect } from 'expo-router';
import { useCallback, useState } from 'react';
import Ionicons from '@expo/vector-icons/Ionicons';
import { ActivityIndicator, FlatList, Pressable, StyleSheet, Text, TextInput, View } from 'react-native';
import {
  askAssistant,
  createAssistantConversation,
  getAssistantAccess,
  getAssistantConversation,
  listAssistantConversations,
} from '../../api/assistant';
import { ScreenShell } from '../../components/ScreenShell';
import { Footnote, SoftNote, TopTitle, calmPageStyles as page } from '../../components/calmPage';
import { IconBadge, PillButton } from '../../components/modern';
import { MessageBox } from '../../components/ui';
import {
  canSend,
  chooseConversationToOpen,
  limitReachedNotice,
  subscriptionPrompt,
} from '../../lib/assistantUi';
import { clearSession, loadSession } from '../../session';
import { font, ui } from '../../theme';

const SUGGESTIONS = ['A high-protein snack?', 'Am I drinking enough water?', 'Swap for tonight\'s dinner', 'Is my plan balanced?'];

function firstName(session) {
  const name = String(session?.user?.fullName ?? '').trim().split(/\s+/)[0] ?? '';
  return name ? name.charAt(0).toUpperCase() + name.slice(1) : '';
}

export default function AssistantScreen() {
  const [state, setState] = useState({ status: 'loading' });
  const [draft, setDraft] = useState('');
  const [busy, setBusy] = useState(false);
  const [notice, setNotice] = useState(null);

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

  const send = async (typed) => {
    if (state.status !== 'ready' || busy) return;
    const text = (typeof typed === 'string' ? typed : draft).trim();
    if (!text) {
      setNotice({ kind: 'warning', title: 'Write a nutrition question first.' });
      return;
    }
    if (!canSend(state.access)) {
      setNotice({ kind: 'warning', ...subscriptionPrompt(state.access) });
      return;
    }

    setBusy(true);
    setNotice(null);
    const result = await askAssistant(state.session.accessToken, {
      conversationId: state.conversationId,
      body: text,
    });
    setBusy(false);
    if (result.unauthorized) {
      await expired();
      return;
    }
    if (!result.ok) {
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

  const prompt = subscriptionPrompt(state.access);
  const name = firstName(state.session);
  const allowed = canSend(state.access);
  const empty = state.messages.length === 0;
  const premiumAction = notice?.premiumAction ?? (prompt && state.blocked ? prompt.premiumAction : null);

  // FlatList is the only vertical scroller. ScreenShell ScrollView stays off
  // (disableContentScroll) so VirtualizedList is not nested.
  return (
    <ScreenShell variant="modern" topTitle={<TopTitle>Ask SmartNutrition</TopTitle>} onBack={back} disableContentScroll>
      <View style={styles.chatRoot}>
        {empty ? (
          <View style={[page.card, page.cardRow, styles.hello]}>
            <IconBadge iconName="sparkles-outline" tone="white" size={48} />
            <View style={styles.grow}>
              <Text style={page.cardTitle}>{name ? `Hi ${name}` : 'Hi there'}</Text>
              <Text style={page.muted}>Ask me about meals, swaps, water or your targets.</Text>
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

        {premiumAction ? (
          <PillButton
            title={premiumAction.title}
            onPress={() => router.push(premiumAction.route)}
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
                <Text style={page.section}>Try asking</Text>
                <View style={styles.suggestions}>
                  {SUGGESTIONS.map((text) => (
                    <Pressable
                      key={text}
                      accessibilityRole="button"
                      disabled={busy}
                      onPress={() => send(text)}
                      style={({ pressed }) => [styles.suggestion, pressed && page.pressed]}
                    >
                      <Text style={styles.suggestionText}>{text}</Text>
                    </Pressable>
                  ))}
                </View>
              </View>
            ) : null
          }
          renderItem={({ item }) => {
            const mine = item.sender === 'User';
            return (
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
          }}
          ListFooterComponent={
            busy ? (
              <View style={[styles.bubble, styles.assistantBubble]}>
                <ActivityIndicator size="small" color={ui.ink} />
              </View>
            ) : null
          }
        />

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
            <Ionicons name="arrow-up" size={20} color={ui.card} />
          </Pressable>
        </View>
        <Footnote>
          {state.access.providerConfigured ? 'General guidance, not medical advice' : 'Live answers are off right now · general guidance only'}
        </Footnote>
      </View>
    </ScreenShell>
  );
}

const styles = StyleSheet.create({
  chatRoot: { flex: 1, gap: 10 },
  chatList: { flex: 1 },
  grow: { flex: 1 },
  hello: { backgroundColor: ui.lavender, borderWidth: 0 },
  list: { gap: 10, paddingVertical: 4, flexGrow: 1 },
  suggest: { gap: 10, paddingTop: 6 },
  suggestions: { flexDirection: 'row', flexWrap: 'wrap', gap: 8 },
  suggestion: { paddingHorizontal: 14, paddingVertical: 9, borderRadius: 999, backgroundColor: ui.card, borderWidth: 1, borderColor: ui.line },
  suggestionText: { fontFamily: font.medium, fontSize: 13, color: ui.ink },
  bubble: { borderRadius: 18, paddingHorizontal: 14, paddingVertical: 11, maxWidth: '85%' },
  userBubble: { alignSelf: 'flex-end', backgroundColor: ui.ink, borderBottomRightRadius: 4 },
  assistantBubble: { alignSelf: 'flex-start', backgroundColor: ui.card, borderWidth: 1, borderColor: ui.line, borderBottomLeftRadius: 4 },
  refusedBubble: { backgroundColor: ui.blush, borderColor: ui.blush },
  bubbleText: { fontFamily: font.regular, fontSize: 14, lineHeight: 21, color: ui.ink },
  userText: { fontFamily: font.medium, color: ui.card },
  composer: { flexDirection: 'row', alignItems: 'flex-end', gap: 10, backgroundColor: ui.card, borderRadius: 26, borderWidth: 1, borderColor: ui.line, paddingLeft: 18, padding: 6 },
  input: { flex: 1, minHeight: 40, maxHeight: 110, fontFamily: font.regular, fontSize: 15, color: ui.ink, paddingVertical: 9 },
  send: { width: 40, height: 40, borderRadius: 20, backgroundColor: ui.ink, alignItems: 'center', justifyContent: 'center' },
  sendOff: { opacity: 0.35 },
});
