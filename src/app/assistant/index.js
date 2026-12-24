import { router, useFocusEffect } from 'expo-router';
import { useCallback, useState } from 'react';
import {
  ActivityIndicator,
  FlatList,
  StyleSheet,
  Text,
  TextInput,
  View,
} from 'react-native';
import {
  askAssistant,
  createAssistantConversation,
  getAssistantAccess,
  getAssistantConversation,
  listAssistantConversations,
} from '../../api/assistant';
import { ScreenShell } from '../../components/ScreenShell';
import { GhostButton, MessageBox, PrimaryButton } from '../../components/ui';
import {
  canSend,
  chooseConversationToOpen,
  describeAccess,
  limitReachedNotice,
  subscriptionPrompt,
} from '../../lib/assistantUi';
import { clearSession, loadSession } from '../../session';
import { calmColors as colors, calmRadius as radius } from '../../theme';
import { calmSheet } from '../../components/calm';
import { showDevTools } from '../../lib/devFlags';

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
      setNotice(conversationResult.subscriptionRequired ? limitReachedNotice(conversationResult) : conversationResult);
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

  const send = async () => {
    if (state.status !== 'ready' || busy) return;
    const text = draft.trim();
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
      // FR-083: a refused question stays refused; the notice offers the Premium screen.
      setNotice(result.subscriptionRequired ? limitReachedNotice(result) : result);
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
      <ScreenShell variant="modern" title="AI nutrition assistant" onBack={back}>
        <View style={styles.center}>
          <ActivityIndicator color={colors.buttonText} />
        </View>
      </ScreenShell>
    );
  }

  if (state.status === 'error') {
    return (
      <ScreenShell variant="modern" title="AI nutrition assistant" onBack={back}>
        <MessageBox {...state.message} />
        <GhostButton title="Try again" onPress={load} />
      </ScreenShell>
    );
  }

  const prompt = subscriptionPrompt(state.access);

  // FlatList is the only vertical scroller. ScreenShell ScrollView stays off
  // (disableContentScroll) so VirtualizedList is not nested.
  return (
    <ScreenShell variant="modern" title="AI nutrition assistant" onBack={back} disableContentScroll>
      <View style={styles.chatRoot}>
        <Text style={styles.lede}>
          Ask about nutrition, food, calories, meal planning, recipes, water, and your plan. This is not a
          general-purpose assistant.
        </Text>
        <Text style={styles.access}>{describeAccess(state.access)}</Text>
        {!state.access.providerConfigured ? (
          <MessageBox
            kind="warning"
            title="Live AI answers aren't available right now."
            errors={
              showDevTools()
                ? ['Developer: configure NutritionAssistant on the server. Scope refusals still work.']
                : []
            }
          />
        ) : null}
        {prompt && state.blocked ? (
          <MessageBox
            kind="warning"
            title={prompt.title}
            errors={prompt.body ? [prompt.body] : []}
          />
        ) : null}
        {notice ? (
          <MessageBox
            kind={notice.kind}
            title={notice.title}
            errors={notice.errors || (notice.body ? [notice.body] : [])}
          />
        ) : null}
        {/* FR-083: one Get Premium link for the blocked banner or a limit notice; it only opens Premium. */}
        {(prompt && state.blocked) || notice?.premiumAction ? (
          <GhostButton
            title={(notice?.premiumAction ?? prompt.premiumAction).title}
            onPress={() => router.push((notice?.premiumAction ?? prompt.premiumAction).route)}
          />
        ) : null}

        <FlatList
          style={styles.chatList}
          data={state.messages}
          keyExtractor={(item) => item.messageId}
          contentContainerStyle={styles.list}
          keyboardShouldPersistTaps="handled"
          ListEmptyComponent={
            <Text style={styles.empty}>No messages yet. Ask a nutrition question to start.</Text>
          }
          renderItem={({ item }) => (
            <View
              style={[
                styles.bubble,
                item.sender === 'User' ? styles.userBubble : styles.assistantBubble,
                item.outcome === 'Refused' && styles.refusedBubble,
              ]}
            >
              <Text style={styles.bubbleLabel}>{item.sender === 'User' ? 'You' : 'Assistant'}</Text>
              <Text style={styles.bubbleText}>{item.body}</Text>
            </View>
          )}
        />

        <View style={styles.composer}>
          <TextInput
            style={styles.input}
            value={draft}
            onChangeText={setDraft}
            placeholder="Ask a nutrition question"
            placeholderTextColor={colors.muted}
            editable={!busy && canSend(state.access)}
            multiline
            maxLength={2000}
            accessibilityLabel="Nutrition question"
          />
          <PrimaryButton
            title={busy ? 'Sending…' : 'Send'}
            onPress={send}
            disabled={busy || !canSend(state.access)}
            showArrow={false}
          />
        </View>
      </View>
    </ScreenShell>
  );
}

const styles = calmSheet({
  center: { flex: 1, alignItems: 'center', justifyContent: 'center', paddingVertical: 48 },
  chatRoot: { flex: 1, gap: 8 },
  chatList: { flex: 1 },
  lede: { color: colors.muted, fontSize: 15, lineHeight: 22, marginBottom: 4 },
  access: { color: colors.buttonText, fontSize: 14, fontWeight: '600', marginBottom: 4 },
  list: { gap: 10, paddingVertical: 8, flexGrow: 1 },
  empty: { color: colors.muted, textAlign: 'center', marginTop: 24 },
  bubble: {
    borderRadius: radius.card,
    paddingHorizontal: 14,
    paddingVertical: 12,
    maxWidth: '92%',
  },
  userBubble: {
    alignSelf: 'flex-end',
    backgroundColor: colors.green,
  },
  assistantBubble: {
    alignSelf: 'flex-start',
    backgroundColor: colors.blue,
  },
  refusedBubble: {
    backgroundColor: colors.peach,
  },
  bubbleLabel: {
    fontSize: 11,
    fontWeight: '700',
    color: colors.muted,
    marginBottom: 4,
    textTransform: 'uppercase',
  },
  bubbleText: { color: colors.text, fontSize: 15, lineHeight: 21 },
  composer: { gap: 10, paddingTop: 8, paddingBottom: 4 },
  input: {
    minHeight: 48,
    maxHeight: 120,
    borderWidth: 1,
    borderColor: colors.inputBorder,
    borderRadius: radius.input,
    paddingHorizontal: 14,
    paddingVertical: 10,
    fontSize: 16,
    color: colors.text,
    backgroundColor: colors.white,
  },
});
